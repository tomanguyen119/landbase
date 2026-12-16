using System.Text.Json;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Property;

public sealed record PriceListRequest(long? ProjectId, string? PriceListCode, string? PriceListName, long? SubdivisionId, string? Status,
    string? RowVersion = null);
public sealed record PriceVersionRequest(DateTime? EffectiveFrom, string? PricingNote, long? CopyFromVersionId = null, string? RowVersion = null);
public sealed record PriceLineRequest(long PropertyId, decimal? UnitPriceExVat, decimal? PriceExVat, decimal? LandValueDeductible, string? Note,
    JsonElement? Factors);
public sealed record PriceLinesRequest(IReadOnlyList<PriceLineRequest>? Lines);
public sealed record PriceSubmitRequest(string? RowVersion);
public sealed record ReleaseRequest(IReadOnlyList<long>? PropertyIds, string? Reason);

public sealed record PriceListDto(long Id, long LegalEntityId, long ProjectId, string PriceListCode, string PriceListName, long? SubdivisionId,
    string CurrencyCode, string Status, long? ActiveVersionId, int? ActiveVersionNo, string RowVersion)
{
    public IReadOnlyList<PriceVersionDto>? Versions { get; init; }
}
public sealed record PriceVersionDto(long Id, long PriceListId, long ProjectId, int VersionNo, DateTime EffectiveFrom, DateTime? EffectiveTo, string Status,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, DateTime? ActivatedAt, string? PricingNote, int LineCount,
    decimal? TotalValueExVat, decimal? TotalPrice, string? RuleVersionsJson, DateTime? CalculatedAt, long? CreatedBy, bool Masked, string RowVersion);
public sealed record PriceLineDto(long Id, long PropertyId, string PropertyCode, string? FloorNo, string? UnitNo, string PriceAreaBasis, decimal? Area,
    decimal? UnitPriceExVat, decimal PriceExVat, decimal LandValueDeductible, decimal VatBase, decimal VatAmount, decimal PriceIncVat,
    decimal MaintenanceFee, decimal TotalPrice, string SalesStatus, string? Note);
public sealed record ActivePriceDto(long PropertyId, long PriceListId, string PriceListCode, long PriceListVersionId, int VersionNo, DateTime EffectiveFrom,
    decimal? UnitPriceExVat, decimal PriceExVat, decimal LandValueDeductible, decimal VatAmount, decimal PriceIncVat, decimal MaintenanceFee,
    decimal TotalPrice);
public sealed record ReleaseItemResult(long PropertyId, string FromStatus, string ToStatus, int StatusVersion);

/// <summary>
/// M06 price lists (03 §3.9, 06 §3.7): a price list per project (optionally per subdivision) holds versions; a version is priced as a DRAFT
/// (lines computed by <see cref="PriceCalculator"/> with the approved TAX_VAT / MAINTENANCE_FUND / PRICE_ROUNDING rules in force at its
/// effective date – no rule, no price), submitted to workflow PRICE_LIST (prices frozen from then on, V106) and becomes the selling price when
/// approved and its effective time has come (<see cref="PriceListActivator"/>). Versions other than the active/past ones are visible only with
/// prop.pricelist.unreleased.view (PRICING_UNRELEASED).
/// </summary>
public sealed class PriceListService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IBusinessRules rules, IWorkflowEngine workflow, IPropertyStatusService statuses, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string ListEntity = "prop.PriceList";
    public const string VersionEntity = "prop.PriceListVersion";
    public const int MaxLinesPerCall = 2000;
    private static readonly string[] Unsold = ["NOT_RELEASED", "READY_FOR_SALE", "AVAILABLE", "LOCKED"];
    private static readonly string[] Released = ["ACTIVE", "SUPERSEDED"];

    // ------------------------------------------------------------------ price lists

    public async Task<IReadOnlyList<PriceListDto>> ListAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListView);
        await ProjectAsync(projectId, PropertyPermissions.PriceListView, ct);
        return (await QueryAsync<PriceListRow>($"{ListSelect} WHERE l.ProjectId = @projectId AND l.IsDeleted = 0 ORDER BY l.PriceListCode;", new { projectId }))
            .Select(r => r.ToDto()).ToList();
    }

    public async Task<PriceListDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListView);
        var list = await LoadListAsync(id, PropertyPermissions.PriceListView, ct);
        var versions = (await QueryAsync<VersionRow>($"{VersionSelect} WHERE v.PriceListId = @id AND v.IsDeleted = 0 ORDER BY v.VersionNo DESC;", new { id }))
            .Select(ToVersionDto).ToList();
        return list.ToDto() with { Versions = versions };
    }

    public async Task<PriceListDto> SaveListAsync(long? id, PriceListRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListManage);
        var name = Text(r.PriceListName, "priceListName", 255);
        var status = string.IsNullOrWhiteSpace(r.Status) ? "ACTIVE" : r.Status.Trim().ToUpperInvariant();
        if (status is not ("ACTIVE" or "INACTIVE")) throw ValidationException.For("status", "ACTIVE hoặc INACTIVE.");
        return await Db.InTransactionAsync(async () =>
        {
            long listId;
            if (id is null)
            {
                var projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Bắt buộc.");
                var project = await ProjectAsync(projectId, PropertyPermissions.PriceListManage, ct);
                var code = Code(r.PriceListCode, "priceListCode");
                await CheckSubdivisionAsync(r.SubdivisionId, projectId, ct);
                try
                {
                    listId = await ScalarAsync<long>("""
                        INSERT prop.PriceList (TenantId, LegalEntityId, ProjectId, PriceListCode, PriceListName, SubdivisionId, Status, CreatedBy)
                        OUTPUT inserted.Id VALUES (@TenantId, @LegalEntityId, @projectId, @code, @name, @SubdivisionId, @status, @UserId);
                        """, new { me.TenantId, project.LegalEntityId, projectId, code, name, r.SubdivisionId, status, me.UserId });
                }
                catch (SqlException e) when (e.Number is 2601 or 2627)
                {
                    throw new ConflictException($"Mã bảng giá '{code}' đã tồn tại trong dự án.", "PROP_CODE_DUPLICATE");
                }
                await audit.WriteAsync("CREATE", ListEntity, listId, after: new { projectId, code, name, r.SubdivisionId }, legalEntityId: project.LegalEntityId, ct: ct);
            }
            else
            {
                listId = id.Value;
                var rowVersion = RowVersion(r.RowVersion);
                var before = await LoadListAsync(listId, PropertyPermissions.PriceListManage, ct);
                if (r.PriceListCode is not null && Code(r.PriceListCode, "priceListCode") != before.PriceListCode)
                    throw ValidationException.For("priceListCode", "Không đổi mã bảng giá.");
                if (r.SubdivisionId != before.SubdivisionId && before.VersionCount > 0)
                    throw ValidationException.For("subdivisionId", "Bảng giá đã có phiên bản, không đổi phạm vi phân khu.");
                await CheckSubdivisionAsync(r.SubdivisionId, before.ProjectId, ct);
                var n = await ExecAsync("""
                    UPDATE prop.PriceList SET PriceListName = @name, SubdivisionId = @SubdivisionId, Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @listId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                    """, new { name, r.SubdivisionId, status, me.UserId, listId, rowVersion });
                if (n == 0) throw new ConcurrencyConflictException();
                await audit.WriteAsync("UPDATE", ListEntity, listId, before: before.ToDto(), after: new { name, r.SubdivisionId, status },
                    legalEntityId: before.LegalEntityId, ct: ct);
            }
            return (await FirstAsync<PriceListRow>($"{ListSelect} WHERE l.Id = @listId;", new { listId }))!.ToDto();
        }, ct: ct);
    }

    // ------------------------------------------------------------------ versions

    /// <summary>New DRAFT version, optionally copying the lines of another version of the same list (recomputed with today's rules).</summary>
    public async Task<PriceVersionDto> CreateVersionAsync(long listId, PriceVersionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListManage);
        var list = await LoadListAsync(listId, PropertyPermissions.PriceListManage, ct);
        if (list.Status != "ACTIVE") throw new BusinessRuleException("PROP_PRICELIST_INACTIVE", "Bảng giá đã ngừng dùng.");
        var effectiveFrom = r.EffectiveFrom ?? throw ValidationException.For("effectiveFrom", "Bắt buộc.");
        var note = Optional(r.PricingNote, "pricingNote", 2000);
        var versionId = await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("SELECT Id FROM prop.PriceList WITH (UPDLOCK, ROWLOCK) WHERE Id = @listId;", new { listId });
            var no = await ScalarAsync<int>("SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM prop.PriceListVersion WHERE PriceListId = @listId;", new { listId });
            var vid = await ScalarAsync<long>("""
                INSERT prop.PriceListVersion (TenantId, LegalEntityId, PriceListId, ProjectId, VersionNo, EffectiveFrom, PricingNote, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @LegalEntityId, @listId, @ProjectId, @no, @effectiveFrom, @note, @UserId);
                """, new { me.TenantId, list.LegalEntityId, listId, list.ProjectId, no, effectiveFrom, note, me.UserId });
            await audit.WriteAsync("CREATE", VersionEntity, vid, after: new { listId, no, effectiveFrom, r.CopyFromVersionId }, legalEntityId: list.LegalEntityId, ct: ct);
            return vid;
        }, ct: ct);
        if (r.CopyFromVersionId is { } from)
        {
            var source = await FirstAsync<VersionRow>($"{VersionSelect} WHERE v.Id = @from AND v.PriceListId = @listId AND v.IsDeleted = 0;", new { from, listId })
                ?? throw ValidationException.For("copyFromVersionId", "Phiên bản nguồn không thuộc bảng giá này.");
            EnsureCanSee(source.Status);
            var lines = (await QueryAsync<LineSource>("""
                SELECT l.PropertyId, l.UnitPriceExVat, CASE WHEN l.UnitPriceExVat IS NULL THEN l.PriceExVat END AS PriceExVat, l.LandValueDeductible, l.Note
                FROM prop.PriceListLine l JOIN prop.Property p ON p.Id = l.PropertyId AND p.IsDeleted = 0
                WHERE l.PriceListVersionId = @from AND p.SalesStatus IN @Unsold;
                """, new { from, Unsold })).Select(x => x.ToRequest()).ToList();
            if (lines.Count > 0) await UpsertLinesAsync(versionId, new PriceLinesRequest(lines), ct);
        }
        return await GetVersionAsync(versionId, ct);
    }

    public async Task<PriceVersionDto> GetVersionAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListView);
        var v = await LoadVersionAsync(versionId, PropertyPermissions.PriceListView, ct);
        return ToVersionDto(v);
    }

    public async Task<PriceVersionDto> UpdateVersionAsync(long versionId, PriceVersionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListManage);
        var rowVersion = RowVersion(r.RowVersion);
        var v = await LoadVersionAsync(versionId, PropertyPermissions.PriceListManage, ct);
        RequireDraft(v);
        var effectiveFrom = r.EffectiveFrom ?? throw ValidationException.For("effectiveFrom", "Bắt buộc.");
        var note = Optional(r.PricingNote, "pricingNote", 2000);
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE prop.PriceListVersion SET EffectiveFrom = @effectiveFrom, PricingNote = @note, CalculatedAt = NULL, RuleVersionsJson = NULL,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @versionId AND Status = 'DRAFT' AND RowVersion = @rowVersion;
                """, new { effectiveFrom, note, me.UserId, versionId, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", VersionEntity, versionId, before: new { v.EffectiveFrom, v.PricingNote }, after: new { effectiveFrom, note },
                legalEntityId: v.LegalEntityId, ct: ct);
        }, ct: ct);
        // Rules are resolved at the effective date: a new date may mean other rates.
        await RecalculateAsync(versionId, ct);
        return await GetVersionAsync(versionId, ct);
    }

    public async Task<IReadOnlyList<PriceLineDto>> LinesAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListView);
        await LoadVersionAsync(versionId, PropertyPermissions.PriceListView, ct, requireVisible: true);
        return (await QueryAsync<PriceLineDto>($"{LineSelect} WHERE l.PriceListVersionId = @versionId ORDER BY p.FloorNo, p.UnitNo, p.PropertyCode;",
            new { versionId })).ToList();
    }

    /// <summary>Adds or replaces lines of a DRAFT version (≤ 2000 per call); each line is computed here, never taken from the client.</summary>
    public async Task<PriceVersionDto> UpsertLinesAsync(long versionId, PriceLinesRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListManage);
        var input = r.Lines ?? throw ValidationException.For("lines", "Bắt buộc.");
        if (input.Count is 0 or > MaxLinesPerCall) throw ValidationException.For("lines", $"Từ 1 đến {MaxLinesPerCall} dòng mỗi lần.");
        if (input.Select(l => l.PropertyId).Distinct().Count() != input.Count) throw ValidationException.For("lines", "Một sản phẩm xuất hiện hai lần.");
        var v = await LoadVersionAsync(versionId, PropertyPermissions.PriceListManage, ct);
        RequireDraft(v);
        var list = (await FirstAsync<PriceListRow>($"{ListSelect} WHERE l.Id = @PriceListId;", new { v.PriceListId }))!;
        var props = await PropertiesAsync(input.Select(l => l.PropertyId).ToArray());
        var errors = new Dictionary<string, string[]>();
        foreach (var l in input)
        {
            if (!props.TryGetValue(l.PropertyId, out var p) || p.ProjectId != v.ProjectId || (list.SubdivisionId is { } sid && p.SubdivisionId != sid))
                errors[$"lines[{l.PropertyId}]"] = ["Sản phẩm không thuộc dự án/phân khu của bảng giá."];
            else if (!Unsold.Contains(p.SalesStatus))
                errors[$"lines[{l.PropertyId}]"] = [$"Sản phẩm đang ở trạng thái {p.SalesStatus}, không định giá lại trong bảng giá."];
        }
        if (errors.Count > 0) throw new ValidationException("Một số dòng bảng giá không hợp lệ.", errors);
        var pricer = new RulePricer(rules, v.LegalEntityId, v.ProjectId, clock.ToBusinessDate(v.EffectiveFrom));
        var computed = new List<(PriceLineRequest In, PriceLine Line)>();
        foreach (var l in input)
        {
            try { computed.Add((l, await pricer.PriceAsync(ToInput(l), props[l.PropertyId].ToPriced(), ct))); }
            catch (ValidationException e) { throw new ValidationException(e.Message, e.Details!.ToDictionary(kv => $"lines[{l.PropertyId}].{kv.Key}", kv => kv.Value)); }
        }
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("SELECT Id FROM prop.PriceListVersion WITH (UPDLOCK, ROWLOCK) WHERE Id = @versionId AND Status = 'DRAFT';", new { versionId });
            foreach (var (i, line) in computed)
            {
                var p = new
                {
                    me.TenantId, versionId, line.PropertyId, line.UnitPriceExVat, line.PriceExVat, line.LandValueDeductible, line.VatBase, line.VatAmount,
                    line.PriceIncVat, line.MaintenanceFee, line.TotalPrice, Factors = i.Factors is { } f ? f.GetRawText() : null,
                    Note = Optional(i.Note, "note", 500), me.UserId,
                };
                if (await ExecAsync("""
                        UPDATE prop.PriceListLine SET UnitPriceExVat = @UnitPriceExVat, PriceExVat = @PriceExVat, LandValueDeductible = @LandValueDeductible,
                            VatBase = @VatBase, VatAmount = @VatAmount, PriceIncVat = @PriceIncVat, MaintenanceFee = @MaintenanceFee, TotalPrice = @TotalPrice,
                            FactorsJson = @Factors, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE PriceListVersionId = @versionId AND PropertyId = @PropertyId;
                        """, p) == 0)
                    await ExecAsync("""
                        INSERT prop.PriceListLine (TenantId, PriceListVersionId, PropertyId, UnitPriceExVat, PriceExVat, LandValueDeductible, VatBase, VatAmount,
                            PriceIncVat, MaintenanceFee, TotalPrice, FactorsJson, Note, CreatedBy)
                        VALUES (@TenantId, @versionId, @PropertyId, @UnitPriceExVat, @PriceExVat, @LandValueDeductible, @VatBase, @VatAmount, @PriceIncVat,
                            @MaintenanceFee, @TotalPrice, @Factors, @Note, @UserId);
                        """, p);
            }
            await RefreshTotalsAsync(versionId, null);
            await audit.WriteAsync("LINES_UPSERT", VersionEntity, versionId, after: new { count = computed.Count, properties = computed.Select(c => c.Line.PropertyId) },
                legalEntityId: v.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetVersionAsync(versionId, ct);
    }

    public async Task<PriceVersionDto> DeleteLineAsync(long versionId, long propertyId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListManage);
        var v = await LoadVersionAsync(versionId, PropertyPermissions.PriceListManage, ct);
        RequireDraft(v);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("DELETE FROM prop.PriceListLine WHERE PriceListVersionId = @versionId AND PropertyId = @propertyId;", new { versionId, propertyId }) == 0)
                throw new NotFoundException("Dòng bảng giá", propertyId);
            await RefreshTotalsAsync(versionId, null);
            await audit.WriteAsync("LINE_DELETE", VersionEntity, versionId, after: new { propertyId }, legalEntityId: v.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetVersionAsync(versionId, ct);
    }

    /// <summary>Recomputes every line of a DRAFT with the rules in force at its effective date; returns the rule versions used.</summary>
    public async Task<PriceVersionDto> RecalculateAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListManage);
        var v = await LoadVersionAsync(versionId, PropertyPermissions.PriceListManage, ct);
        RequireDraft(v);
        await Db.InTransactionAsync(async () => await RecalculateInTxAsync(v, ct), ct: ct);
        return await GetVersionAsync(versionId, ct);
    }

    private async Task<RulePricer> RecalculateInTxAsync(VersionRow v, CancellationToken ct)
    {
        await ExecAsync("SELECT Id FROM prop.PriceListVersion WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND Status = 'DRAFT';", new { v.Id });
        var lines = (await QueryAsync<LineSource>("""
            SELECT PropertyId, UnitPriceExVat, CASE WHEN UnitPriceExVat IS NULL THEN PriceExVat END AS PriceExVat, LandValueDeductible, Note
            FROM prop.PriceListLine WHERE PriceListVersionId = @Id;
            """, new { v.Id })).Select(x => x.ToRequest()).ToList();
        var props = await PropertiesAsync(lines.Select(l => l.PropertyId).ToArray());
        var pricer = new RulePricer(rules, v.LegalEntityId, v.ProjectId, clock.ToBusinessDate(v.EffectiveFrom));
        foreach (var l in lines)
        {
            var line = await pricer.PriceAsync(ToInput(l), props[l.PropertyId].ToPriced(), ct);
            await ExecAsync("""
                UPDATE prop.PriceListLine SET PriceExVat = @PriceExVat, LandValueDeductible = @LandValueDeductible, VatBase = @VatBase, VatAmount = @VatAmount,
                    PriceIncVat = @PriceIncVat, MaintenanceFee = @MaintenanceFee, TotalPrice = @TotalPrice, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE PriceListVersionId = @Id AND PropertyId = @PropertyId;
                """, new
            {
                line.PriceExVat, line.LandValueDeductible, line.VatBase, line.VatAmount, line.PriceIncVat, line.MaintenanceFee, line.TotalPrice, me.UserId,
                v.Id, line.PropertyId,
            });
        }
        await RefreshTotalsAsync(v.Id, pricer.UsedJson());
        return pricer;
    }

    /// <summary>
    /// Submits a DRAFT: every line is recomputed, the rule versions used are recorded (core.BusinessRuleEvaluation) and frozen with the version,
    /// then workflow PRICE_LIST starts. A property may be priced by only one price list at a time (PROP_PRICE_LINE_CONFLICT).
    /// </summary>
    public async Task<PriceVersionDto> SubmitAsync(long versionId, PriceSubmitRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListManage);
        var rowVersion = RowVersion(r.RowVersion);
        var v = await LoadVersionAsync(versionId, PropertyPermissions.PriceListManage, ct);
        RequireDraft(v);
        if (!v.RowVersion.AsSpan().SequenceEqual(rowVersion)) throw new ConcurrencyConflictException();
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM prop.PriceListLine WHERE PriceListVersionId = @versionId;", new { versionId }) == 0)
                throw new BusinessRuleException("PROP_PRICELIST_EMPTY", "Phiên bản bảng giá chưa có dòng nào.");
            var conflicts = (await QueryAsync<string>("""
                SELECT DISTINCT TOP (50) p.PropertyCode
                FROM prop.PriceListLine l
                JOIN prop.PriceListLine o ON o.PropertyId = l.PropertyId AND o.PriceListVersionId <> l.PriceListVersionId
                JOIN prop.PriceListVersion ov ON ov.Id = o.PriceListVersionId AND ov.IsDeleted = 0 AND ov.Status IN ('PENDING_APPROVAL', 'APPROVED', 'ACTIVE')
                JOIN prop.Property p ON p.Id = l.PropertyId
                WHERE l.PriceListVersionId = @versionId AND ov.PriceListId <> @PriceListId;
                """, new { versionId, v.PriceListId })).ToList();
            if (conflicts.Count > 0)
                throw new BusinessRuleException("PROP_PRICE_LINE_CONFLICT", "Một số sản phẩm đang thuộc bảng giá khác (chờ duyệt/đã duyệt/hiệu lực).",
                    new Dictionary<string, string[]> { ["propertyCodes"] = conflicts.ToArray() });
            var pricer = await RecalculateInTxAsync(v, ct);
            var context = JsonSerializer.Serialize(new { priceListId = v.PriceListId, versionNo = v.VersionNo, effectiveFrom = v.EffectiveFrom });
            foreach (var rule in pricer.Used)
                await rules.RecordEvaluationAsync(rule, VersionEntity, versionId, context, JsonSerializer.Serialize(new { result = "PRICED" }), ct);
            var totals = await FirstAsync<(int LineCount, decimal TotalPrice)>("SELECT LineCount, TotalPrice FROM prop.PriceListVersion WHERE Id = @versionId;",
                new { versionId });
            await ExecAsync("""
                UPDATE prop.PriceListVersion SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(),
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @versionId AND Status = 'DRAFT';
                """, new { me.UserId, versionId });
            await audit.WriteAsync("SUBMIT", VersionEntity, versionId, after: new { totals.LineCount, totals.TotalPrice, rules = pricer.UsedJson() },
                legalEntityId: v.LegalEntityId, ct: ct);
            var list = (await FirstAsync<PriceListRow>($"{ListSelect} WHERE l.Id = @PriceListId;", new { v.PriceListId }))!;
            await workflow.SubmitAsync(new WorkflowSubmission(PriceListWorkflowHandler.DocumentType, versionId,
                $"Bảng giá {list.PriceListCode} – phiên bản {v.VersionNo} ({totals.LineCount} sản phẩm)", $"{list.PriceListCode}-V{v.VersionNo}",
                totals.TotalPrice, v.LegalEntityId), ct);
        }, ct: ct);
        return await GetVersionAsync(versionId, ct);
    }

    // ------------------------------------------------------------------ selling price and release

    /// <summary>The selling price of a property: its line in the ACTIVE version of a price list (null when it has none).</summary>
    public async Task<ActivePriceDto?> ActivePriceAsync(long propertyId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PriceListView);
        var projectId = await FirstAsync<long?>("SELECT ProjectId FROM prop.Property WHERE Id = @propertyId AND IsDeleted = 0;", new { propertyId });
        if (projectId is null || !(await access.ForPermissionAsync(PropertyPermissions.PriceListView, ct)).Allows(projectId.Value))
            throw new NotFoundException("Sản phẩm", propertyId);
        return await FirstAsync<ActivePriceDto>("""
            SELECT l.PropertyId, pl.Id AS PriceListId, pl.PriceListCode, v.Id AS PriceListVersionId, v.VersionNo, v.EffectiveFrom, l.UnitPriceExVat,
                   l.PriceExVat, l.LandValueDeductible, l.VatAmount, l.PriceIncVat, l.MaintenanceFee, l.TotalPrice
            FROM prop.PriceListLine l
            JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId AND v.Status = 'ACTIVE' AND v.IsDeleted = 0
            JOIN prop.PriceList pl ON pl.Id = v.PriceListId AND pl.IsDeleted = 0 AND pl.Status = 'ACTIVE'
            WHERE l.PropertyId = @propertyId;
            """, new { propertyId });
    }

    /// <summary>
    /// Opens properties for sale (READY_FOR_SALE → AVAILABLE, 10 §5.1): needs prop.property.release, the subdivision's sales gate ≥ HOLD and an
    /// active price – checked by the status service for each property. All or nothing: one failure ⇒ PROP_RELEASE_FAILED with the reasons.
    /// </summary>
    public async Task<IReadOnlyList<ReleaseItemResult>> ReleaseAsync(ReleaseRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.Release);
        var ids = (r.PropertyIds ?? []).Distinct().ToArray();
        if (ids.Length is 0 or > 500) throw ValidationException.For("propertyIds", "Từ 1 đến 500 sản phẩm mỗi lần.");
        var reason = Optional(r.Reason, "reason", 1000);
        var scope = await access.ForPermissionAsync(PropertyPermissions.Release, ct);
        var projectsOf = (await QueryAsync<(long Id, long ProjectId)>("SELECT Id, ProjectId FROM prop.Property WHERE Id IN @ids AND IsDeleted = 0;", new { ids }))
            .ToDictionary(x => x.Id, x => x.ProjectId);
        var errors = new Dictionary<string, string[]>();
        foreach (var id in ids.Where(id => !projectsOf.TryGetValue(id, out var pid) || !scope.Allows(pid)))
            errors[id.ToString()] = ["NOT_FOUND"];
        Func<long, StatusChangeCommand> command = id => new StatusChangeCommand(id, StatusDimensions.Sales, "AVAILABLE", "prop", TriggerKinds.Command,
            SourceType: "Release", Reason: reason);
        foreach (var id in ids.Where(id => !errors.ContainsKey(id.ToString())))
        {
            var preview = await statuses.PreviewAsync(command(id), ct);
            if (!preview.Allowed) errors[id.ToString()] = [preview.ErrorCode ?? "NOT_ALLOWED", preview.Message ?? ""];
        }
        if (errors.Count > 0)
            throw new BusinessRuleException("PROP_RELEASE_FAILED", "Không mở bán được một số sản phẩm; không sản phẩm nào được mở bán.", errors);
        return await Db.InTransactionAsync(async () =>
        {
            var results = new List<ReleaseItemResult>();
            foreach (var id in ids)
            {
                var res = await statuses.ChangeAsync(command(id), ct);
                results.Add(new ReleaseItemResult(id, res.FromStatus, res.ToStatus, res.StatusVersion));
            }
            await audit.WriteAsync("RELEASE", PropertyService.EntityName, null, after: new { propertyIds = ids, reason }, ct: ct);
            return results;
        }, ct: ct);
    }

    // ------------------------------------------------------------------ helpers

    private const string ListSelect = """
        SELECT l.Id, l.LegalEntityId, l.ProjectId, l.PriceListCode, l.PriceListName, l.SubdivisionId, l.CurrencyCode, l.Status,
               (SELECT TOP (1) a.Id FROM prop.PriceListVersion a WHERE a.PriceListId = l.Id AND a.Status = 'ACTIVE' AND a.IsDeleted = 0) AS ActiveVersionId,
               (SELECT TOP (1) a.VersionNo FROM prop.PriceListVersion a WHERE a.PriceListId = l.Id AND a.Status = 'ACTIVE' AND a.IsDeleted = 0) AS ActiveVersionNo,
               (SELECT COUNT(*) FROM prop.PriceListVersion c WHERE c.PriceListId = l.Id AND c.IsDeleted = 0) AS VersionCount, l.RowVersion
        FROM prop.PriceList l
        """;
    internal const string VersionSelect = """
        SELECT v.Id, v.LegalEntityId, v.PriceListId, v.ProjectId, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status, v.SubmittedBy, v.SubmittedAt,
               v.ApprovedBy, v.ApprovedAt, v.ActivatedAt, v.PricingNote, v.LineCount, v.TotalValueExVat, v.TotalPrice, v.RuleVersionsJson, v.CalculatedAt,
               v.CreatedBy, v.RowVersion
        FROM prop.PriceListVersion v
        """;
    private const string LineSelect = """
        SELECT l.Id, l.PropertyId, p.PropertyCode, p.FloorNo, p.UnitNo, p.PriceAreaBasis,
               CASE p.PriceAreaBasis WHEN 'NET' THEN p.NetAreaM2 WHEN 'GROSS' THEN p.GrossAreaM2 WHEN 'LAND' THEN p.LandAreaM2 WHEN 'FLOOR' THEN p.FloorAreaM2 END AS Area,
               l.UnitPriceExVat, l.PriceExVat, l.LandValueDeductible, l.VatBase, l.VatAmount, l.PriceIncVat, l.MaintenanceFee, l.TotalPrice, p.SalesStatus, l.Note
        FROM prop.PriceListLine l JOIN prop.Property p ON p.Id = l.PropertyId
        """;

    private async Task RefreshTotalsAsync(long versionId, string? ruleVersionsJson) =>
        await ExecAsync("""
            UPDATE v SET LineCount = x.n, TotalValueExVat = x.ex, TotalPrice = x.total, RuleVersionsJson = @ruleVersionsJson,
                CalculatedAt = CASE WHEN @ruleVersionsJson IS NULL THEN NULL ELSE SYSUTCDATETIME() END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            FROM prop.PriceListVersion v
            CROSS APPLY (SELECT COUNT(*) AS n, ISNULL(SUM(PriceExVat), 0) AS ex, ISNULL(SUM(TotalPrice), 0) AS total
                         FROM prop.PriceListLine WHERE PriceListVersionId = v.Id) x
            WHERE v.Id = @versionId AND v.Status = 'DRAFT';
            """, new { versionId, ruleVersionsJson, me.UserId });

    private PriceVersionDto ToVersionDto(VersionRow v)
    {
        var masked = !Released.Contains(v.Status) && !permissions.Has(PropertyPermissions.PriceListUnreleasedView);
        return new PriceVersionDto(v.Id, v.PriceListId, v.ProjectId, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status, v.SubmittedBy, v.SubmittedAt,
            v.ApprovedBy, v.ApprovedAt, v.ActivatedAt, masked ? null : v.PricingNote, v.LineCount, masked ? null : v.TotalValueExVat,
            masked ? null : v.TotalPrice, masked ? null : v.RuleVersionsJson, v.CalculatedAt, v.CreatedBy, masked, Convert.ToBase64String(v.RowVersion));
    }

    private void EnsureCanSee(string status)
    {
        if (!Released.Contains(status)) permissions.Ensure(PropertyPermissions.PriceListUnreleasedView);
    }

    private static void RequireDraft(VersionRow v)
    {
        if (v.Status != "DRAFT")
            throw new BusinessRuleException("PROP_PRICELIST_NOT_DRAFT", "Chỉ sửa được phiên bản nháp; phiên bản đã trình/duyệt không đổi giá.");
    }

    private static PriceLineInput ToInput(PriceLineRequest l) => new(l.PropertyId, l.UnitPriceExVat, l.PriceExVat, l.LandValueDeductible, l.Note, l.Factors);

    private async Task<ProjectInfo> ProjectAsync(long projectId, string permission, CancellationToken ct)
    {
        var p = await projects.GetProjectAsync(projectId, ct);
        if (p is null || !(await access.ForPermissionAsync(permission, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        return p;
    }

    private async Task CheckSubdivisionAsync(long? subdivisionId, long projectId, CancellationToken ct)
    {
        if (subdivisionId is not { } sid) return;
        var s = await projects.GetSubdivisionAsync(sid, ct);
        if (s is null || s.ProjectId != projectId) throw ValidationException.For("subdivisionId", "Phân khu không thuộc dự án.");
    }

    private async Task<PriceListRow> LoadListAsync(long id, string permission, CancellationToken ct)
    {
        var row = await FirstAsync<PriceListRow>($"{ListSelect} WHERE l.Id = @id AND l.IsDeleted = 0;", new { id });
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Bảng giá", id);
        return row;
    }

    private async Task<VersionRow> LoadVersionAsync(long id, string permission, CancellationToken ct, bool requireVisible = false)
    {
        var row = await FirstAsync<VersionRow>($"{VersionSelect} WHERE v.Id = @id AND v.IsDeleted = 0;", new { id });
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Phiên bản bảng giá", id);
        if (requireVisible) EnsureCanSee(row.Status);
        return row;
    }

    private async Task<Dictionary<long, PropRow>> PropertiesAsync(long[] ids) =>
        ids.Length == 0 ? [] : (await QueryAsync<PropRow>("""
            SELECT Id, ProjectId, SubdivisionId, PropertyTypeId, PriceAreaBasis, NetAreaM2, GrossAreaM2, LandAreaM2, FloorAreaM2, SalesStatus
            FROM prop.Property WHERE Id IN @ids AND IsDeleted = 0;
            """, new { ids })).ToDictionary(p => p.Id);

    private static string Text(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || text.Length > max) throw ValidationException.For(field, $"Bắt buộc, tối đa {max} ký tự.");
        return text;
    }

    private static string? Optional(string? value, string field, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return text;
    }

    private static string Code(string? value, string field)
    {
        var code = (value ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9_.-]{0,49}$"))
            throw ValidationException.For(field, "Mã chỉ gồm chữ, số, '_', '.', '-' (tối đa 50 ký tự).");
        return code;
    }

    private static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    internal sealed record PriceListRow(long Id, long LegalEntityId, long ProjectId, string PriceListCode, string PriceListName, long? SubdivisionId,
        string CurrencyCode, string Status, long? ActiveVersionId, int? ActiveVersionNo, int VersionCount, byte[] RowVersion)
    {
        public PriceListDto ToDto() => new(Id, LegalEntityId, ProjectId, PriceListCode, PriceListName, SubdivisionId, CurrencyCode, Status, ActiveVersionId,
            ActiveVersionNo, Convert.ToBase64String(RowVersion));
    }

    internal sealed record VersionRow(long Id, long LegalEntityId, long PriceListId, long ProjectId, int VersionNo, DateTime EffectiveFrom,
        DateTime? EffectiveTo, string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, DateTime? ActivatedAt,
        string? PricingNote, int LineCount, decimal TotalValueExVat, decimal TotalPrice, string? RuleVersionsJson, DateTime? CalculatedAt, long? CreatedBy,
        byte[] RowVersion);

    private sealed record LineSource(long PropertyId, decimal? UnitPriceExVat, decimal? PriceExVat, decimal LandValueDeductible, string? Note)
    {
        public PriceLineRequest ToRequest() => new(PropertyId, UnitPriceExVat, PriceExVat, LandValueDeductible, Note, null);
    }

    private sealed record PropRow(long Id, long ProjectId, long SubdivisionId, long PropertyTypeId, string PriceAreaBasis, decimal? NetAreaM2,
        decimal? GrossAreaM2, decimal? LandAreaM2, decimal? FloorAreaM2, string SalesStatus)
    {
        public PricedProperty ToPriced() => new(Id, PropertyTypeId, PriceAreaBasis, NetAreaM2, GrossAreaM2, LandAreaM2, FloorAreaM2);
    }
}

/// <summary>Resolves (and remembers) the approved pricing rules per property type for one version; no rule ⇒ RULE_NOT_CONFIGURED.</summary>
internal sealed class RulePricer(IBusinessRules rules, long legalEntityId, long projectId, DateOnly businessDate)
{
    public const string VatRuleCode = "TAX_VAT";
    public const string MaintenanceRuleCode = "MAINTENANCE_FUND";
    public const string RoundingRuleCode = "PRICE_ROUNDING";
    private readonly Dictionary<(string, long?), ResolvedRule> _resolved = [];

    public IEnumerable<ResolvedRule> Used => _resolved.Values.DistinctBy(r => r.VersionId);

    public string UsedJson() => JsonSerializer.Serialize(_resolved
        .OrderBy(kv => kv.Key.Item1, StringComparer.Ordinal).ThenBy(kv => kv.Key.Item2)
        .Select(kv => new { rule = kv.Key.Item1, propertyTypeId = kv.Key.Item2, versionId = kv.Value.VersionId, versionNo = kv.Value.VersionNo }));

    public async Task<PriceLine> PriceAsync(PriceLineInput input, PricedProperty property, CancellationToken ct)
    {
        var vat = PriceCalculator.ParseVat((await GetAsync(VatRuleCode, property.PropertyTypeId, ct)).ValueJson);
        var fund = PriceCalculator.ParseMaintenance((await GetAsync(MaintenanceRuleCode, property.PropertyTypeId, ct)).ValueJson);
        var rounding = PriceCalculator.ParseRounding((await GetAsync(RoundingRuleCode, null, ct)).ValueJson);
        return PriceCalculator.Calculate(input, property, vat, fund, rounding);
    }

    private async Task<ResolvedRule> GetAsync(string code, long? propertyTypeId, CancellationToken ct)
    {
        if (_resolved.TryGetValue((code, propertyTypeId), out var r)) return r;
        r = await rules.RequireAsync(code, new RuleScope(legalEntityId, propertyTypeId is null ? null : projectId, propertyTypeId), businessDate, ct);
        _resolved[(code, propertyTypeId)] = r;
        return r;
    }
}
