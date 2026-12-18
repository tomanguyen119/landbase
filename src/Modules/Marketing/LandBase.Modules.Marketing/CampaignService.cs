using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Marketing.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Marketing;

public sealed record CampaignRequest(long? LegalEntityId, long? ProjectId, string? CampaignCode, string? CampaignName, string? Channel, string? UtmCampaign,
    DateOnly? StartDate, DateOnly? EndDate, decimal? PlannedBudget, long? OwnerUserId, string? Note, string? RowVersion = null);
public sealed record CampaignActionRequest(string? RowVersion, string? Reason = null);
public sealed record CostRequest(DateOnly? CostDate, decimal? Amount, string? Description, string? VendorName, long? DocumentId);
public sealed record VoidCostRequest(string? Reason);

public sealed record CampaignCostDto(long Id, DateOnly CostDate, decimal Amount, string Description, string? VendorName, long? DocumentId, string Status,
    long? VoidedBy, DateTime? VoidedAt, string? VoidReason, long? CreatedBy, DateTime CreatedAt);
/// <summary>Figures of a campaign: recorded (not voided) cost and lead counts; per-lead ratios are null when there is nothing to divide by.</summary>
public sealed record CampaignStatsDto(decimal CostTotal, int Leads, int OpenLeads, int Converted, int ClosedLeads, decimal? CostPerLead,
    decimal? CostPerConversion, decimal? ConversionRatePct, decimal? BudgetUsedPct);
public sealed record CampaignDto(long Id, string CampaignCode, string CampaignName, long LegalEntityId, long? ProjectId, string Channel, string? UtmCampaign,
    DateOnly StartDate, DateOnly? EndDate, decimal? PlannedBudget, long OwnerUserId, string? Note, string Status, string? StatusReason, long? CreatedBy,
    DateTime CreatedAt, string RowVersion, CampaignStatsDto Stats, IReadOnlyList<CampaignCostDto> Costs);

/// <summary>
/// Marketing campaigns of M07 (ADR-026). A campaign belongs to a legal entity and optionally one project (then the caller's project scope applies);
/// leads are attributed to it by CRM when they are created. Costs are recorded from invoices / vendor confirmations as management figures: they are
/// voided, never edited, and nothing is posted to the ledger (BQ-130). Cost per lead / per conversion are computed from these records only.
/// </summary>
public sealed class CampaignService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IDocumentDirectory documents, ILeadStatistics leads, IAuditLog audit, IClock clock,
    ICatalogue catalogue) : RepositoryBase(db)
{
    public const string Entity = "mkt.Campaign";
    public static readonly string[] Statuses = ["DRAFT", "ACTIVE", "PAUSED", "ENDED", "CANCELLED"];
    public static readonly string[] Channels =
        ["WEBSITE", "FACEBOOK", "ZALO", "GOOGLE", "TIKTOK", "EVENT", "REFERRAL", "AGENCY", "WALK_IN", "HOTLINE", "IMPORT", "OTHER"];

    public async Task<CampaignDto> CreateAsync(CampaignRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(MarketingPermissions.CampaignManage);
        long le;
        if (r.ProjectId is { } projectId)
        {
            var project = await projects.GetProjectAsync(projectId, ct);
            if (project is null || !(await access.ForPermissionAsync(MarketingPermissions.CampaignManage, ct)).Allows(projectId))
                throw new NotFoundException("Dự án", projectId);
            le = project.LegalEntityId;
        }
        else if (r.LegalEntityId is { } requested)
            le = me.LegalEntityIds.Contains(requested) ? requested : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.");
        else le = me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn dự án hoặc pháp nhân.");
        var code = Input.Code(r.CampaignCode, "campaignCode");
        var v = Validate(r, null);
        await catalogue.RequireAsync(CrmCatalogues.LeadSource, v.Channel, "channel", ct: ct);   // ADR-082: shared with lead source
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO mkt.Campaign (TenantId, LegalEntityId, CampaignCode, CampaignName, ProjectId, Channel, UtmCampaign, StartDate, EndDate,
                        PlannedBudget, OwnerUserId, Note, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @le, @code, @Name, @ProjectId, @Channel, @Utm, @Start, @End, @Budget, @Owner, @Note, 'DRAFT', @UserId);
                    """, new { me.TenantId, le, code, v.Name, r.ProjectId, v.Channel, v.Utm, v.Start, v.End, v.Budget, v.Owner, v.Note, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Mã chiến dịch hoặc mã UTM đã tồn tại.", "MKT_CAMPAIGN_EXISTS");
            }
            catch (SqlException e) when (e.Number == 547)
            {
                throw ValidationException.For("ownerUserId", "Người phụ trách không tồn tại.");
            }
            await audit.WriteAsync("CREATE", Entity, newId, after: new { code, v.Name, r.ProjectId, v.Channel, v.Start, v.End, v.Budget }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Name, UTM code, end date, planned budget, owner and note change until the campaign is ENDED / CANCELLED; the channel and start date
    /// only while DRAFT.</summary>
    public async Task<CampaignDto> UpdateAsync(long id, CampaignRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(MarketingPermissions.CampaignManage);
        var rv = Input.RowVersion(r.RowVersion);
        var c = await LoadAsync(id, MarketingPermissions.CampaignManage, ct);
        if (c.Status is "ENDED" or "CANCELLED") throw new BusinessRuleException("MKT_CAMPAIGN_CLOSED", "Chiến dịch đã kết thúc hoặc đã hủy.");
        var v = Validate(r, c);
        if (v.Channel != c.Channel) await catalogue.RequireAsync(CrmCatalogues.LeadSource, v.Channel, "channel", ct: ct);
        if (c.Status != "DRAFT" && (v.Channel != c.Channel || v.Start != c.StartDate))
            throw new BusinessRuleException("MKT_CAMPAIGN_LOCKED", "Kênh và ngày bắt đầu chỉ sửa khi chiến dịch còn nháp.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE mkt.Campaign SET CampaignName = @Name, Channel = @Channel, UtmCampaign = @Utm, StartDate = @Start, EndDate = @End,
                            PlannedBudget = @Budget, OwnerUserId = @Owner, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND RowVersion = @rv;
                        """, new { v.Name, v.Channel, v.Utm, v.Start, v.End, v.Budget, v.Owner, v.Note, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Mã UTM đã thuộc chiến dịch khác.", "MKT_CAMPAIGN_EXISTS");
            }
            catch (SqlException e) when (e.Number == 547)
            {
                throw ValidationException.For("ownerUserId", "Người phụ trách không tồn tại.");
            }
            await audit.WriteAsync("UPDATE", Entity, id, before: new { c.CampaignName, c.EndDate, c.PlannedBudget, c.OwnerUserId },
                after: new { v.Name, v.End, v.Budget, v.Owner }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → ACTIVE: the campaign must not have ended already.</summary>
    public Task<CampaignDto> ActivateAsync(long id, CampaignActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["DRAFT"], "ACTIVE", "ACTIVATE", false, ct);
    public Task<CampaignDto> PauseAsync(long id, CampaignActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["ACTIVE"], "PAUSED", "PAUSE", true, ct);
    public Task<CampaignDto> ResumeAsync(long id, CampaignActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["PAUSED"], "ACTIVE", "RESUME", false, ct);
    /// <summary>ACTIVE / PAUSED → ENDED (final; leads may still be attributed to it, costs may still be recorded).</summary>
    public Task<CampaignDto> EndAsync(long id, CampaignActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["ACTIVE", "PAUSED"], "ENDED", "END", false, ct);
    /// <summary>DRAFT → CANCELLED (never run: no lead or cost can refer to it).</summary>
    public Task<CampaignDto> CancelAsync(long id, CampaignActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["DRAFT"], "CANCELLED", "CANCEL", true, ct);

    private async Task<CampaignDto> StepAsync(long id, CampaignActionRequest r, string[] from, string to, string action, bool reasonRequired, CancellationToken ct)
    {
        permissions.Ensure(MarketingPermissions.CampaignManage);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = reasonRequired ? Input.Reason(r.Reason) : Input.Optional(r.Reason, "reason", 1000);
        var c = await LoadAsync(id, MarketingPermissions.CampaignManage, ct);
        if (!from.Contains(c.Status)) throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển chiến dịch từ {c.Status} sang {to}.");
        if (to == "ACTIVE" && c.EndDate < clock.BusinessToday)
            throw new BusinessRuleException("MKT_CAMPAIGN_PAST", "Ngày kết thúc đã qua – sửa ngày kết thúc hoặc kết thúc chiến dịch.");
        var endDate = to == "ENDED" && (c.EndDate is null || c.EndDate > clock.BusinessToday) ? clock.BusinessToday : c.EndDate;
        if (endDate < c.StartDate) endDate = c.StartDate;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE mkt.Campaign SET Status = @to, StatusReason = COALESCE(@reason, StatusReason), EndDate = @endDate,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND RowVersion = @rv;
                    """, new { to, reason, endDate, me.UserId, id, c.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(action, Entity, id, before: new { c.Status }, after: new { Status = to, reason }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ costs

    public async Task<CampaignDto> AddCostAsync(long id, CostRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(MarketingPermissions.CostManage);
        var c = await LoadAsync(id, MarketingPermissions.CostManage, ct);
        if (c.Status is "DRAFT" or "CANCELLED")
            throw new BusinessRuleException("MKT_CAMPAIGN_NOT_RUN", "Chỉ ghi chi phí cho chiến dịch đang chạy, tạm dừng hoặc đã kết thúc.");
        var date = Input.Required(r.CostDate, "costDate");
        if (date > clock.BusinessToday) throw ValidationException.For("costDate", "Không ghi chi phí cho ngày tương lai.");
        if (date < c.StartDate.AddDays(-90)) throw ValidationException.For("costDate", "Ngày chi phí quá xa trước ngày bắt đầu chiến dịch.");
        var amount = Input.Required(r.Amount, "amount");
        if (amount <= 0 || decimal.Round(amount, 0) != amount) throw ValidationException.For("amount", "Số tiền VND dương, không lẻ.");
        var description = Input.Text(r.Description, "description", 500);
        var vendor = Input.Optional(r.VendorName, "vendorName", 255);
        if (r.DocumentId is { } docId)
        {
            var doc = await documents.GetAsync(docId, ct);
            if (doc is null || doc.LegalEntityId != c.LegalEntityId) throw ValidationException.For("documentId", "Tài liệu không tồn tại hoặc không thuộc pháp nhân.");
        }
        await Db.InTransactionAsync(async () =>
        {
            long costId;
            try
            {
                costId = await ScalarAsync<long>("""
                    INSERT INTO mkt.CampaignCost (TenantId, CampaignId, CostDate, Amount, Description, VendorName, DocumentId, Status, CreatedBy)
                    VALUES (@TenantId, @id, @date, @amount, @description, @vendor, @DocumentId, 'RECORDED', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, id, date, amount, description, vendor, r.DocumentId, me.UserId });
            }
            catch (SqlException e) when (e.Number == 51131)
            {
                throw new BusinessRuleException("MKT_CAMPAIGN_NOT_RUN", "Chỉ ghi chi phí cho chiến dịch đang chạy, tạm dừng hoặc đã kết thúc.");
            }
            await audit.WriteAsync("RECORD_COST", Entity, id, after: new { costId, date, amount, description, vendor, r.DocumentId },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A wrong entry is voided with a reason (and re-entered); the record stays.</summary>
    public async Task<CampaignDto> VoidCostAsync(long costId, VoidCostRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(MarketingPermissions.CostManage);
        var reason = Input.Reason(r.Reason);
        var cost = await FirstAsync<(long Id, long CampaignId, string Status, decimal Amount)>(
            "SELECT Id, CampaignId, Status, Amount FROM mkt.CampaignCost WHERE Id = @costId;", new { costId });
        if (cost == default) throw new NotFoundException("Chi phí chiến dịch", costId);
        var c = await LoadAsync(cost.CampaignId, MarketingPermissions.CostManage, ct);
        if (cost.Status != "RECORDED") throw new BusinessRuleException("MKT_COST_VOIDED", "Chi phí đã hủy.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE mkt.CampaignCost SET Status = 'VOIDED', VoidedBy = @UserId, VoidedAt = SYSUTCDATETIME(), VoidReason = @reason,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @costId AND Status = 'RECORDED';
                    """, new { me.UserId, reason, costId }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("VOID_COST", Entity, c.Id, before: new { costId, cost.Amount }, after: new { Status = "VOIDED", reason },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(c.Id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ queries

    public async Task<CampaignDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(MarketingPermissions.CampaignView);
        var c = await LoadAsync(id, MarketingPermissions.CampaignView, ct);
        var costs = (await QueryAsync<CampaignCostDto>("""
            SELECT Id, CostDate, Amount, Description, VendorName, DocumentId, Status, VoidedBy, VoidedAt, VoidReason, CreatedBy, CreatedAt
            FROM mkt.CampaignCost WHERE CampaignId = @id ORDER BY CostDate DESC, Id DESC;
            """, new { id })).ToList();
        var stats = await leads.ByCampaignAsync([id], ct);
        return Map(c, stats.GetValueOrDefault(id), costs);
    }

    public async Task<PagedResult<CampaignDto>> ListAsync(long? projectId, string? status, string? channel, string? q, int page = 1, int pageSize = 50,
        CancellationToken ct = default)
    {
        permissions.Ensure(MarketingPermissions.CampaignView);
        var scope = await access.ForPermissionAsync(MarketingPermissions.CampaignView, ct);
        page = Math.Max(1, page);
        var size = Math.Clamp(pageSize, 1, 200);
        var prm = new
        {
            projectId, status = Input.OptionalOneOf(status, "status", Statuses), channel = string.IsNullOrWhiteSpace(channel) ? null : Input.Code(channel, "channel"),
            q = string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim()}%", all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(),
            skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE c.IsDeleted = 0 AND (c.ProjectId IS NULL OR @all = 1 OR c.ProjectId IN @projectIds)
              AND (@projectId IS NULL OR c.ProjectId = @projectId) AND (@status IS NULL OR c.Status = @status) AND (@channel IS NULL OR c.Channel = @channel)
              AND (@q IS NULL OR c.CampaignCode LIKE @q OR c.CampaignName LIKE @q OR c.UtmCampaign LIKE @q)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM mkt.Campaign c {where};", prm);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY c.StartDate DESC, c.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", prm)).ToList();
        var stats = await leads.ByCampaignAsync(rows.Select(x => x.Id).ToList(), ct);
        return new PagedResult<CampaignDto>(rows.Select(x => Map(x, stats.GetValueOrDefault(x.Id), [])).ToList(), page, size, total);
    }

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var c = await FirstAsync<Row>($"{Select} WHERE c.Id = @id AND c.IsDeleted = 0;", new { id });
        if (c is null || c.ProjectId is { } pid && !(await access.ForPermissionAsync(permission, ct)).Allows(pid)) throw new NotFoundException("Chiến dịch", id);
        return c;
    }

    private (string Name, string Channel, string? Utm, DateOnly Start, DateOnly? End, decimal? Budget, long Owner, string? Note) Validate(CampaignRequest r, Row? current)
    {
        var name = Input.Text(r.CampaignName, "campaignName", 255);
        var channel = Input.Code(r.Channel, "channel");
        var utm = string.IsNullOrWhiteSpace(r.UtmCampaign) ? null : Input.Code(r.UtmCampaign, "utmCampaign");
        var start = Input.Required(r.StartDate, "startDate");
        if (r.EndDate is { } end && end < start) throw ValidationException.For("endDate", "Ngày kết thúc không được trước ngày bắt đầu.");
        if (r.PlannedBudget is < 0) throw ValidationException.For("plannedBudget", "Không âm.");
        return (name, channel, utm, start, r.EndDate, r.PlannedBudget, r.OwnerUserId ?? current?.OwnerUserId ?? me.UserId, Input.Optional(r.Note, "note", 2000));
    }

    internal static CampaignStatsDto Stats(decimal cost, CampaignLeadStats? s, decimal? budget)
    {
        var leadCount = s?.Leads ?? 0;
        var converted = s?.Converted ?? 0;
        return new CampaignStatsDto(cost, leadCount, s?.Open ?? 0, converted, s?.Closed ?? 0,
            leadCount == 0 ? null : decimal.Round(cost / leadCount, 0),
            converted == 0 ? null : decimal.Round(cost / converted, 0),
            leadCount == 0 ? null : decimal.Round(100m * converted / leadCount, 2),
            budget is null or 0 ? null : decimal.Round(100m * cost / budget.Value, 2));
    }

    private static CampaignDto Map(Row c, CampaignLeadStats? s, IReadOnlyList<CampaignCostDto> costs) => new(c.Id, c.CampaignCode, c.CampaignName,
        c.LegalEntityId, c.ProjectId, c.Channel, c.UtmCampaign, c.StartDate, c.EndDate, c.PlannedBudget, c.OwnerUserId, c.Note, c.Status, c.StatusReason,
        c.CreatedBy, c.CreatedAt, Convert.ToBase64String(c.RowVersion), Stats(c.CostTotal, s, c.PlannedBudget), costs);

    private const string Select = """
        SELECT c.Id, c.CampaignCode, c.CampaignName, c.LegalEntityId, c.ProjectId, c.Channel, c.UtmCampaign, c.StartDate, c.EndDate, c.PlannedBudget,
               c.OwnerUserId, c.Note, c.Status, c.StatusReason, c.CreatedBy, c.CreatedAt, c.RowVersion,
               ISNULL((SELECT SUM(x.Amount) FROM mkt.CampaignCost x WHERE x.CampaignId = c.Id AND x.Status = 'RECORDED'), 0) AS CostTotal
        FROM mkt.Campaign c
        """;

    internal sealed record Row(long Id, string CampaignCode, string CampaignName, long LegalEntityId, long? ProjectId, string Channel, string? UtmCampaign,
        DateOnly StartDate, DateOnly? EndDate, decimal? PlannedBudget, long OwnerUserId, string? Note, string Status, string? StatusReason, long? CreatedBy,
        DateTime CreatedAt, byte[] RowVersion, decimal CostTotal);
}

/// <summary><see cref="IMarketingDirectory"/> for CRM: a lead is attributed only to a campaign that has run, of its legal entity and project.</summary>
internal sealed class MarketingDirectory(IDbSession db) : RepositoryBase(db), IMarketingDirectory
{
    public async Task<CampaignLeadCheck> CheckLeadCampaignAsync(long campaignId, long legalEntityId, long? projectId, CancellationToken ct = default)
    {
        var c = await FirstAsync<(long Id, long LegalEntityId, long? ProjectId, string Status)>(
            "SELECT Id, LegalEntityId, ProjectId, Status FROM mkt.Campaign WHERE Id = @campaignId AND IsDeleted = 0;", new { campaignId });
        if (c == default || c.LegalEntityId != legalEntityId) return new(false, "MKT_CAMPAIGN_NOT_FOUND", "Chiến dịch không tồn tại trong pháp nhân này.");
        if (c.Status is "DRAFT" or "CANCELLED") return new(false, "MKT_CAMPAIGN_NOT_RUN", "Chiến dịch chưa chạy hoặc đã hủy.");
        if (c.ProjectId is { } p && projectId is { } lp && p != lp) return new(false, "MKT_CAMPAIGN_PROJECT", "Chiến dịch thuộc dự án khác.");
        return new(true, null, null);
    }

    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> campaignIds, CancellationToken ct = default)
    {
        if (campaignIds.Count == 0) return new Dictionary<long, string>();
        var rows = await QueryAsync<(long Id, string Name)>(
            "SELECT Id, CampaignCode + N' · ' + CampaignName FROM mkt.Campaign WHERE Id IN @ids;", new { ids = campaignIds.ToArray() });
        return rows.ToDictionary(x => x.Id, x => x.Name);
    }
}
