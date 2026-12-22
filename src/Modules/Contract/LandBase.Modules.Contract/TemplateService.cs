using System.Text.Json;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Contract;

public sealed record TemplateRequest(long? LegalEntityId, string? TemplateCode, string? TemplateName, string? ContractKind, long? ProjectId, long? DocumentId,
    DateOnly? EffectiveFrom, DateOnly? EffectiveTo);
public sealed record TemplateActionRequest(string? RowVersion, string? Reason);
public sealed record TemplateListQuery(string? ContractKind = null, string? Status = null, long? ProjectId = null, int Page = 1, int PageSize = 50,
    string? DocumentType = null, bool? MergeOnly = null);
public sealed record TemplateDto(long Id, long LegalEntityId, string TemplateCode, string TemplateName, string? ContractKind, long? ProjectId, int VersionNo,
    long DocumentId, int DocumentVersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Status, long? CreatedBy, DateTime CreatedAt,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? CloseReason, string RowVersion,
    string? DocumentType = null, MergeFieldsDto? MergeFields = null, bool ContainsPii = false, bool AllowHandwriting = false,
    VietnameseNumberWordsOptions? NumberWords = null);

/// <summary>A merge template upload (ADR-085): the .docx goes with the form; <c>contractKind</c> only for SALE_CONTRACT.</summary>
/// <param name="AllowHandwriting">ADR-096: handover minutes may be printed with blanks ("……") to fill in by hand when figures are missing.</param>
/// <param name="NumberWords">ADR-096: amount-in-words variants of this template (null = the tenant's setting).</param>
public sealed record MergeTemplateRequest(long? LegalEntityId, string? TemplateCode, string? TemplateName, string? DocumentType, string? ContractKind,
    long? ProjectId, DateOnly? EffectiveFrom, DateOnly? EffectiveTo, bool? AllowHandwriting = null, VietnameseNumberWordsOptions? NumberWords = null);
public sealed record TemplateFile(string FileName, long Length, Stream Content);
/// <summary>Fields and blocks found in a merge template and checked against the catalogue at upload.</summary>
public sealed record MergeFieldsDto(IReadOnlyList<string> Fields, IReadOnlyDictionary<string, IReadOnlyList<string>> Blocks);

/// <summary>
/// Contract templates (02 §8, 03 §3.6, ADR-020): a version is a file written by legal (stored in doc) with its kind, optional project and
/// effective dates; it is usable once approved through workflow CONTRACT_TEMPLATE by someone other than its author. A new wording is a new
/// version of the same code. ADR-085 adds merge templates in the same table (no second template table): a .docx with merge fields for one
/// document type, checked at upload against the field catalogue, approved through DOC_TEMPLATE (doc.template.approve) by someone other than
/// the uploader. An approved version is immutable (V112 / V149): a new wording is a new version.
/// </summary>
public sealed class TemplateService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IDocumentDirectory documents, IProjectDirectory projects,
    IWorkflowEngine workflow, IAuditLog audit, IClock clock, IDocxTemplateEngine engine, IDocumentIntake intake, ICustomFieldMergeReader customFields)
    : RepositoryBase(db)
{
    public const string Entity = "ctr.ContractTemplate";
    /// <summary>Largest merge template accepted (ADR-085).</summary>
    public const long MaxTemplateBytes = 5 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<TemplateDto> CreateAsync(TemplateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var le = Input.Required(r.LegalEntityId, "legalEntityId");
        if (!me.LegalEntityIds.Contains(le)) throw new ForbiddenException("Pháp nhân ngoài phạm vi làm việc của bạn.");
        var code = Input.Code(r.TemplateCode, "templateCode");
        var name = Input.Text(r.TemplateName, "templateName", 255);
        var kind = Input.OneOf(r.ContractKind, "contractKind", ContractStatus.TemplateKinds);
        var from = Input.Required(r.EffectiveFrom, "effectiveFrom");
        if (r.EffectiveTo is { } to && to < from) throw ValidationException.For("effectiveTo", "Phải từ ngày hiệu lực trở đi.");
        if (r.ProjectId is { } pid && (await projects.GetProjectAsync(pid, ct))?.LegalEntityId != le)
            throw ValidationException.For("projectId", "Dự án không thuộc pháp nhân.");
        var doc = await RequireDocumentAsync(Input.Required(r.DocumentId, "documentId"), le, "documentId", ct);
        try
        {
            var id = await Db.InTransactionAsync(() => InsertAsync(le, code, name, kind, r.ProjectId, doc.Id, doc.CurrentVersionNo, from, r.EffectiveTo,
                null, null, false, false, null, ct), ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Phiên bản mẫu vừa được người khác tạo. Thử lại.", "CTR_TEMPLATE_EXISTS");
        }
    }

    /// <summary>
    /// Uploads a .docx merge template as a new DRAFT version (ADR-085). Refused: not .docx (a macro-enabled .docm explicitly), larger than
    /// <see cref="MaxTemplateBytes"/>, unreadable / macros / malformed tokens or blocks, any field outside the catalogue of the document type
    /// (all listed), and custom fields marked sensitive. Whether it prints personal data is decided here and frozen with the version.
    /// </summary>
    public async Task<TemplateDto> UploadMergeTemplateAsync(MergeTemplateRequest r, TemplateFile file, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var le = Input.Required(r.LegalEntityId, "legalEntityId");
        if (!me.LegalEntityIds.Contains(le)) throw new ForbiddenException("Pháp nhân ngoài phạm vi làm việc của bạn.");
        var code = Input.Code(r.TemplateCode, "templateCode");
        var name = Input.Text(r.TemplateName, "templateName", 255);
        var type = Input.OneOf(r.DocumentType, "documentType", GeneratedDocumentTypes.All.ToArray());
        string? kind = type switch
        {
            GeneratedDocumentTypes.SaleContract => Input.OneOf(r.ContractKind, "contractKind", ContractStatus.SaleKinds),
            GeneratedDocumentTypes.DepositAgreement => "DEPOSIT_AGREEMENT",
            _ => null,
        };
        var from = Input.Required(r.EffectiveFrom, "effectiveFrom");
        if (r.EffectiveTo is { } to && to < from) throw ValidationException.For("effectiveTo", "Phải từ ngày hiệu lực trở đi.");
        if (r.ProjectId is { } pid && (await projects.GetProjectAsync(pid, ct))?.LegalEntityId != le)
            throw ValidationException.For("projectId", "Dự án không thuộc pháp nhân.");

        var fileName = Path.GetFileName(file.FileName ?? "");
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is ".docm" or ".dotm")
            throw new PayloadRejectedException("DOCGEN_MACRO_NOT_ALLOWED", "Không nhận tệp Word có macro (.docm). Lưu lại dưới dạng .docx.", 415);
        if (ext != ".docx") throw new PayloadRejectedException("DOCGEN_TEMPLATE_NOT_DOCX", "Mẫu phải là tệp Word .docx.", 415);
        if (file.Length > MaxTemplateBytes)
            throw new PayloadRejectedException("DOCGEN_TEMPLATE_TOO_LARGE", $"Mẫu tối đa {MaxTemplateBytes / (1024 * 1024)} MB.", 413);
        var bytes = await ReadLimitedAsync(file.Content, MaxTemplateBytes, ct);
        var inspection = engine.Inspect(bytes);
        if (inspection.Errors.Count > 0)
            throw new BusinessRuleException("DOCGEN_TEMPLATE_INVALID", "Mẫu không hợp lệ: " + string.Join(" ", inspection.Errors),
                new Dictionary<string, string[]> { ["file"] = inspection.Errors.ToArray() });
        var (unknown, sensitive, pii) = await CheckFieldsAsync(type, inspection, ct);
        if (sensitive.Count > 0)
            throw new BusinessRuleException("DOCGEN_SENSITIVE_FIELD",
                $"Mẫu dùng trường tuỳ chỉnh nhạy cảm (không được trộn vào tài liệu): {string.Join(", ", sensitive)}.",
                new Dictionary<string, string[]> { ["fields"] = sensitive.ToArray() });
        if (unknown.Count > 0)
            throw new BusinessRuleException("DOCGEN_UNKNOWN_FIELDS",
                $"Mẫu có trường không có trong danh mục của loại tài liệu này: {string.Join(", ", unknown)}.",
                new Dictionary<string, string[]> { ["fields"] = unknown.ToArray() });
        var fieldsJson = JsonSerializer.Serialize(new MergeFieldsDto(inspection.Fields, inspection.Blocks), Json);
        if (r.NumberWords is { IsValid: false })
            throw ValidationException.For("numberWords", "Cách đọc số: linh/lẻ, nghìn/ngàn, tư/bốn.");
        var numberWordsJson = r.NumberWords is null ? null : JsonSerializer.Serialize(r.NumberWords, Json);
        var handwriting = r.AllowHandwriting ?? false;
        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                using var content = new MemoryStream(bytes, writable: false);
                var doc = await intake.IntakeAsync(new DocumentIntakeRequest(le, $"Mẫu {code} – {name}", "TEMPLATE", fileName, bytes.Length, content,
                    [".docx"]), ct);
                return await InsertAsync(le, code, name, kind, r.ProjectId, doc.Id, doc.VersionNo, from, r.EffectiveTo, type, fieldsJson, pii, handwriting,
                    numberWordsJson, ct);
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Phiên bản mẫu vừa được người khác tạo. Thử lại.", "CTR_TEMPLATE_EXISTS");
        }
    }

    /// <summary>Fields outside the catalogue, sensitive custom fields, and whether personal data is printed.</summary>
    internal async Task<(List<string> Unknown, List<string> Sensitive, bool Pii)> CheckFieldsAsync(string type, DocxTemplateInspection inspection,
        CancellationToken ct)
    {
        var known = DocumentFieldCatalogue.Fields(type);
        var blocks = DocumentFieldCatalogue.Blocks(type).Select(b => b.Code).ToHashSet(StringComparer.Ordinal);
        var unknown = new List<string>();
        var sensitive = new List<string>();
        var pii = false;
        var definitions = new Dictionary<string, IReadOnlyList<CustomFieldMergeDefinition>>();
        async Task<bool> KnownAsync(string code, IReadOnlyDictionary<string, MergeFieldDto>? row)
        {
            if (row is not null && row.TryGetValue(code, out var bf)) { pii |= bf.Pii; return true; }
            if (known.TryGetValue(code, out var f)) { pii |= f.Pii; return true; }
            if (DocumentFieldCatalogue.CustomField(code) is not { } cf) return false;
            if (!definitions.TryGetValue(cf.EntityType, out var defs)) definitions[cf.EntityType] = defs = await customFields.DefinitionsAsync(cf.EntityType, ct);
            var def = defs.FirstOrDefault(d => d.FieldCode == cf.FieldCode && d.IsActive);
            if (def is null) return false;
            if (def.IsSensitive) sensitive.Add(code);
            return true;
        }
        foreach (var code in inspection.Fields)
            if (!await KnownAsync(code, null)) unknown.Add(code);
        foreach (var (block, codes) in inspection.Blocks)
        {
            if (!blocks.Contains(block)) { unknown.Add("#" + block); continue; }
            var row = DocumentFieldCatalogue.BlockFields(type, block);
            foreach (var code in codes)
                if (!await KnownAsync(code, row)) unknown.Add($"{block}.{code}");
        }
        return (unknown.Distinct().ToList(), sensitive.Distinct().ToList(), pii);
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream content, long max, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await content.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > max) throw new PayloadRejectedException("DOCGEN_TEMPLATE_TOO_LARGE", $"Mẫu tối đa {max / (1024 * 1024)} MB.", 413);
            ms.Write(buffer, 0, n);
        }
        if (ms.Length == 0) throw ValidationException.For("file", "Tệp rỗng.");
        return ms.ToArray();
    }

    /// <summary>Next version of the code (same legal entity, contract kind and document type as the earlier versions) as DRAFT.</summary>
    private async Task<long> InsertAsync(long le, string code, string name, string? kind, long? projectId, long documentId, int documentVersionNo,
        DateOnly from, DateOnly? effectiveTo, string? documentType, string? fieldsJson, bool containsPii, bool allowHandwriting, string? numberWordsJson,
        CancellationToken ct)
    {
        var version = await ScalarAsync<int>("""
            SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM ctr.ContractTemplate WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND TemplateCode = @code;
            """, new { me.TenantId, code });
        var other = await FirstAsync<(long LegalEntityId, string? ContractKind, string? DocumentType)>("""
            SELECT TOP 1 LegalEntityId, ContractKind, DocumentType FROM ctr.ContractTemplate WHERE TenantId = @TenantId AND TemplateCode = @code
            ORDER BY VersionNo DESC;
            """, new { me.TenantId, code });
        if (other != default && (other.LegalEntityId != le || other.ContractKind != kind || other.DocumentType != documentType))
            throw new BusinessRuleException("CTR_TEMPLATE_CODE_MISMATCH", "Mã mẫu đã dùng cho pháp nhân / loại hợp đồng / loại tài liệu khác.");
        var newId = await ScalarAsync<long>("""
            INSERT INTO ctr.ContractTemplate (TenantId, LegalEntityId, TemplateCode, TemplateName, ContractKind, ProjectId, VersionNo, DocumentId,
                DocumentVersionNo, EffectiveFrom, EffectiveTo, Status, DocumentType, MergeFieldsJson, ContainsPii, AllowHandwriting, NumberWordsJson, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @le, @code, @name, @kind, @projectId, @version, @documentId, @documentVersionNo, @from, @effectiveTo, 'DRAFT', @documentType,
                @fieldsJson, @containsPii, @allowHandwriting, @numberWordsJson, @UserId);
            """, new { me.TenantId, le, code, name, kind, projectId, version, documentId, documentVersionNo, from, effectiveTo, documentType, fieldsJson,
            containsPii, allowHandwriting, numberWordsJson, me.UserId });
        await audit.WriteAsync("CREATE", Entity, newId, after: new { code, version, kind, documentType, projectId, documentId, documentVersionNo, from,
            effectiveTo, containsPii, mergeFields = fieldsJson, allowHandwriting, numberWords = numberWordsJson }, legalEntityId: le, ct: ct);
        return newId;
    }

    /// <summary>DRAFT → PENDING_APPROVAL; workflow CONTRACT_TEMPLATE, or DOC_TEMPLATE for a merge template (ADR-085). The author is excluded.</summary>
    public async Task<TemplateDto> SubmitAsync(long id, TemplateActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var rv = Input.RowVersion(r.RowVersion);
        var t = await GetAsync(id, ct);
        if (t.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình mẫu đang nháp.");
        await RequireDocumentAsync(t.DocumentId, t.LegalEntityId, "documentId", ct);
        var (wfType, title) = t.DocumentType is null ? (TemplateWorkflowHandler.Type, "Mẫu hợp đồng") : (DocTemplateWorkflowHandler.Type, "Mẫu tài liệu");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.ContractTemplate SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { id, me.UserId, now = clock.UtcNow, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(wfType, id, $"{title} {t.TemplateCode} v{t.VersionNo} – {t.TemplateName}",
                $"{t.TemplateCode}-v{t.VersionNo}", null, t.LegalEntityId, TemplateApprovalHandler.Standard,
                new[] { t.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { Status = "DRAFT" }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: t.LegalEntityId,
                ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → CANCELLED.</summary>
    public Task<TemplateDto> DiscardAsync(long id, TemplateActionRequest r, CancellationToken ct = default) =>
        CloseAsync(id, r, "DRAFT", "CANCELLED", "DISCARD", "Chỉ bỏ mẫu đang nháp (đang chờ duyệt thì rút lại trước).", ct);

    /// <summary>APPROVED → RETIRED: no new contract uses it; contracts already drafted keep it (check TEMPLATE_CURRENT fails for drafts).</summary>
    public Task<TemplateDto> RetireAsync(long id, TemplateActionRequest r, CancellationToken ct = default) =>
        CloseAsync(id, r, "APPROVED", "RETIRED", "RETIRE", "Chỉ ngừng dùng mẫu đã duyệt.", ct);

    private async Task<TemplateDto> CloseAsync(long id, TemplateActionRequest r, string from, string to, string action, string message, CancellationToken ct)
    {
        permissions.Ensure(ContractPermissions.TemplateManage);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var t = await GetAsync(id, ct);
        if (t.Status != from) throw new BusinessRuleException("INVALID_TRANSITION", message);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.ContractTemplate SET Status = @to, CloseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @from AND RowVersion = @rv;
                    """, new { id, to, from, reason, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(action, Entity, id, before: new { Status = from }, after: new { Status = to, reason }, legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<TemplateDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateView);
        return Map(await FirstAsync<Row>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Mẫu hợp đồng", id));
    }

    public async Task<PagedResult<TemplateDto>> ListAsync(TemplateListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.TemplateView);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            kind = Input.OptionalOneOf(q.ContractKind, "contractKind", ContractStatus.TemplateKinds),
            status = Input.OptionalOneOf(q.Status, "status", ContractStatus.TemplateStatuses), q.ProjectId, skip = (page - 1) * size, size,
            docType = Input.OptionalOneOf(q.DocumentType, "documentType", GeneratedDocumentTypes.All.ToArray()), merge = q.MergeOnly,
        };
        const string where = """
            WHERE IsDeleted = 0 AND (@kind IS NULL OR ContractKind = @kind) AND (@status IS NULL OR Status = @status)
              AND (@ProjectId IS NULL OR ProjectId IS NULL OR ProjectId = @ProjectId) AND (@docType IS NULL OR DocumentType = @docType)
              AND (@merge IS NULL OR (@merge = 1 AND DocumentType IS NOT NULL) OR (@merge = 0 AND DocumentType IS NULL))
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ctr.ContractTemplate {where};", p);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY TemplateCode, VersionNo DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p))
            .Select(Map).ToList();
        return new PagedResult<TemplateDto>(rows, page, size, total);
    }

    internal async Task<DocumentRef> RequireDocumentAsync(long documentId, long legalEntityId, string field, CancellationToken ct)
    {
        var doc = await documents.GetAsync(documentId, ct);
        if (doc is null || doc.LegalEntityId != legalEntityId) throw ValidationException.For(field, "Tài liệu không tồn tại hoặc không thuộc pháp nhân.");
        return doc;
    }

    internal const string Select = """
        SELECT Id, LegalEntityId, TemplateCode, TemplateName, ContractKind, ProjectId, VersionNo, DocumentId, DocumentVersionNo, EffectiveFrom, EffectiveTo,
               Status, CreatedBy, CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, CloseReason, RowVersion, DocumentType, MergeFieldsJson,
               ContainsPii, AllowHandwriting, NumberWordsJson
        FROM ctr.ContractTemplate
        """;

    internal sealed record Row(long Id, long LegalEntityId, string TemplateCode, string TemplateName, string? ContractKind, long? ProjectId, int VersionNo,
        long DocumentId, int DocumentVersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Status, long? CreatedBy, DateTime CreatedAt,
        long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? CloseReason, byte[] RowVersion, string? DocumentType,
        string? MergeFieldsJson, bool ContainsPii, bool AllowHandwriting, string? NumberWordsJson)
    {
        public MergeFieldsDto? MergeFields => MergeFieldsJson is null ? null : JsonSerializer.Deserialize<MergeFieldsDto>(MergeFieldsJson, Json);
        public VietnameseNumberWordsOptions? NumberWords => NumberWordsJson is null ? null
            : JsonSerializer.Deserialize<VietnameseNumberWordsOptions>(NumberWordsJson, Json) is { IsValid: true } o ? o : null;
    }

    internal static TemplateDto Map(Row x) => new(x.Id, x.LegalEntityId, x.TemplateCode, x.TemplateName, x.ContractKind, x.ProjectId, x.VersionNo, x.DocumentId,
        x.DocumentVersionNo, x.EffectiveFrom, x.EffectiveTo, x.Status, x.CreatedBy, x.CreatedAt, x.SubmittedBy, x.SubmittedAt, x.ApprovedBy, x.ApprovedAt,
        x.CloseReason, Convert.ToBase64String(x.RowVersion), x.DocumentType, x.MergeFields, x.ContainsPii, x.AllowHandwriting, x.NumberWords);
}

/// <summary>End of a template approval: APPROVED (not by the author) / REJECTED / back to DRAFT. Shared by CONTRACT_TEMPLATE and DOC_TEMPLATE.</summary>
public abstract class TemplateApprovalHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Standard = "STANDARD";

    public abstract string DocumentType { get; }
    /// <summary>True for DOC_TEMPLATE (merge templates), false for CONTRACT_TEMPLATE (file templates).</summary>
    protected abstract bool Merge { get; }

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var t = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người soạn / tải mẫu lên không tự duyệt.", t.CreatedBy);   // ADR-129
        await SetAsync(o, t, "APPROVED", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "REJECTED", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<TemplateState> LoadAsync(long id)
    {
        var t = await FirstAsync<TemplateState>(
            "SELECT Id, LegalEntityId, Status, CreatedBy, DocumentType FROM ctr.ContractTemplate WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (t is null || (t.DocumentType is not null) != Merge) throw new NotFoundException("Mẫu hợp đồng", id);
        if (t.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Mẫu không ở trạng thái chờ duyệt.");
        return t;
    }

    private async Task SetAsync(WorkflowOutcome o, TemplateState t, string to, string action, bool approve, CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE ctr.ContractTemplate SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, t.Id });
        await audit.WriteAsync(action, TemplateService.Entity, t.Id, before: new { t.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: t.LegalEntityId, ct: ct);
    }

    private sealed record TemplateState(long Id, long LegalEntityId, string Status, long? CreatedBy, string? DocumentType);
}

/// <summary>CONTRACT_TEMPLATE: a file template (ADR-020), approved with ctr.template.approve.</summary>
public sealed class TemplateWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : TemplateApprovalHandler(db, audit, clock)
{
    public const string Type = "CONTRACT_TEMPLATE";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt mẫu hợp đồng", ContractModule.Code, ContractPermissions.TemplateApprove, [Standard]);

    public override string DocumentType => Type;
    protected override bool Merge => false;
}

/// <summary>DOC_TEMPLATE: a .docx merge template (ADR-085), approved with doc.template.approve (critical, human only, step-up) – never by the uploader.</summary>
public sealed class DocTemplateWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : TemplateApprovalHandler(db, audit, clock)
{
    public const string Type = "DOC_TEMPLATE";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt mẫu tài liệu (trộn trường)", ContractModule.Code,
        PlatformPermissions.DocumentTemplateApprove, [Standard]);

    public override string DocumentType => Type;
    protected override bool Merge => true;
}
