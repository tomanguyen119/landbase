using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Contract;

public sealed record GenerateDocumentRequest(string? DocumentType, long? RecordId, long? TemplateId);
public sealed record PreviewDocumentRequest(long? RecordId);
public sealed record GeneratedDocumentDto(long Id, string DocumentType, string SourceEntity, long SourceId, string SourceReference, long TemplateId,
    string TemplateCode, int TemplateVersionNo, long DocumentId, int DocumentVersionNo, string FileName, string DataSha256, string FileSha256,
    bool ContainsPii, long? CreatedBy, DateTime CreatedAt, string FileKind = "GENERATED");
public sealed record GeneratedFile(byte[] Content, string FileName, string ContentType);

/// <summary>
/// Document generation from approved merge templates (ADR-085). The record comes from its owning module (<see cref="IDocumentMergeSource"/>, which
/// applies the module's view permission and scope); the deal data around it (parties, property, price, promotions, schedule, contract, legal
/// entity, custom fields) is composed here through the other modules' contracts. Personal data from CRM is merged only when the template prints
/// it and the user holds crm.customer.pii.view at generation time (otherwise DOCGEN_PII_FORBIDDEN); it is never sent to AI (no AI tool uses this).
/// The .docx is stored through the documents platform: re-generating adds a version of the same document, never overwrites; each generation
/// keeps the template version and the SHA-256 of the merged data and of the file. Generating changes no business status.
/// </summary>
public sealed class DocumentGenerationService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IEnumerable<IDocumentMergeSource> sources,
    IDocxTemplateEngine engine, IDocumentContentReader contents, IDocumentIntake intake, IDocumentDirectory documents, DocumentDataComposer composer,
    ICustomFieldMergeReader customFields, IAuditLog audit, IClock clock, ITenantSettings? tenantSettings = null) : RepositoryBase(db)
{
    public const string Entity = "ctr.GeneratedDocument";
    /// <summary>ADR-096: a generated sale contract is a draft for legal review – never the signed original.</summary>
    public const string FileKindGenerated = "GENERATED", FileKindDraft = "DRAFT_GENERATED";
    /// <summary>ADR-096: printed in place of a missing figure when the template allows filling in by hand.</summary>
    public const string HandwritingBlank = "……";
    /// <summary>ADR-096: figures a handover minutes cannot be printed without (unless the template allows handwriting).</summary>
    public static readonly IReadOnlyList<string> HandoverMinutesRequired =
        ["handover.areaM2", "handover.electricMeter", "handover.waterMeter", "handover.handoverDate"];
    public const string DocxContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    /// <summary>The field reference of a document type for the template screen (catalogue + active non-sensitive custom fields).</summary>
    public async Task<DocumentFieldReferenceDto> FieldReferenceAsync(string? documentType, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateView);
        var type = Input.OneOf(documentType, "documentType", GeneratedDocumentTypes.All.ToArray());
        var cfs = new List<MergeCustomFieldDto>();
        foreach (var (prefix, entityType) in DocumentFieldCatalogue.CustomFieldPrefixes)
            foreach (var d in await customFields.DefinitionsAsync(entityType, ct))
                if (d.IsActive && !d.IsSensitive) cfs.Add(new MergeCustomFieldDto(prefix + d.FieldCode, d.Label, entityType, d.DataType));
        var (label, source) = DocumentFieldCatalogue.Types[type];
        return new DocumentFieldReferenceDto(type, label, source, DocumentFieldCatalogue.Groups(type), DocumentFieldCatalogue.Blocks(type), cfs,
            DocumentFieldCatalogue.WordsSuffix);
    }

    public async Task<GeneratedDocumentDto> GenerateAsync(GenerateDocumentRequest r, CancellationToken ct = default)
    {
        var type = Input.OneOf(r.DocumentType, "documentType", GeneratedDocumentTypes.All.ToArray());
        // ADR-096 (BQ-179): contract staff and legal generate every type; sales staff only payment notices (doc.paymentnotice.generate).
        if (type == GeneratedDocumentTypes.PaymentNotice && !permissions.Has(PlatformPermissions.DocumentGenerate))
            permissions.Ensure(PlatformPermissions.DocumentGeneratePaymentNotice);
        else
            permissions.Ensure(PlatformPermissions.DocumentGenerate);
        var rec = await LoadRecordAsync(type, Input.Required(r.RecordId, "recordId"), ct);
        var template = await UsableTemplateAsync(rec, r.TemplateId, ct);
        RequirePii(template);
        var (bytes, dataHash) = await RenderAsync(template, rec, ct);
        var fileSha = SHA256.HashData(bytes);
        var label = DocumentFieldCatalogue.Types[type].Label;
        var fileKind = type == GeneratedDocumentTypes.SaleContract ? FileKindDraft : FileKindGenerated;
        var fileName = $"{(fileKind == FileKindDraft ? "DU_THAO_" : "")}{type}_{Safe(rec.Reference)}_{clock.BusinessToday:yyyyMMdd}.docx";
        if (fileKind == FileKindDraft) label = $"Dự thảo {char.ToLower(label[0])}{label[1..]}";
        var confidentiality = template.ContainsPii ? "PII" : "INTERNAL";
        var existing = await ScalarAsync<long?>("""
            SELECT TOP (1) DocumentId FROM ctr.GeneratedDocument
            WHERE DocumentType = @type AND SourceEntity = @AuditEntity AND SourceId = @RecordId AND ContainsPii = @ContainsPii AND IsDeleted = 0
            ORDER BY Id DESC;
            """, new { type, rec.AuditEntity, rec.RecordId, template.ContainsPii });
        if (existing is { } e && (await documents.GetAsync(e, ct))?.Confidentiality != confidentiality) existing = null;
        var id = await Db.InTransactionAsync(async () =>
        {
            using var content = new MemoryStream(bytes, writable: false);
            var stored = await intake.IntakeAsync(new DocumentIntakeRequest(rec.LegalEntityId, $"{label} – {rec.Reference}", Category(type), fileName,
                bytes.Length, content, [".docx"], confidentiality, existing), ct);
            var newId = await ScalarAsync<long>("""
                INSERT INTO ctr.GeneratedDocument (TenantId, LegalEntityId, DocumentType, SourceEntity, SourceId, SourceReference, ProjectId, TemplateId,
                    TemplateCode, TemplateVersionNo, DocumentId, DocumentVersionNo, FileName, DataSha256, FileSha256, ContainsPii, FileKind, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @type, @AuditEntity, @RecordId, @Reference, @ProjectId, @TemplateId, @TemplateCode, @VersionNo, @DocumentId,
                    @DocumentVersionNo, @FileName, @dataHash, @fileSha, @ContainsPii, @fileKind, @UserId);
                """, new { me.TenantId, rec.LegalEntityId, type, rec.AuditEntity, rec.RecordId, Reference = Trim(rec.Reference, 100), rec.ProjectId,
                TemplateId = template.Id, template.TemplateCode, template.VersionNo, DocumentId = stored.Id, DocumentVersionNo = stored.VersionNo,
                stored.FileName, dataHash, fileSha, template.ContainsPii, fileKind, me.UserId });
            var after = new { documentType = type, templateId = template.Id, template.TemplateCode, templateVersionNo = template.VersionNo,
                documentId = stored.Id, documentVersionNo = stored.VersionNo, dataSha256 = Hex(dataHash), fileSha256 = Hex(fileSha), template.ContainsPii,
                fileKind };
            await audit.WriteAsync("GENERATE_DOCUMENT", rec.AuditEntity, rec.RecordId, after: after, legalEntityId: rec.LegalEntityId, ct: ct);
            await audit.WriteAsync("CREATE", Entity, newId, after: after, legalEntityId: rec.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return (await QueryAsync<Row>($"{Select} WHERE Id = @id;", new { id })).Select(Map).Single();
    }

    /// <summary>A merge of a template (any state but closed) with a chosen record, returned and not stored – to check a draft before submitting it.</summary>
    public async Task<GeneratedFile> PreviewAsync(long templateId, PreviewDocumentRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var t = await FirstAsync<TemplateService.Row>($"{TemplateService.Select} WHERE Id = @templateId AND IsDeleted = 0;", new { templateId });
        if (t is null || t.DocumentType is null || !me.LegalEntityIds.Contains(t.LegalEntityId)) throw new NotFoundException("Mẫu tài liệu", templateId);
        if (t.Status is "CANCELLED" or "REJECTED" or "RETIRED") throw new BusinessRuleException("DOCGEN_TEMPLATE_NOT_USABLE", "Mẫu đã đóng, không xem thử được.");
        var rec = await LoadRecordAsync(t.DocumentType, Input.Required(r.RecordId, "recordId"), ct);
        if (rec.LegalEntityId != t.LegalEntityId) throw new BusinessRuleException("DOCGEN_TEMPLATE_NOT_USABLE", "Hồ sơ không cùng pháp nhân với mẫu.");
        RequirePii(t);
        var (bytes, dataHash) = await RenderAsync(t, rec, ct);
        await Db.InTransactionAsync(() => audit.WriteAsync("PREVIEW", TemplateService.Entity, t.Id, after: new { rec.AuditEntity, rec.RecordId,
            dataSha256 = Hex(dataHash), t.ContainsPii }, legalEntityId: t.LegalEntityId, ct: ct), ct: ct);
        return new GeneratedFile(bytes, $"XEM_THU_{t.TemplateCode}_v{t.VersionNo}_{Safe(rec.Reference)}.docx", DocxContentType);
    }

    /// <summary>Documents generated for a record the caller can see (download through the documents platform, its own permissions apply).</summary>
    public async Task<IReadOnlyList<GeneratedDocumentDto>> ListAsync(string? documentType, long? recordId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.DocumentView);
        var type = Input.OneOf(documentType, "documentType", GeneratedDocumentTypes.All.ToArray());
        var rec = await LoadRecordAsync(type, Input.Required(recordId, "recordId"), ct);
        return (await QueryAsync<Row>($"{Select} WHERE DocumentType = @type AND SourceEntity = @AuditEntity AND SourceId = @RecordId AND IsDeleted = 0 ORDER BY Id DESC;",
            new { type, rec.AuditEntity, rec.RecordId })).Select(Map).ToList();
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private async Task<DocumentMergeRecord> LoadRecordAsync(string type, long recordId, CancellationToken ct)
    {
        var source = sources.FirstOrDefault(s => s.DocumentTypes.Contains(type))
            ?? throw new BusinessRuleException("DOCGEN_SOURCE_MISSING", "Loại tài liệu chưa có nguồn dữ liệu.");
        var rec = await source.LoadAsync(type, recordId, ct);
        if (!me.LegalEntityIds.Contains(rec.LegalEntityId)) throw new NotFoundException("Hồ sơ", recordId);
        return rec;
    }

    /// <summary>The approved template to use: the one asked for, or the newest effective version for the record's legal entity / project.</summary>
    private async Task<TemplateService.Row> UsableTemplateAsync(DocumentMergeRecord rec, long? templateId, CancellationToken ct)
    {
        var kind = rec.Values.GetValueOrDefault("contract.kindCode") as string;
        var rows = await QueryAsync<TemplateService.Row>($"""
            {TemplateService.Select}
            WHERE IsDeleted = 0 AND Status = 'APPROVED' AND DocumentType = @DocumentType AND LegalEntityId = @LegalEntityId
              AND (ProjectId IS NULL OR ProjectId = @ProjectId) AND EffectiveFrom <= @today AND (EffectiveTo IS NULL OR EffectiveTo >= @today)
              AND (@templateId IS NULL OR Id = @templateId) AND (@kind IS NULL OR ContractKind IS NULL OR ContractKind = @kind)
            ORDER BY CASE WHEN ProjectId IS NULL THEN 1 ELSE 0 END, EffectiveFrom DESC, VersionNo DESC;
            """, new { rec.DocumentType, rec.LegalEntityId, rec.ProjectId, today = clock.BusinessToday, templateId, kind });
        return rows.FirstOrDefault() ?? throw new BusinessRuleException("DOCGEN_NO_TEMPLATE", templateId is null
            ? $"Chưa có mẫu \"{DocumentFieldCatalogue.Types[rec.DocumentType].Label}\" đã duyệt và đang hiệu lực cho pháp nhân / dự án này."
            : "Mẫu đã chọn chưa được duyệt, hết hiệu lực hoặc không áp dụng cho hồ sơ này.");
    }

    /// <summary>A template that prints personal data needs crm.customer.pii.view now (and its step-up) – checked before anything is read.</summary>
    private void RequirePii(TemplateService.Row t)
    {
        if (!t.ContainsPii) return;
        // PII view is a step-up permission: a holder without a recent re-authentication gets STEP_UP_REQUIRED, a non-holder the clear refusal.
        try { permissions.Ensure(CrmPermissions.PiiView); }
        catch (ForbiddenException)
        {
            throw new AccessDeniedException("DOCGEN_PII_FORBIDDEN",
                "Mẫu này in thông tin cá nhân của khách hàng (số giấy tờ, ngày sinh, địa chỉ, liên hệ). Bạn cần quyền xem thông tin cá nhân khách hàng " +
                "(crm.customer.pii.view) để tạo tài liệu; hoặc dùng mẫu không có các trường đó.");
        }
    }

    private async Task<(byte[] Bytes, byte[] DataHash)> RenderAsync(TemplateService.Row t, DocumentMergeRecord rec, CancellationToken ct)
    {
        var fields = t.MergeFields ?? throw new BusinessRuleException("DOCGEN_TEMPLATE_NOT_USABLE", "Mẫu không phải mẫu trộn trường.");
        var cfTypes = fields.Fields.Concat(fields.Blocks.Values.SelectMany(x => x))
            .Select(DocumentFieldCatalogue.CustomField).Where(x => x is not null).Select(x => x!.Value.EntityType).ToHashSet();
        var (values, blocks) = await composer.ComposeAsync(rec, t.ContainsPii, cfTypes, ct);
        // ADR-096 (BQ-179): handover minutes need the actual figures; a template made for filling in by hand prints "……" instead.
        if (rec.DocumentType == GeneratedDocumentTypes.HandoverMinutes)
        {
            var missing = HandoverMinutesRequired.Where(c => fields.Fields.Contains(c) && values.GetValueOrDefault(c) is null or "").ToList();
            if (missing.Count > 0 && !t.AllowHandwriting)
                throw new BusinessRuleException("DOCGEN_REQUIRED_DATA_MISSING",
                    "Biên bản bàn giao còn thiếu số liệu thực tế (diện tích, chỉ số điện / nước, ngày bàn giao). Nhập đủ trong biên bản bàn giao, " +
                    "hoặc dùng mẫu cho phép điền tay.", new Dictionary<string, string[]> { ["fields"] = missing.ToArray() });
            foreach (var c in missing) values[c] = HandwritingBlank;
        }
        var words = t.NumberWords ?? await TenantNumberWordsAsync(ct);
        var data = DocumentFormatter.Format(rec.DocumentType, values, blocks, fields, words);
        var template = await contents.ReadAsync(t.DocumentId, t.DocumentVersionNo, TemplateService.MaxTemplateBytes, ct);
        return (engine.Merge(template, data), DocumentFormatter.Hash(data));
    }

    private async Task<VietnameseNumberWordsOptions> TenantNumberWordsAsync(CancellationToken ct) =>
        NumberWordsSettings.Read(tenantSettings is null ? null : await tenantSettings.GetAsync(TenantSettingKeys.NumberWords, ct));

    private static string Category(string type) => type switch
    {
        GeneratedDocumentTypes.SaleContract or GeneratedDocumentTypes.DepositAgreement or GeneratedDocumentTypes.PaymentMethodAmendment => "CONTRACT",
        GeneratedDocumentTypes.HandoverNotice or GeneratedDocumentTypes.HandoverMinutes => "HANDOVER",
        _ => "FINANCE",
    };

    private static string Safe(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in Pii.NormalizeName(s).ToUpperInvariant()) sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-');
        return Trim(sb.ToString().Trim('-'), 60);
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    private const string Select = """
        SELECT Id, DocumentType, SourceEntity, SourceId, SourceReference, TemplateId, TemplateCode, TemplateVersionNo, DocumentId, DocumentVersionNo, FileName,
               DataSha256, FileSha256, ContainsPii, CreatedBy, CreatedAt, FileKind
        FROM ctr.GeneratedDocument
        """;

    private sealed record Row(long Id, string DocumentType, string SourceEntity, long SourceId, string SourceReference, long TemplateId, string TemplateCode,
        int TemplateVersionNo, long DocumentId, int DocumentVersionNo, string FileName, byte[] DataSha256, byte[] FileSha256, bool ContainsPii, long? CreatedBy,
        DateTime CreatedAt, string FileKind);

    private static GeneratedDocumentDto Map(Row x) => new(x.Id, x.DocumentType, x.SourceEntity, x.SourceId, x.SourceReference, x.TemplateId, x.TemplateCode,
        x.TemplateVersionNo, x.DocumentId, x.DocumentVersionNo, x.FileName, Hex(x.DataSha256), Hex(x.FileSha256), x.ContainsPii, x.CreatedBy, x.CreatedAt,
        x.FileKind);
}

/// <summary>
/// Formats typed merge values as printed on Vietnamese documents (ADR-085): dates dd/MM/yyyy, money #,##0 with dot grouping ("1.200.000.000"),
/// numbers up to two decimals, percentages with "%", and for every money field the amount in words under "<c>code.words</c>". Only the fields
/// the template uses are kept, so the data hash covers exactly what was printed.
/// </summary>
public static class DocumentFormatter
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static DocxMergeData Format(string type, MergeValues values, IReadOnlyDictionary<string, IReadOnlyList<MergeValues>> blocks, MergeFieldsDto used,
        VietnameseNumberWordsOptions? words = null)
    {
        var catalogue = DocumentFieldCatalogue.Fields(type);
        var outValues = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var code in used.Fields) outValues[code] = Text(code, values, catalogue, words);
        var outBlocks = new SortedDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>(StringComparer.Ordinal);
        foreach (var (block, codes) in used.Blocks)
        {
            var rowCatalogue = DocumentFieldCatalogue.BlockFields(type, block);
            var rows = new List<IReadOnlyDictionary<string, string>>();
            foreach (var row in blocks.GetValueOrDefault(block) ?? [])
            {
                var r = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var code in codes)
                    r[code] = rowCatalogue.ContainsKey(code) || row.ContainsKey(code) ? Text(code, row, rowCatalogue, words) : Text(code, values, catalogue, words);
                rows.Add(r);
            }
            outBlocks[block] = rows;
        }
        return new DocxMergeData(outValues, outBlocks);
    }

    public static string Text(string code, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, MergeFieldDto> catalogue,
        VietnameseNumberWordsOptions? words = null)
    {
        if (code.EndsWith(DocumentFieldCatalogue.WordsSuffix, StringComparison.Ordinal))
        {
            var baseCode = code[..^DocumentFieldCatalogue.WordsSuffix.Length];
            return values.GetValueOrDefault(baseCode) is { } v && ToDecimal(v) is { } d
                ? VietnameseNumberWords.ToVndWords(d, words ?? VietnameseNumberWordsOptions.Default) : "";
        }
        var value = values.GetValueOrDefault(code);
        if (value is null) return "";
        var kind = catalogue.TryGetValue(code, out var f) ? f.Kind : (MergeFieldKind?)null;
        return (kind, value) switch
        {
            (_, DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            (_, DateTime dt) => dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            (MergeFieldKind.Money, _) when ToDecimal(value) is { } m => Math.Round(m, 0, MidpointRounding.AwayFromZero).ToString("#,##0", Vi),
            (MergeFieldKind.Percent, _) when ToDecimal(value) is { } p => p.ToString("#,##0.##", Vi) + "%",
            (_, decimal or int or long or short or double) => ToDecimal(value)!.Value.ToString("#,##0.##", Vi),
            (_, bool b) => b ? "Có" : "Không",
            _ => value.ToString() ?? "",
        };
    }

    private static decimal? ToDecimal(object v) => v switch
    {
        decimal d => d, int i => i, long l => l, short s => s, double x => (decimal)x, _ => null,
    };

    /// <summary>SHA-256 of the merged data (canonical JSON: keys sorted, as printed).</summary>
    public static byte[] Hash(DocxMergeData data) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            values = new SortedDictionary<string, string>(data.Values.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal),
            blocks = new SortedDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>(
                data.Blocks.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal),
        }));
}

/// <summary>
/// The deal data printed around a record (ADR-085), read through the owning modules' contracts: legal entity, project, property, parties (CRM;
/// personal data only when asked), accepted quotation and its applied policies, deposits, contract (this module), schedule (the contract
/// snapshot for a sale contract, the live collection schedule otherwise) and non-sensitive custom fields.
/// </summary>
public sealed class DocumentDataComposer(IDbSession db, ICurrentUser me, ISalesContracting sales, ISalesDocumentData salesDocs,
    IPropertySalesDirectory properties, IProjectDirectory projects, ICustomerDocumentData customers, ICollectionQuery collection,
    ILegalEntityDirectory legalEntities, ICustomFieldMergeReader customFields, IUserDirectory users, IClock clock, IPaymentMethodDirectory methods)
    : RepositoryBase(db)
{
    private static readonly Dictionary<string, string> Roles = new()
    {
        ["BUYER"] = "Bên mua", ["CO_BUYER"] = "Đồng sở hữu", ["REPRESENTATIVE"] = "Người đại diện", ["AUTHORIZED_PERSON"] = "Người được ủy quyền",
        ["GUARANTOR"] = "Người bảo lãnh",
    };
    private static readonly Dictionary<string, string> Directions = new()
    {
        ["N"] = "Bắc", ["S"] = "Nam", ["E"] = "Đông", ["W"] = "Tây", ["NE"] = "Đông Bắc", ["NW"] = "Tây Bắc", ["SE"] = "Đông Nam", ["SW"] = "Tây Nam",
    };
    private static readonly Dictionary<string, string> IdTypes = new()
    {
        ["CCCD"] = "Căn cước công dân", ["CMND"] = "Chứng minh nhân dân", ["PASSPORT"] = "Hộ chiếu", ["BUSINESS_REG"] = "Giấy chứng nhận ĐKDN", ["OTHER"] = "Giấy tờ khác",
    };

    public async Task<(MergeValues Values, Dictionary<string, IReadOnlyList<MergeValues>> Blocks)> ComposeAsync(DocumentMergeRecord rec, bool includePii,
        IReadOnlySet<string> customFieldTypes, CancellationToken ct)
    {
        var v = new MergeValues { ["doc.today"] = clock.BusinessToday };
        var blocks = new Dictionary<string, IReadOnlyList<MergeValues>>(StringComparer.Ordinal);
        v["doc.generatedBy"] = (await users.GetUsersAsync([me.UserId], ct)).FirstOrDefault()?.FullName;
        if (await legalEntities.GetAsync(rec.LegalEntityId, ct) is { } le)
        {
            v["legalEntity.name"] = le.LegalName; v["legalEntity.shortName"] = le.ShortName; v["legalEntity.taxCode"] = le.TaxCode;
            v["legalEntity.enterpriseRegNo"] = le.EnterpriseRegNo; v["legalEntity.address"] = le.RegisteredAddress;
            v["legalEntity.representative"] = le.LegalRepName; v["legalEntity.representativeTitle"] = le.LegalRepTitle;
        }
        if (await projects.GetProjectAsync(rec.ProjectId, ct) is { } p) { v["project.code"] = p.ProjectCode; v["project.name"] = p.ProjectName; }

        var deal = rec.TransactionId is { } tx ? await sales.GetDealAsync(tx, ct) : null;
        long? contractId = rec.DocumentType == GeneratedDocumentTypes.SaleContract ? rec.RecordId : deal?.ContractId;
        if (deal is not null)
        {
            v["transaction.number"] = deal.TransactionNo;
            v["property.code"] = (await properties.CodesAsync([deal.PropertyId], ct)).GetValueOrDefault(deal.PropertyId);
            if (await properties.DocumentFactsAsync(deal.PropertyId, ct) is { } pf)
            {
                v["property.typeName"] = pf.TypeName; v["property.floorNo"] = pf.FloorNo; v["property.unitNo"] = pf.UnitNo;
                v["property.direction"] = pf.Direction is { } dir ? Directions.GetValueOrDefault(dir, dir) : null; v["property.view"] = pf.ViewDescription;
                v["property.bedrooms"] = pf.Bedrooms; v["property.bathrooms"] = pf.Bathrooms; v["property.netAreaM2"] = pf.NetAreaM2;
                v["property.grossAreaM2"] = pf.GrossAreaM2; v["property.landAreaM2"] = pf.LandAreaM2; v["property.floorAreaM2"] = pf.FloorAreaM2;
                v["property.landUseTerm"] = pf.LandUseTerm switch { "LONG_TERM" => "Lâu dài", "FIXED_TERM" => "Có thời hạn", var t => t };
                if (await projects.GetSubdivisionAsync(pf.SubdivisionId, ct) is { } sub)
                {
                    v["property.subdivisionCode"] = sub.SubdivisionCode; v["property.subdivisionName"] = sub.SubdivisionName;
                }
            }
            var partyIds = deal.Parties.Select(x => x.CustomerId).Prepend(deal.PrimaryCustomerId).Distinct().ToList();
            var parties = (await customers.PartiesAsync(partyIds, deal.LegalEntityId, includePii, rec.AuditEntity, rec.RecordId, ct)).ToDictionary(x => x.Id);
            if (parties.TryGetValue(deal.PrimaryCustomerId, out var buyer))
            {
                v["buyer.code"] = buyer.CustomerCode; v["buyer.fullName"] = buyer.FullName;
                v["buyer.type"] = buyer.CustomerType == "ORGANIZATION" ? "Tổ chức" : "Cá nhân"; v["buyer.nationality"] = buyer.NationalityCode;
                Pii(v, "buyer.", buyer.Pii);
            }
            blocks["parties"] = deal.Parties.Where(x => parties.ContainsKey(x.CustomerId)).Select(x =>
            {
                var c = parties[x.CustomerId];
                var row = new MergeValues { ["role"] = Roles.GetValueOrDefault(x.PartyRole, x.PartyRole), ["code"] = c.CustomerCode, ["fullName"] = c.FullName,
                    ["ownershipPct"] = x.OwnershipPct };
                Pii(row, "", c.Pii);
                return row;
            }).ToList();
            if (deal.AcceptedQuotation is { } q)
            {
                v["quotation.number"] = q.QuotationNo; v["price.listPriceExVat"] = q.PriceExVat; v["price.discountTotal"] = q.DiscountTotal;
                v["price.netPriceExVat"] = q.NetPriceExVat; v["price.landValueDeductible"] = q.LandValueDeductible; v["price.vatAmount"] = q.VatAmount;
                v["price.maintenanceFee"] = q.MaintenanceFee; v["price.totalPrice"] = q.TotalPrice;
                blocks["promotions"] = (await salesDocs.AppliedPoliciesAsync(q.Id, ct))
                    .Select(x => new MergeValues { ["code"] = x.PolicyCode, ["name"] = x.Description, ["amount"] = x.Amount }).ToList();
            }
            if ((deal.Deposits.LastOrDefault(d => d.Status != "CANCELLED") ?? deal.Deposits.LastOrDefault()) is { } dep)
            {
                v["deposit.number"] = dep.DepositNo; v["deposit.amount"] = dep.Amount; v["deposit.paidAmount"] = dep.PaidAmount;
            }
            // Printed after signing too: a deposit offset into the contract schedule is APPLIED but was still paid by the buyer.
            v["deposit.totalPaid"] = deal.Deposits.Where(d => d.Status is "PAID" or "APPLIED").Sum(d => d.PaidAmount);
            if (rec.DocumentType != GeneratedDocumentTypes.SaleContract && await collection.CurrentScheduleAsync(deal.TransactionId, ct) is { } schedule)
                blocks["installments"] = schedule.Installments.Where(i => i.Status != "CANCELLED").OrderBy(i => i.SeqNo).Select(i => new MergeValues
                {
                    ["seqNo"] = (int)i.SeqNo, ["name"] = i.Name, ["dueDate"] = i.DueDate, ["amountDue"] = i.AmountDue, ["amountPaid"] = i.AmountPaid,
                    ["outstanding"] = i.Outstanding, ["dueTerm"] = DueTermWording.Of(i.DueDate, i.DueTermText), ["dueTermText"] = i.DueTermText,
                }).ToList();
        }
        long? planId = deal?.AcceptedQuotation?.PaymentPlanTemplateId;
        if (contractId is { } cid && await FirstAsync<ContractRow>("""
                SELECT c.ContractNo, c.ContractValueExVat, c.VatAmount, c.ContractValueIncVat, c.MaintenanceFee, c.ExpectedSignDate, c.SignedDate,
                       c.EffectiveDate, v.SnapshotJson, c.PaymentPlanTemplateId
                FROM ctr.Contract c LEFT JOIN ctr.ContractVersion v ON v.ContractId = c.Id AND v.VersionNo = c.CurrentVersionNo
                WHERE c.Id = @cid AND c.IsDeleted = 0;
                """, new { cid }) is { } c)
        {
            v["contract.number"] = c.ContractNo; v["contract.valueExVat"] = c.ContractValueExVat; v["contract.vatAmount"] = c.VatAmount;
            v["contract.valueIncVat"] = c.ContractValueIncVat; v["contract.maintenanceFee"] = c.MaintenanceFee;
            v["contract.expectedSignDate"] = DateOnly.FromDateTime(c.ExpectedSignDate);
            v["contract.signedDate"] = c.SignedDate is { } sd ? DateOnly.FromDateTime(sd) : null;
            v["contract.effectiveDate"] = c.EffectiveDate is { } ed ? DateOnly.FromDateTime(ed) : null;
            planId = c.PaymentPlanTemplateId;
            if (rec.DocumentType == GeneratedDocumentTypes.SaleContract && c.SnapshotJson is { } json)
                blocks["installments"] = ContractSnapshot.FromJson(json).Schedule.OrderBy(i => i.SeqNo).Select(i => new MergeValues
                {
                    ["seqNo"] = (int)i.SeqNo, ["name"] = i.LineName, ["dueDate"] = i.DueDate, ["amountDue"] = i.AmountDue,
                    ["principalExVat"] = i.PrincipalExVat, ["vatAmount"] = i.Vat, ["dueTerm"] = DueTermWording.Of(i.DueDate, i.DueTermText),
                    ["dueTermText"] = i.DueTermText,
                }).ToList();
        }
        // ADR-089: the payment method and its late-penalty terms (versions are immutable once submitted).
        if (planId is { } pmId && await methods.GetAsync(pmId, ct) is { } pm)
        {
            v["paymentMethod.code"] = pm.PlanCode; v["paymentMethod.name"] = pm.PlanName;
            if (pm.Penalty is { } pen)
            {
                v["paymentMethod.penaltyRate"] = DueTermWording.Rate(pen.RateType, pen.RatePct, pen.FixedAmountPerDay);
                v["paymentMethod.penaltyGraceDays"] = (int)pen.GraceDays;
                v["paymentMethod.penaltyCap"] = DueTermWording.Cap(pen.CapBasis, pen.CapPct);
            }
        }

        async Task CustomAsync(string entityType, long? id, string prefix)
        {
            if (id is not { } eid || !customFieldTypes.Contains(entityType)) return;
            foreach (var (code, text) in await customFields.ValuesAsync(entityType, eid, ct)) v[prefix + code] = text;
        }
        await CustomAsync(CustomFieldEntityTypes.Contract, contractId, "cf.");
        await CustomAsync(CustomFieldEntityTypes.Property, deal?.PropertyId, "cf.property.");
        await CustomAsync(CustomFieldEntityTypes.Customer, deal?.PrimaryCustomerId, "cf.customer.");
        await CustomAsync(CustomFieldEntityTypes.Project, rec.ProjectId, "cf.project.");

        foreach (var (k, x) in rec.Values) v[k] = x;
        foreach (var (k, x) in rec.Blocks) blocks[k] = x;
        return (v, blocks);
    }

    private static void Pii(MergeValues target, string prefix, CustomerDocumentPii? pii)
    {
        if (pii is null) return;
        target[prefix + "idType"] = pii.IdType is { } t ? IdTypes.GetValueOrDefault(t, t) : null;
        target[prefix + "idNumber"] = pii.IdNumber;
        target[prefix + "idIssuedDate"] = pii.IdIssuedDate;
        target[prefix + "idIssuedPlace"] = pii.IdIssuedPlace;
        target[prefix + "dateOfBirth"] = pii.DateOfBirth;
        target[prefix + "address"] = pii.Address;
        target[prefix + "phone"] = pii.Phone;
        target[prefix + "email"] = pii.Email;
    }

    private sealed class ContractRow
    {
        public string ContractNo { get; init; } = "";
        public decimal ContractValueExVat { get; init; }
        public decimal VatAmount { get; init; }
        public decimal ContractValueIncVat { get; init; }
        public decimal MaintenanceFee { get; init; }
        public DateTime ExpectedSignDate { get; init; }
        public DateTime? SignedDate { get; init; }
        public DateTime? EffectiveDate { get; init; }
        public string? SnapshotJson { get; init; }
        public long PaymentPlanTemplateId { get; init; }
    }
}

/// <summary>Wording printed for payment terms (ADR-089).</summary>
public static class DueTermWording
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>The date when it is known (dd/MM/yyyy), otherwise the due term in words of the payment method.</summary>
    public static string? Of(DateOnly? dueDate, string? dueTermText) =>
        dueDate is { } d ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : dueTermText;

    public static string Rate(string rateType, decimal? ratePct, decimal? fixedAmountPerDay) => rateType switch
    {
        "PCT_PER_DAY" => $"{ratePct?.ToString("0.####", Vi)}%/ngày trên số tiền chậm trả",
        "PCT_PER_YEAR_ACT365" => $"{ratePct?.ToString("0.####", Vi)}%/năm (365 ngày) trên số tiền chậm trả",
        "FIXED_PER_DAY" => $"{fixedAmountPerDay?.ToString("#,##0", Vi)} đồng/ngày chậm trả",
        _ => rateType,
    };

    public static string Cap(string capBasis, decimal? capPct) => capBasis switch
    {
        "PCT_OF_OVERDUE" => $"Tối đa {capPct?.ToString("0.####", Vi)}% số tiền chậm trả",
        "PCT_OF_CONTRACT_VALUE" => $"Tối đa {capPct?.ToString("0.####", Vi)}% giá trị hợp đồng",
        _ => "Không giới hạn",
    };
}

/// <summary>Records of M11 / M09 documents are generated from: a sale contract (HĐMB) and a sales transaction (Thỏa thuận đặt cọc). Read only.</summary>
internal sealed class ContractDocumentSources(IDbSession db, IPermissionChecker permissions, IProjectAccess access, ISalesContracting sales)
    : RepositoryBase(db), IDocumentMergeSource
{
    public IReadOnlyCollection<string> DocumentTypes =>
        [GeneratedDocumentTypes.SaleContract, GeneratedDocumentTypes.DepositAgreement, GeneratedDocumentTypes.PaymentMethodAmendment];

    public async Task<DocumentMergeRecord> LoadAsync(string documentType, long recordId, CancellationToken ct = default)
    {
        if (documentType == GeneratedDocumentTypes.SaleContract)
        {
            permissions.Ensure(ContractPermissions.ContractView);
            var c = await FirstAsync<(long LegalEntityId, long ProjectId, long TransactionId, string ContractNo, string ContractKind)>("""
                SELECT LegalEntityId, ProjectId, TransactionId, ContractNo, ContractKind FROM ctr.Contract WHERE Id = @recordId AND IsDeleted = 0;
                """, new { recordId });
            if (c == default || !(await access.ForPermissionAsync(ContractPermissions.ContractView, ct)).Allows(c.ProjectId))
                throw new NotFoundException("Hợp đồng", recordId);
            return new DocumentMergeRecord(documentType, recordId, c.LegalEntityId, c.ProjectId, c.TransactionId, ContractService.Entity, c.ContractNo,
                new MergeValues { ["contract.kindCode"] = c.ContractKind }, new Dictionary<string, IReadOnlyList<MergeValues>>());
        }
        if (documentType == GeneratedDocumentTypes.PaymentMethodAmendment) return await AmendmentAsync(recordId, ct);
        if (documentType != GeneratedDocumentTypes.DepositAgreement) throw new NotFoundException("Hồ sơ", recordId);
        permissions.Ensure(SalesPermissions.TransactionView);
        var deal = await sales.GetDealAsync(recordId, ct);
        if (deal is null || !(await access.ForPermissionAsync(SalesPermissions.TransactionView, ct)).Allows(deal.ProjectId))
            throw new NotFoundException("Giao dịch", recordId);
        return new DocumentMergeRecord(documentType, recordId, deal.LegalEntityId, deal.ProjectId, deal.TransactionId, "sal.Transaction", deal.TransactionNo,
            new MergeValues(), new Dictionary<string, IReadOnlyList<MergeValues>>());
    }

    /// <summary>An approved payment method change after signing (ADR-090): the draft amendment while awaiting signature, the signed one after
    /// (ADR-092: effective date = signing date; empty until signed).</summary>
    private async Task<DocumentMergeRecord> AmendmentAsync(long recordId, CancellationToken ct)
    {
        permissions.Ensure(ContractPermissions.ContractView);
        var x = await FirstAsync<(long LegalEntityId, long ProjectId, long TransactionId, string ChangeNo, string Phase, string Status, string Reason,
            DateTime? EffectiveDate, decimal PaidAmount, int? ContractVersionNo, string PreviewJson, decimal FromTotalPrice, decimal ToTotalPrice,
            string? FormulaCode, int? FormulaVersionNo)>("""
            SELECT LegalEntityId, ProjectId, TransactionId, ChangeNo, Phase, Status, Reason, CAST(EffectiveDate AS datetime2) AS EffectiveDate, PaidAmount,
                   ContractVersionNo, PreviewJson, FromTotalPrice, ToTotalPrice, FormulaCode, FormulaVersionNo
            FROM ctr.PaymentMethodChange WHERE Id = @recordId AND IsDeleted = 0;
            """, new { recordId });
        if (x == default || !(await access.ForPermissionAsync(ContractPermissions.ContractView, ct)).Allows(x.ProjectId))
            throw new NotFoundException("Đề nghị đổi phương thức thanh toán", recordId);
        if (x.Phase != "AFTER_SIGNING" || x.Status is not ("APPROVED" or "SIGNED"))
            throw new BusinessRuleException("PMC_DOCUMENT_NOT_READY", "Chỉ in phụ lục cho đề nghị đổi phương thức sau ký đã được duyệt.");
        using var preview = System.Text.Json.JsonDocument.Parse(x.PreviewJson);
        // ADR-092 (BQ-192): approved but not yet signed = the draft amendment for the customer to sign; its installments are the approved new
        // schedule (the deal's current schedule is still the old one). Once signed, the amended schedule in force is printed.
        var blocks = new Dictionary<string, IReadOnlyList<MergeValues>>();
        if (x.Status == "APPROVED" && preview.RootElement.TryGetProperty("to", out var toSide) && toSide.TryGetProperty("installments", out var inst))
            blocks["installments"] = inst.EnumerateArray().Select(i =>
            {
                static decimal M(System.Text.Json.JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDecimal() : 0m;
                static string? S(System.Text.Json.JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
                DateOnly? due = S(i, "dueDate") is { } ds && DateOnly.TryParse(ds, System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : null;
                var amountDue = M(i, "amountDue");
                var amountPaid = M(i, "amountPaid");
                return new MergeValues
                {
                    ["seqNo"] = i.TryGetProperty("seqNo", out var sq) ? sq.GetInt32() : 0, ["name"] = S(i, "name"), ["dueDate"] = due,
                    ["amountDue"] = amountDue, ["amountPaid"] = amountPaid, ["outstanding"] = amountDue - amountPaid,
                    ["dueTerm"] = DueTermWording.Of(due, S(i, "dueTermText")), ["dueTermText"] = S(i, "dueTermText"),
                };
            }).ToList();
        string? Plan(string side) => preview.RootElement.TryGetProperty(side, out var s) && s.TryGetProperty("planName", out var n)
            && n.ValueKind == System.Text.Json.JsonValueKind.String ? n.GetString() : null;
        var values = new MergeValues
        {
            ["change.number"] = x.ChangeNo, ["change.reason"] = x.Reason,
            ["change.effectiveDate"] = x.EffectiveDate is { } e ? DateOnly.FromDateTime(e) : null,
            ["change.fromMethod"] = Plan("from"), ["change.toMethod"] = Plan("to"), ["change.paidAmount"] = x.PaidAmount,
            ["change.contractVersionNo"] = x.ContractVersionNo,
            ["change.oldTotalPrice"] = x.FromTotalPrice, ["change.newTotalPrice"] = x.ToTotalPrice, ["change.priceDifference"] = x.ToTotalPrice - x.FromTotalPrice,
            ["change.priceFormula"] = x.FormulaCode is { } fc ? $"{fc} v{x.FormulaVersionNo}" : null,
        };
        return new DocumentMergeRecord(GeneratedDocumentTypes.PaymentMethodAmendment, recordId, x.LegalEntityId, x.ProjectId, x.TransactionId,
            PaymentMethodChangeService.Entity, x.ChangeNo, values, blocks);
    }
}

/// <summary>
/// Tenant default of the amount-in-words variants (ADR-096, BQ-179; tenant setting DOCGEN_NUMBER_WORDS). A template may fix its own. View:
/// ctr.template.view; change: ctr.template.manage (legal). The grammar is fixed; only "linh/lẻ", "nghìn/ngàn", "tư/bốn" are choices.
/// </summary>
public sealed class NumberWordsSettings(IPermissionChecker permissions, ITenantSettings settings)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record Dto(VietnameseNumberWordsOptions Options, bool IsDefault, string Sample, IReadOnlyList<string> ZeroChoices,
        IReadOnlyList<string> ThousandChoices, IReadOnlyList<string> FourChoices);

    public static VietnameseNumberWordsOptions Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return VietnameseNumberWordsOptions.Default;
        try { return JsonSerializer.Deserialize<VietnameseNumberWordsOptions>(json, Json) is { IsValid: true } o ? o : VietnameseNumberWordsOptions.Default; }
        catch (JsonException) { return VietnameseNumberWordsOptions.Default; }
    }

    public async Task<Dto> GetAsync(CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateView);
        var json = await settings.GetAsync(TenantSettingKeys.NumberWords, ct);
        return ToDto(Read(json), json is null);
    }

    public async Task<Dto> SaveAsync(VietnameseNumberWordsOptions? r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var o = r ?? VietnameseNumberWordsOptions.Default;
        if (!o.IsValid) throw ValidationException.For("options", "Cách đọc số: linh/lẻ, nghìn/ngàn, tư/bốn.");
        await settings.SetAsync(TenantSettingKeys.NumberWords, JsonSerializer.Serialize(o, Json), ct);
        return ToDto(o, false);
    }

    private static Dto ToDto(VietnameseNumberWordsOptions o, bool isDefault) => new(o, isDefault, VietnameseNumberWords.ToVndWords(1_024_105m, o),
        VietnameseNumberWordsOptions.ZeroChoices, VietnameseNumberWordsOptions.ThousandChoices, VietnameseNumberWordsOptions.FourChoices);
}
