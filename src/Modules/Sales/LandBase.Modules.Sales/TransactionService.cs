using System.Text.Json;
using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Sales;

public sealed record HoldRequest(long? PropertyId, long? CustomerId, long? OpportunityId, string? SalesChannel, long? AgencyPartnerId, decimal? HoldAmount,
    string? Note);
public sealed record HoldActionRequest(string? RowVersion, string? Reason);
public sealed record PartyInput(long? CustomerId, string? PartyRole, decimal? OwnershipPct);
public sealed record PartiesRequest(string? RowVersion, IReadOnlyList<PartyInput>? Parties);

public sealed record HoldListQuery(string? Status, bool Mine, long? ProjectId, int Page = 1, int PageSize = 20);
public sealed record TransactionListQuery(long? ProjectId, long? PropertyId, long? CustomerId, string? Status, long? SalesUserId, bool? IsActive,
    bool Mine, string? Search, int Page = 1, int PageSize = 20);

public sealed record HoldDto(long Id, string HoldNo, long TransactionId, string TransactionNo, long ProjectId, long PropertyId, string? PropertyCode,
    long CustomerId, string? CustomerName, long SalesUserId, DateTime HeldAt, DateTime ExpiresAt, long RemainingSeconds, string Status, short ExtendedCount,
    DateTime? ClosedAt, string? ReleaseReason, string RowVersion, string ApprovalStatus = HoldApproval.NotRequired);

/// <summary>sal.Hold.ApprovalStatus (LD-001): NOT_REQUIRED unless SAL_HOLD_POLICY.requireApproval was on when the hold was placed.</summary>
public static class HoldApproval
{
    public const string NotRequired = "NOT_REQUIRED";
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Withdrawn = "WITHDRAWN";
}

public sealed record TransactionListItem(long Id, string TransactionNo, long ProjectId, long PropertyId, string? PropertyCode, long PrimaryCustomerId,
    string? CustomerName, string SalesChannel, long SalesUserId, string Status, bool IsActive, DateTime StatusChangedAt, long? AcceptedQuotationId,
    DateTime CreatedAt);

public sealed record PartyDto(long Id, long CustomerId, string? CustomerName, string PartyRole, decimal? OwnershipPct, DateTime ValidFrom, DateTime? ValidTo);
public sealed record DocRef(long Id, string No, string Status, decimal? Amount, DateTime? At);
public sealed record TransactionDto(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyId,
    string? PropertyCode, long PrimaryCustomerId, string? CustomerName, string SalesChannel, long? AgencyPartnerId, long SalesUserId, long? OpportunityId,
    string Status, bool IsActive, DateTime StatusChangedAt, long? PriceListLineId, long? AcceptedQuotationId, string? CloseReason, DateTime CreatedAt,
    IReadOnlyList<PartyDto> Parties, IReadOnlyList<DocRef> Holds, IReadOnlyList<DocRef> Quotations, IReadOnlyList<DocRef> Deposits, string RowVersion);
public sealed record TimelineItem(long Id, string? FromStatus, string ToStatus, string? Reason, long? ChangedBy, string? SourceType, long? SourceId,
    DateTime CreatedAt);

/// <summary>
/// M09 transactions and holds (03 §2.3, 06 §3.10). Placing a hold runs in one database transaction: the transaction row is inserted first, so
/// the filtered unique index U(PropertyId) WHERE IsActive = 1 serialises competing holds on one property (the loser waits, then gets 2601 →
/// SAL_PROPERTY_NOT_AVAILABLE), then M06's status service locks the property (UPDLOCK), checks AVAILABLE and the sales gate (≥ HOLD) and sets
/// SALES = HOLD with ActiveTransactionId – the status changes if and only if the hold exists (ADR-004). Nothing is ever deleted.
/// </summary>
public sealed class TransactionService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IPropertySalesDirectory properties,
    IQuotationPricing pricing, IPropertyStatusService statuses, ICustomerDirectory customers, IBusinessRules rules, IOutbox outbox, IAuditLog audit,
    IPaymentSchedules schedules, IAgencyDirectory agencies, IClock clock, IServiceProvider services, PromotionLedger promotions,
    IOpportunityDeals? opportunities = null)
    : RepositoryBase(db)
{
    public const string Entity = "sal.Transaction";
    public const string HoldEntity = "sal.Hold";

    // ------------------------------------------------------------------------------------------------------------------ holds

    public async Task<HoldDto> PlaceHoldAsync(HoldRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.Hold);
        var propertyId = r.PropertyId ?? throw ValidationException.For("propertyId", "Bắt buộc.");
        var customerId = r.CustomerId ?? throw ValidationException.For("customerId", "Bắt buộc.");
        var channel = Input.OneOf(r.SalesChannel ?? "DIRECT", "salesChannel", SalesStatus.Channels);
        if (channel == "DIRECT" && r.AgencyPartnerId is not null)
            throw ValidationException.For("agencyPartnerId", "Kênh trực tiếp không có đại lý.");
        if (channel == "AGENCY" && r.AgencyPartnerId is null) throw ValidationException.For("agencyPartnerId", "Kênh đại lý: chọn đối tác đại lý.");
        if (r.HoldAmount is > 0)
            throw ValidationException.For("holdAmount", "Lát này không thu tiền giữ chỗ (BQ-12): tiền chỉ đi qua thu tiền M12.");
        var note = Input.Optional(r.Note, "note", 1000);
        if (r.OpportunityId is < 1) throw ValidationException.For("opportunityId", "Không hợp lệ.");
        var plan = await PrepareHoldAsync(propertyId, customerId, SalesPermissions.Hold, ct);
        await customers.EnsureCanTransactAsync(customerId, me.UserId, r.AgencyPartnerId, ct);   // LD-006: CUSTOMER_PROTECTED (CRM owns the rule)
        if (r.OpportunityId is { } oppId) await CheckOpportunityAsync(oppId, customerId, plan.Property.ProjectId, ct);
        var agency = await AgencyAsync(r.AgencyPartnerId, propertyId, ct);
        // LD-060 (ADR-124): after the core checks, the tenant's rule set of SAL.HOLD.CREATE. BLOCK refuses here; REQUIRE_APPROVAL (configured or
        // fail-closed) is the existing hold approval (A2), exactly as SAL_HOLD_POLICY.requireApproval; WARN is written on the hold's audit log.
        var gate = services.GetRequiredService<SalesRuleGate>();
        var unit = await gate.UnitAsync(plan.Property.LegalEntityId, plan.Property.ProjectId, propertyId, ct);
        var activeOfSeller = await ScalarAsync<int>("""
            SELECT COUNT(*) FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId
            WHERE h.Status = 'ACTIVE' AND h.IsDeleted = 0 AND t.SalesUserId = @UserId;
            """, new { me.UserId });
        var decision = await gate.EvaluateAsync(SalesRuleGate.HoldCreate, unit,
            new() { ["ACTIVE_HOLDS_OF_SELLER"] = activeOfSeller, ["CHANNEL"] = channel }, null, null, ct);
        var byPolicy = plan.Policy?.RequireApproval == true;
        var byRules = SalesRuleGate.RequiresApproval(decision);
        // LD-001: with SAL_HOLD_POLICY.requireApproval the unit is locked at once all the same; the hold waits for workflow SAL_HOLD.
        var holdId = await MapHoldConflicts(() => Db.InTransactionAsync(async () =>
        {
            var placed = await PlaceHoldInTransactionAsync(plan, r.OpportunityId, note, null, null, ct, agency: agency,
                requireApproval: byPolicy || byRules, approvalAmount: unit.ListPriceExVat);
            await gate.RecordAsync(decision, HoldEntity, placed.HoldId, plan.Property.LegalEntityId, ct, byRules ? HoldWorkflowHandler.Type : null);
            return placed.HoldId;
        }, ct: ct));
        return await GetHoldAsync(holdId, ct);
    }

    /// <summary>
    /// ADR-116 (A05 audit): the opportunity named on a hold must exist, be open and belong to the same customer and project – otherwise a deal could be
    /// attributed to another customer's (or another project's) opportunity and corrupt the funnel and the "won only with a deposit" rule (ADR-096).
    /// </summary>
    internal async Task CheckOpportunityAsync(long opportunityId, long customerId, long projectId, CancellationToken ct)
    {
        var o = opportunities is null ? null : await opportunities.GetAsync(opportunityId, ct);
        if (o is null) throw ValidationException.For("opportunityId", "Không tìm thấy cơ hội.");
        if (o.CustomerId != customerId || o.ProjectId != projectId)
            throw new BusinessRuleException("SAL_OPPORTUNITY_MISMATCH", "Cơ hội không thuộc khách hàng / dự án của giao dịch.");
        if (o.Stage is "WON" or "LOST")
            throw new BusinessRuleException("SAL_OPPORTUNITY_CLOSED", "Cơ hội đã đóng – mở lại cơ hội hoặc giữ chỗ không gắn cơ hội.");
    }

    /// <summary>ADR-116: the deal's opportunity follows the deal forward (HOLD, DEPOSIT) in the caller's database transaction.</summary>
    internal async Task AdvanceOpportunityAsync(long? opportunityId, long txId, string stage, CancellationToken ct)
    {
        if (opportunityId is { } id && opportunities is not null) await opportunities.AdvanceForDealAsync(id, txId, stage, ct);
    }

    /// <summary>An AGENCY hold needs the partner's active distribution contract and the unit allocated to it (M10, ADR-024).</summary>
    internal async Task<AgencyHold?> AgencyAsync(long? partnerId, long propertyId, CancellationToken ct)
    {
        if (partnerId is not { } id) return null;
        var check = await agencies.CheckSaleAsync(id, propertyId, clock.BusinessToday, ct);
        if (!check.Allowed) throw new BusinessRuleException(check.Code ?? "AGY_NOT_ALLOWED", check.Message ?? "Đại lý không được bán căn này.");
        return new AgencyHold(id, check.ContractId!.Value, check.MaxActiveHolds);
    }

    internal sealed record AgencyHold(long PartnerId, long ContractId, int? MaxActiveHolds);

    /// <summary>
    /// Checks done before a hold (property available, customer, price, rule) – also used for the target of a unit swap.
    /// <paramref name="direct"/> (LD-060 gap G-C): the hold is the zero-duration hold of a direct deposit offer – allowed only when the approved
    /// SAL_SALES_FLOW says skipHold (else SAL_HOLD_REQUIRED); SAL_HOLD_POLICY is not needed then (the plan carries the sales-flow rule, no policy).
    /// </summary>
    internal async Task<HoldPlan> PrepareHoldAsync(long propertyId, long customerId, string permission, CancellationToken ct, bool direct = false)
    {
        var p = await properties.GetAsync(propertyId, ct);
        if (p is null || !(await access.ForPermissionAsync(permission, ct)).Allows(p.ProjectId)) throw new NotFoundException("Sản phẩm", propertyId);
        if (!me.LegalEntityIds.Contains(p.LegalEntityId))
            throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân của dự án không thuộc ngữ cảnh làm việc.");
        if (p.SalesStatus != "AVAILABLE")
            throw new SalesConflictException("SAL_PROPERTY_NOT_AVAILABLE", "Sản phẩm không ở trạng thái đang mở bán.");
        var c = await CustomerAsync(customerId, p.LegalEntityId, ct);
        var today = clock.BusinessToday;
        CheckProtection(c, clock.UtcNow);
        CheckForeigner(c, p, today);
        var priceLineId = await pricing.ActivePriceLineIdAsync(p.Id, ct)
                          ?? throw new BusinessRuleException("PROP_PRICE_NOT_ACTIVE", "Căn chưa có giá trong bảng giá đang hiệu lực.");
        if (direct)
        {
            var flow = await rules.ResolveAsync(SalesRules.SalesFlow, new RuleScope(p.LegalEntityId, p.ProjectId), today, ct);
            if (flow is null || !SalesPolicies.ParseSkipHold(flow.ValueJson))
                throw new BusinessRuleException("SAL_HOLD_REQUIRED", "Doanh nghiệp dùng giữ chỗ (SAL_SALES_FLOW.skipHold chưa bật): giữ chỗ trước rồi đặt cọc.");
            return new HoldPlan(p, customerId, priceLineId, flow, null);
        }
        var holdRule = await rules.RequireAsync(SalesRules.HoldPolicy, new RuleScope(p.LegalEntityId, p.ProjectId), today, ct);
        return new HoldPlan(p, customerId, priceLineId, holdRule, SalesPolicies.ParseHold(holdRule.ValueJson));
    }

    /// <summary>Maps the database's serialisation of competing holds to 409 SAL_PROPERTY_NOT_AVAILABLE (ADR-004).</summary>
    internal static async Task<T> MapHoldConflicts<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new SalesConflictException("SAL_PROPERTY_NOT_AVAILABLE", "Sản phẩm vừa được giữ chỗ bởi giao dịch khác.");
        }
        catch (BusinessRuleException e) when (e.Code is "PROP_STATUS_TRANSITION_NOT_ALLOWED")
        {
            throw new SalesConflictException("SAL_PROPERTY_NOT_AVAILABLE", "Sản phẩm không còn ở trạng thái đang mở bán.");
        }
    }

    /// <summary>
    /// Inserts the transaction first (the filtered unique index serialises competing holds), the parties (the buyer, or a copy of the parties of
    /// the swapped-from transaction), the hold and the property status – inside the caller's database transaction.
    /// <paramref name="requireApproval"/> (LD-001): the hold is placed and the unit locked exactly the same, with ApprovalStatus PENDING, and
    /// workflow SAL_HOLD is submitted in the same database transaction (no definition configured = WF_NOT_CONFIGURED, nothing is held).
    /// <paramref name="approvalAmount"/> (LD-060): the unit's list price ex VAT as the workflow instance amount, so SAL_HOLD definitions can be
    /// chosen by amount (MinAmount / MaxAmount – e.g. a VIP hold above 10 tỷ to the sales-floor director, company B).
    /// A plan without a hold policy (direct deposit offer, LD-060 G-C) writes a zero-duration hold already CONVERTED (HeldAt = ExpiresAt = ClosedAt)
    /// and counts against no hold quota: the deposit that follows in the same database transaction books the deal (HOLD → BOOKED).
    /// </summary>
    internal async Task<(long TransactionId, long HoldId, string TransactionNo)> PlaceHoldInTransactionAsync(HoldPlan plan, long? opportunityId, string? note,
        long? swappedFromTransactionId, IReadOnlyList<PartyDto>? parties, CancellationToken ct, long? salesUserId = null, AgencyHold? agency = null,
        bool requireApproval = false, decimal? approvalAmount = null)
    {
        var p = plan.Property;
        var seller = salesUserId ?? me.UserId;
        var customerId = plan.CustomerId;
        var policy = plan.Policy;
        var now = clock.UtcNow;
        var today = clock.BusinessToday;
        var active = 0;
        if (policy is not null)
        {
            // Quota per sales person (03 §2.3 step 3): serialised by an application lock, counted on active holds.
            await ExecAsync("EXEC sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
                new { res = $"sal.hold-quota.{me.TenantId}.{seller}" });
            active = await ScalarAsync<int>("""
                SELECT COUNT(*) FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId
                WHERE h.Status = 'ACTIVE' AND h.IsDeleted = 0 AND t.SalesUserId = @seller;
                """, new { seller });
            if (active >= policy.MaxActivePerSale)
                throw new BusinessRuleException("SAL_HOLD_LIMIT_EXCEEDED", $"Đã đạt số giữ chỗ tối đa ({policy.MaxActivePerSale}) đang hiệu lực của bạn.");

            // Quota per agency: the contract's limit, else SAL_HOLD_POLICY.maxActivePerAgency (none of them = no agency limit).
            var agencyLimit = agency is null ? null : new[] { agency.MaxActiveHolds, policy.MaxActivePerAgency }.Where(x => x is not null).Min();
            if (agency is not null && agencyLimit is { } limit)
            {
                await ExecAsync("EXEC sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
                    new { res = $"sal.hold-quota-agy.{me.TenantId}.{agency.PartnerId}" });
                var agencyActive = await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId
                    WHERE h.Status = 'ACTIVE' AND h.IsDeleted = 0 AND t.AgencyPartnerId = @PartnerId;
                    """, new { agency.PartnerId });
                if (agencyActive >= limit)
                    throw new BusinessRuleException("SAL_AGENCY_HOLD_LIMIT_EXCEEDED", $"Đại lý đã đạt số giữ chỗ tối đa ({limit}) đang hiệu lực.");
            }
        }
        var channel = agency is null ? "DIRECT" : "AGENCY";
        var txNo = $"GD{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.TransactionNo;"):00000000}";
        var txId = await ScalarAsync<long>("""
            INSERT INTO sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                AgencyPartnerId, SalesUserId, OpportunityId, Status, IsActive, StatusChangedAt, PriceListLineId, SwappedFromTransactionId, CurrencyCode, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @txNo, @ProjectId, @SubdivisionId, @PropertyId, @customerId, @channel, @agencyPartnerId, @seller, @opportunityId, 'HOLD', 1,
                @now, @PriceLineId, @swappedFromTransactionId, 'VND', @UserId);
            """, new { me.TenantId, p.LegalEntityId, txNo, p.ProjectId, p.SubdivisionId, PropertyId = p.Id, customerId, seller, me.UserId, opportunityId, now,
            plan.PriceLineId, swappedFromTransactionId, channel, agencyPartnerId = agency?.PartnerId });
        var partyRows = parties is { Count: > 0 }
            ? parties.Select(x => (x.CustomerId, x.PartyRole, x.OwnershipPct)).ToList()
            : [(customerId, "BUYER", (decimal?)100m)];
        foreach (var x in partyRows)
        {
            await ExecAsync("""
                INSERT INTO sal.TransactionParty (TenantId, TransactionId, CustomerId, PartyRole, OwnershipPct, ValidFrom, CreatedBy)
                VALUES (@TenantId, @txId, @CustomerId, @PartyRole, @OwnershipPct, @now, @UserId);
                """, new { me.TenantId, txId, x.CustomerId, x.PartyRole, x.OwnershipPct, now, me.UserId });
            if (x.PartyRole is "BUYER" or "CO_BUYER")
                await customers.RequireConsentAsync(x.CustomerId, p.LegalEntityId, ConsentActions.TransactionCreate, today, Entity, txId, ct);
            await customers.LinkProjectAsync(x.CustomerId, p.ProjectId, p.LegalEntityId, "TRANSACTION", ct);
        }
        var holdNo = $"GC{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.HoldNo;"):00000000}";
        var expires = policy is null ? now : now.AddHours(policy.DurationHours);   // LD-001: from creation, approval or not
        var approval = requireApproval ? HoldApproval.Pending : HoldApproval.NotRequired;
        var id = await ScalarAsync<long>("""
            INSERT INTO sal.Hold (TenantId, LegalEntityId, TransactionId, HoldNo, HeldAt, ExpiresAt, QueuePosition, HoldAmount, Status, ClosedAt, RuleVersionId,
                ApprovalStatus, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @txId, @holdNo, @now, @expires, 1, 0, @status, @closedAt, @VersionId, @approval, @UserId);
            """, new { me.TenantId, p.LegalEntityId, txId, holdNo, now, expires, status = policy is null ? "CONVERTED" : "ACTIVE",
            closedAt = policy is null ? now : (DateTime?)null, plan.Rule.VersionId, approval, me.UserId });
        await HistoryAsync(txId, null, "HOLD", note, HoldEntity, id);
        await ChangePropertyAsync(p.Id, "HOLD", txId, "Hold", id, note, ct);
        if (swappedFromTransactionId is null) await AdvanceOpportunityAsync(opportunityId, txId, "HOLD", ct);   // ADR-116 (a swap target: on approval)
        await rules.RecordEvaluationAsync(plan.Rule, HoldEntity, id, JsonSerializer.Serialize(new { propertyId = p.Id, salesUserId = seller, active }),
            policy is null ? JsonSerializer.Serialize(new { skipHold = true, durationHours = 0 })
                : JsonSerializer.Serialize(new { durationHours = policy.DurationHours, maxActivePerSale = policy.MaxActivePerSale, requireApproval }), ct);
        if (requireApproval)
            await services.GetRequiredService<IWorkflowEngine>().SubmitAsync(new WorkflowSubmission(HoldWorkflowHandler.Type, id,
                $"Giữ chỗ {holdNo} – giao dịch {txNo}", holdNo, approvalAmount, p.LegalEntityId, null, new[] { me.UserId, seller }.Distinct().ToList()), ct);
        await audit.WriteAsync("HOLD", Entity, txId, after: new { txNo, holdNo, propertyId = p.Id, customerId, channel, agencyPartnerId = agency?.PartnerId, agencyContractId = agency?.ContractId, expiresAt = expires,
            swappedFromTransactionId, approvalStatus = approval }, legalEntityId: p.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, p.LegalEntityId, txId, txNo, p.ProjectId, p.Id, null, "HOLD", "Hold", id, now), ct);
        return (txId, id, txNo);
    }

    public async Task<HoldDto> GetHoldAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var h = await HoldRowAsync(id, SalesPermissions.TransactionView, ct);
        return (await DecorateAsync([h], ct))[0];
    }

    public async Task<PagedResult<HoldDto>> ListHoldsAsync(HoldListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var scope = await access.ForPermissionAsync(SalesPermissions.TransactionView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            status = Input.OptionalOneOf(q.Status, "status", ["ACTIVE", "CONVERTED", "EXPIRED", "RELEASED"]), mine = q.Mine ? me.UserId : (long?)null,
            projectId = q.ProjectId, all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId
            WHERE h.IsDeleted = 0 AND (@all = 1 OR t.ProjectId IN @projectIds) AND (@status IS NULL OR h.Status = @status)
              AND (@mine IS NULL OR t.SalesUserId = @mine) AND (@projectId IS NULL OR t.ProjectId = @projectId)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {where};", p);
        var rows = (await QueryAsync<HoldRow>($"{HoldSelect} {where} ORDER BY h.ExpiresAt, h.Id OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        return new PagedResult<HoldDto>(await DecorateAsync(rows, ct), page, size, total);
    }

    public async Task<HoldDto> ReleaseHoldAsync(long id, HoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.Hold);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var h = await HoldRowAsync(id, SalesPermissions.Hold, ct);
        if (h.SalesUserId != me.UserId) permissions.Ensure(SalesPermissions.HoldRelease);
        if (h.Status != "ACTIVE") throw new BusinessRuleException("SAL_HOLD_NOT_ACTIVE", "Giữ chỗ không còn hiệu lực.");
        await EnsureNoOpenRequestAsync(h.TransactionId);
        var now = clock.UtcNow;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.Hold SET Status = 'RELEASED', ClosedAt = @now, ReleasedBy = @UserId, ReleaseReason = @reason, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId, ApprovalStatus = CASE WHEN ApprovalStatus = 'PENDING' THEN 'WITHDRAWN' ELSE ApprovalStatus END
                    WHERE Id = @id AND Status = 'ACTIVE' AND RowVersion = @rv;
                    """, new { id, now, me.UserId, reason = reason.Length > 500 ? reason[..500] : reason, rv }) == 0)
                throw new ConcurrencyConflictException();
            // LD-001: a hold released while its approval is pending takes the approval request out of the approvers' inbox.
            if (h.ApprovalStatus == HoldApproval.Pending)
                await services.GetRequiredService<IWorkflowEngine>().WithdrawAsync(HoldWorkflowHandler.Type, id, reason, ct);
            await CloseTransactionAsync(h.TransactionId, "HOLD", "RELEASED", reason, HoldEntity, id, now);
            await ChangePropertyAsync(h.PropertyId, "AVAILABLE", h.TransactionId, "Hold", id, reason, ct);
            await audit.WriteAsync("RELEASE", HoldEntity, id, before: new { h.Status }, after: new { Status = "RELEASED", reason }, legalEntityId: h.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, h.LegalEntityId, h.TransactionId, h.TransactionNo, h.ProjectId, h.PropertyId,
                "HOLD", "RELEASED", "Hold", id, now), ct);
        }, ct: ct);
        return await GetHoldAsync(id, ct);
    }

    public async Task<HoldDto> ExtendHoldAsync(long id, HoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.HoldExtend);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var h = await HoldRowAsync(id, SalesPermissions.HoldExtend, ct);
        var now = clock.UtcNow;
        if (h.Status != "ACTIVE") throw new BusinessRuleException("SAL_HOLD_NOT_ACTIVE", "Giữ chỗ không còn hiệu lực.");
        if (h.ExpiresAt <= now) throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ đã hết hạn.");
        var rule = await rules.RequireAsync(SalesRules.HoldPolicy, new RuleScope(h.LegalEntityId, h.ProjectId), clock.BusinessToday, ct);
        var policy = SalesPolicies.ParseHold(rule.ValueJson);
        if (!policy.CanExtend(h.ExtendedCount))
            throw new BusinessRuleException("SAL_HOLD_EXTENSION_NOT_ALLOWED", "Quy tắc giữ chỗ không cho gia hạn thêm.");
        var newExpiry = h.ExpiresAt.AddHours(policy.ExtensionHours!.Value);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.Hold SET ExpiresAt = @newExpiry, ExtendedCount = ExtendedCount + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND RowVersion = @rv;
                    """, new { id, newExpiry, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await rules.RecordEvaluationAsync(rule, HoldEntity, id, JsonSerializer.Serialize(new { h.ExtendedCount, h.ExpiresAt }),
                JsonSerializer.Serialize(new { result = "EXTENDED", newExpiry }), ct);
            await audit.WriteAsync("EXTEND", HoldEntity, id, before: new { h.ExpiresAt, h.ExtendedCount },
                after: new { ExpiresAt = newExpiry, ExtendedCount = h.ExtendedCount + 1, reason }, legalEntityId: h.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetHoldAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ transactions

    public async Task<PagedResult<TransactionListItem>> ListAsync(TransactionListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var scope = await access.ForPermissionAsync(SalesPermissions.TransactionView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            projectId = q.ProjectId, propertyId = q.PropertyId, customerId = q.CustomerId, status = q.Status?.Trim().ToUpperInvariant() is { Length: > 0 } s ? s : null,
            salesUserId = q.Mine ? me.UserId : q.SalesUserId, isActive = q.IsActive, search = Like(q.Search), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            FROM sal.[Transaction] t
            WHERE t.IsDeleted = 0 AND (@all = 1 OR t.ProjectId IN @projectIds)
              AND (@projectId IS NULL OR t.ProjectId = @projectId) AND (@propertyId IS NULL OR t.PropertyId = @propertyId)
              AND (@customerId IS NULL OR EXISTS (SELECT 1 FROM sal.TransactionParty x WHERE x.TransactionId = t.Id AND x.CustomerId = @customerId))
              AND (@status IS NULL OR t.Status = @status) AND (@salesUserId IS NULL OR t.SalesUserId = @salesUserId)
              AND (@isActive IS NULL OR t.IsActive = @isActive) AND (@search IS NULL OR t.TransactionNo LIKE @search)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {where};", p);
        var rows = (await QueryAsync<TransactionListItem>($"""
            SELECT t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, CAST(NULL AS nvarchar(50)) AS PropertyCode, t.PrimaryCustomerId,
                   CAST(NULL AS nvarchar(255)) AS CustomerName, t.SalesChannel, t.SalesUserId, t.Status, t.IsActive, t.StatusChangedAt, t.AcceptedQuotationId, t.CreatedAt
            {where}
            ORDER BY t.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, p)).ToList();
        var codes = await properties.CodesAsync(rows.Select(x => x.PropertyId).ToList(), ct);
        var names = await customers.NamesAsync(rows.Select(x => x.PrimaryCustomerId).ToList(), ct);
        return new PagedResult<TransactionListItem>(rows.Select(x => x with
        {
            PropertyCode = codes.GetValueOrDefault(x.PropertyId), CustomerName = names.GetValueOrDefault(x.PrimaryCustomerId),
        }).ToList(), page, size, total);
    }

    public async Task<TransactionDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var t = await LoadAsync(id, SalesPermissions.TransactionView, ct);
        var parties = (await QueryAsync<PartyDto>("""
            SELECT Id, CustomerId, CAST(NULL AS nvarchar(255)) AS CustomerName, PartyRole, OwnershipPct, ValidFrom, ValidTo
            FROM sal.TransactionParty WHERE TransactionId = @id ORDER BY CASE WHEN ValidTo IS NULL THEN 0 ELSE 1 END, Id;
            """, new { id })).ToList();
        var names = await customers.NamesAsync(parties.Select(x => x.CustomerId).Append(t.PrimaryCustomerId).ToList(), ct);
        var holds = (await QueryAsync<DocRef>("""
            SELECT Id, HoldNo AS No, Status, CAST(NULL AS decimal(19,4)) AS Amount, ExpiresAt AS At FROM sal.Hold WHERE TransactionId = @id ORDER BY Id;
            """, new { id })).ToList();
        var quotations = permissions.Has(SalesPermissions.QuotationView)
            ? (await QueryAsync<DocRef>("""
                SELECT Id, QuotationNo AS No, Status, TotalPrice AS Amount, ValidUntil AS At FROM sal.Quotation WHERE TransactionId = @id AND IsDeleted = 0 ORDER BY Id;
                """, new { id })).ToList()
            : [];
        var deposits = permissions.Has(SalesPermissions.DepositView)
            ? (await QueryAsync<DocRef>("""
                SELECT Id, DepositNo AS No, Status, Amount, CAST(DueDate AS datetime2(3)) AS At FROM sal.Deposit WHERE TransactionId = @id AND IsDeleted = 0 ORDER BY Id;
                """, new { id })).ToList()
            : [];
        var code = (await properties.CodesAsync([t.PropertyId], ct)).GetValueOrDefault(t.PropertyId);
        return new TransactionDto(t.Id, t.TransactionNo, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.PropertyId, code, t.PrimaryCustomerId,
            names.GetValueOrDefault(t.PrimaryCustomerId), t.SalesChannel, t.AgencyPartnerId, t.SalesUserId, t.OpportunityId, t.Status, t.IsActive,
            t.StatusChangedAt, t.PriceListLineId, t.AcceptedQuotationId, t.CloseReason, t.CreatedAt,
            parties.Select(x => x with { CustomerName = names.GetValueOrDefault(x.CustomerId) }).ToList(), holds, quotations, deposits,
            Convert.ToBase64String(t.RowVersion));
    }

    public async Task<IReadOnlyList<TimelineItem>> TimelineAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        await LoadAsync(id, SalesPermissions.TransactionView, ct);
        return (await QueryAsync<TimelineItem>("""
            SELECT Id, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId, CreatedAt FROM sal.TransactionStatusHistory
            WHERE TransactionId = @id ORDER BY Id;
            """, new { id })).ToList();
    }

    /// <summary>
    /// Replaces the current parties (before the sale contract): exactly one BUYER – the primary customer – and BUYER + CO_BUYER shares adding up
    /// to 100 %. Each buying party must be a customer of the legal entity with the consents required for TRANSACTION_CREATE. Old parties are
    /// closed (ValidTo), never deleted.
    /// </summary>
    public async Task<TransactionDto> SetPartiesAsync(long id, PartiesRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.PartyManage);
        var rv = Input.RowVersion(r.RowVersion);
        var t = await LoadAsync(id, SalesPermissions.PartyManage, ct);
        if (!SalesStatus.PreContract.Contains(t.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ đổi bên mua khi giao dịch đang giữ chỗ / đặt cọc (trước hợp đồng).");
        var input = r.Parties ?? throw ValidationException.For("parties", "Bắt buộc.");
        if (input.Count is 0 or > 10) throw ValidationException.For("parties", "Từ 1 đến 10 bên.");
        var parties = input.Select((x, i) => (CustomerId: x.CustomerId ?? throw ValidationException.For($"parties[{i}].customerId", "Bắt buộc."),
            Role: Input.OneOf(x.PartyRole, $"parties[{i}].partyRole", SalesStatus.PartyRoles), Pct: x.OwnershipPct)).ToList();
        if (parties.Count(x => x.Role == "BUYER") != 1 || parties.Single(x => x.Role == "BUYER").CustomerId != t.PrimaryCustomerId)
            throw new BusinessRuleException("SAL_PARTY_SHARE_INVALID", "Phải có đúng một bên mua chính (BUYER) là khách hàng của giao dịch.");
        if (parties.GroupBy(x => (x.CustomerId, x.Role)).Any(g => g.Count() > 1))
            throw ValidationException.For("parties", "Một khách hàng không lặp lại cùng vai trò.");
        foreach (var x in parties)
        {
            var owning = x.Role is "BUYER" or "CO_BUYER";
            if (owning != (x.Pct is not null) || x.Pct is <= 0 or > 100)
                throw new BusinessRuleException("SAL_PARTY_SHARE_INVALID", "Tỷ lệ sở hữu chỉ cho bên mua/đồng sở hữu, từ trên 0 đến 100.");
        }
        if (parties.Where(x => x.Pct is not null).Sum(x => x.Pct!.Value) != 100m)
            throw new BusinessRuleException("SAL_PARTY_SHARE_INVALID", "Tổng tỷ lệ sở hữu của bên mua và đồng sở hữu phải bằng 100%.");
        var today = clock.BusinessToday;
        var now = clock.UtcNow;
        foreach (var x in parties.Select(x => x.CustomerId).Distinct()) await CustomerAsync(x, t.LegalEntityId, ct);
        var before = (await GetAsync(id, ct)).Parties.Where(x => x.ValidTo is null).ToList();
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE sal.[Transaction] SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND RowVersion = @rv;",
                    new { id, rv, me.UserId }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("UPDATE sal.TransactionParty SET ValidTo = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE TransactionId = @id AND ValidTo IS NULL;",
                new { id, now, me.UserId });
            foreach (var x in parties)
            {
                if (x.Role is "BUYER" or "CO_BUYER")
                    await customers.RequireConsentAsync(x.CustomerId, t.LegalEntityId, ConsentActions.TransactionCreate, today, Entity, id, ct);
                await ExecAsync("""
                    INSERT INTO sal.TransactionParty (TenantId, TransactionId, CustomerId, PartyRole, OwnershipPct, ValidFrom, CreatedBy)
                    VALUES (@TenantId, @id, @CustomerId, @Role, @Pct, @now, @UserId);
                    """, new { me.TenantId, id, x.CustomerId, x.Role, x.Pct, now, me.UserId });
                await customers.LinkProjectAsync(x.CustomerId, t.ProjectId, t.LegalEntityId, "TRANSACTION", ct);
            }
            await audit.WriteAsync("SET_PARTIES", Entity, id, before: before.Select(x => new { x.CustomerId, x.PartyRole, x.OwnershipPct }),
                after: parties.Select(x => new { x.CustomerId, PartyRole = x.Role, OwnershipPct = x.Pct }), legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ shared with M09 services

    internal async Task<CustomerSaleInfo> CustomerAsync(long customerId, long legalEntityId, CancellationToken ct)
    {
        var c = await customers.GetAsync(customerId, legalEntityId, ct) ?? throw new NotFoundException("Khách hàng", customerId);
        if (c.Status != "ACTIVE") throw new BusinessRuleException("CRM_CUSTOMER_INACTIVE", "Khách hàng không ở trạng thái hoạt động.");
        return c;
    }

    /// <summary>A customer protected for another owner cannot be taken by someone else (⚠BQ-30; the protection period is set by CRM).</summary>
    internal void CheckProtection(CustomerSaleInfo c, DateTime now)
    {
        if (c.ProtectedUntil is { } until && until > now && c.OwnerUserId is { } owner && owner != me.UserId)
            throw new BusinessRuleException("CRM_CUSTOMER_PROTECTED", "Khách hàng đang được bảo vệ cho người phụ trách khác.");
    }

    /// <summary>
    /// Foreign buyers (⚠BQ-35): a property not open to foreigners refuses; for an eligible one the foreign-ownership quota rule
    /// (SAL_FOREIGN_OWNERSHIP) is not part of this slice, so the sale is refused as not configured rather than assumed allowed.
    /// </summary>
    internal static void CheckForeigner(CustomerSaleInfo c, PropertySaleInfo p, DateOnly today)
    {
        if (!c.IsForeigner) return;
        if (!p.ForeignBuyerEligible)
            throw new BusinessRuleException("SAL_FOREIGN_NOT_ELIGIBLE", "Sản phẩm không thuộc diện người nước ngoài được sở hữu.");
        throw new RuleNotConfiguredException("SAL_FOREIGN_OWNERSHIP", today);
    }

    /// <param name="permission">The permission whose project scope must allow the deal; null = no scope check (the calling module checked its own).</param>
    internal async Task<TxRow> LoadAsync(long id, string? permission, CancellationToken ct, bool forUpdate = false)
    {
        var t = await FirstAsync<TxRow>($"""
            SELECT Id, TransactionNo, LegalEntityId, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel, AgencyPartnerId, SalesUserId,
                   OpportunityId, Status, IsActive, StatusChangedAt, PriceListLineId, AcceptedQuotationId, CloseReason, CreatedAt, RowVersion
            FROM sal.[Transaction] {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        if (t is null || (permission is not null && !(await access.ForPermissionAsync(permission, ct)).Allows(t.ProjectId)))
            throw new NotFoundException("Giao dịch", id);
        return t;
    }

    internal Task HistoryAsync(long txId, string? from, string to, string? reason, string? sourceType, long? sourceId) =>
        ExecAsync("""
            INSERT INTO sal.TransactionStatusHistory (TenantId, TransactionId, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId)
            VALUES (@TenantId, @txId, @from, @to, @reason, @ChangedBy, @sourceType, @sourceId);
            """, new { TenantId = me.IsAuthenticated ? me.TenantId : 0, txId, from, to, reason, ChangedBy = me.IsAuthenticated ? me.UserId : (long?)null,
            sourceType, sourceId });

    internal async Task MoveTransactionAsync(long txId, string from, string to, string? reason, string sourceType, long sourceId, DateTime now)
    {
        if (await ExecAsync("""
                UPDATE sal.[Transaction] SET Status = @to, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @txId AND Status = @from;
                """, new { txId, from, to, now, me.UserId }) == 0)
            throw new ConflictException("Giao dịch đã thay đổi trạng thái. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        await HistoryAsync(txId, from, to, reason, sourceType, sourceId);
    }

    internal async Task CloseTransactionAsync(long txId, string from, string to, string reason, string sourceType, long sourceId, DateTime now)
    {
        if (await ExecAsync("""
                UPDATE sal.[Transaction] SET Status = @to, IsActive = 0, CloseReason = @reason, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @txId AND Status = @from;
                """, new { txId, from, to, reason, now, me.UserId }) == 0)
            throw new ConflictException("Giao dịch đã thay đổi trạng thái. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        await HistoryAsync(txId, from, to, reason, sourceType, sourceId);
        // Promotions (ADR-083): a closed deal gives back its quota / budget, confirmed or not.
        await promotions.ReleaseTransactionAsync(txId, $"Giao dịch {to}: {reason}", me.IsAuthenticated ? me.UserId : null);
    }

    internal Task ChangePropertyAsync(long propertyId, string to, long txId, string sourceType, long sourceId, string? reason, CancellationToken ct) =>
        statuses.ChangeAsync(new StatusChangeCommand(propertyId, StatusDimensions.Sales, to, "sal", TriggerKinds.Command, SourceType: sourceType,
            SourceId: sourceId, Reason: reason, TransactionId: txId), ct);

    /// <summary>Money received on the transaction, as recorded by collections (only deposits carry it in this slice; M12 fills PaidAmount).</summary>
    internal Task<decimal> CollectedAsync(long txId) =>
        ScalarAsync<decimal>("SELECT ISNULL(SUM(PaidAmount), 0) FROM sal.Deposit WHERE TransactionId = @txId AND IsDeleted = 0;", new { txId });

    /// <summary>A transaction under an open cancellation or unit swap (draft or pending approval) does not change by other paths meanwhile.</summary>
    internal async Task EnsureNoOpenRequestAsync(long txId)
    {
        if (await ScalarAsync<int>("""
                SELECT CASE WHEN EXISTS (SELECT 1 FROM sal.Cancellation WHERE TransactionId = @txId AND Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0)
                              OR EXISTS (SELECT 1 FROM sal.UnitSwap WHERE (FromTransactionId = @txId OR ToTransactionId = @txId)
                                         AND Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0)
                            THEN 1 ELSE 0 END;
                """, new { txId }) == 1)
            throw new BusinessRuleException("SAL_OPEN_CHANGE_REQUEST",
                "Giao dịch đang có đề nghị hủy / đổi căn chưa xử lý xong – hoàn tất hoặc hủy đề nghị đó trước.");
    }

    /// <summary>
    /// Closes the open documents of a transaction that is being cancelled or swapped out, in the caller's database transaction: unpaid deposits →
    /// CANCELLED (and its schedule in M12 CLOSED), draft / pending / issued quotations → CANCELLED (a pending discount approval is withdrawn), an active hold → RELEASED.
    /// Accepted quotations stay as the record of the agreed price.
    /// </summary>
    internal async Task CloseOpenDocumentsAsync(long txId, string reason, IWorkflowEngine workflow, DateTime now, CancellationToken ct)
    {
        var shortReason = reason.Length > 500 ? reason[..500] : reason;
        await ExecAsync("""
            UPDATE sal.Deposit SET Status = 'CANCELLED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE TransactionId = @txId AND Status = 'PENDING_PAYMENT' AND PaidAmount = 0 AND IsDeleted = 0;
            """, new { txId, me.UserId });
        var pending = await QueryAsync<long>("SELECT Id FROM sal.Quotation WHERE TransactionId = @txId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;",
            new { txId });
        await schedules.CloseForTransactionAsync(txId, shortReason, ct);
        foreach (var q in pending) await workflow.WithdrawAsync(QuotationWorkflowHandler.Type, q, reason, ct);
        await ExecAsync("""
            UPDATE sal.Quotation SET Status = 'CANCELLED', CancelReason = @shortReason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE TransactionId = @txId AND Status IN ('DRAFT','PENDING_APPROVAL','ISSUED') AND IsDeleted = 0;
            """, new { txId, shortReason, me.UserId });
        var pendingHolds = await QueryAsync<long>("""
            SELECT Id FROM sal.Hold WHERE TransactionId = @txId AND Status = 'ACTIVE' AND ApprovalStatus = 'PENDING' AND IsDeleted = 0;
            """, new { txId });
        foreach (var h in pendingHolds) await workflow.WithdrawAsync(HoldWorkflowHandler.Type, h, reason, ct);   // LD-001
        await ExecAsync("""
            UPDATE sal.Hold SET Status = 'RELEASED', ClosedAt = @now, ReleasedBy = @UserId, ReleaseReason = @shortReason, UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @UserId, ApprovalStatus = CASE WHEN ApprovalStatus = 'PENDING' THEN 'WITHDRAWN' ELSE ApprovalStatus END
            WHERE TransactionId = @txId AND Status = 'ACTIVE' AND IsDeleted = 0;
            """, new { txId, now, shortReason, me.UserId });
    }

    /// <summary>LD-001: a hold whose approval (workflow SAL_HOLD) is still pending cannot become a deposit (the database refuses it too, CK_sal_Hold_7).</summary>
    /// <summary>LD-006 for paths that write a hold without PlaceHoldAsync (direct deposit, LD-060 G-C): CUSTOMER_PROTECTED, CRM owns the rule.</summary>
    internal Task EnsureCustomerCanTransactAsync(long customerId, long? agencyPartnerId, CancellationToken ct) =>
        customers.EnsureCanTransactAsync(customerId, me.UserId, agencyPartnerId, ct);

    internal async Task EnsureHoldApprovedAsync(long holdId)
    {
        if (await ScalarAsync<string?>("SELECT ApprovalStatus FROM sal.Hold WHERE Id = @holdId;", new { holdId }) == HoldApproval.Pending)
            throw new BusinessRuleException("SAL_HOLD_APPROVAL_PENDING", "Giữ chỗ đang chờ duyệt – chưa được đặt cọc.");
    }

    /// <summary>Releases a held transaction (hold, transaction and property) – the target of a rejected or discarded unit swap.</summary>
    internal async Task ReleaseHeldTransactionAsync(long txId, string reason, string sourceType, long sourceId, DateTime now, CancellationToken ct)
    {
        var t = await FirstAsync<(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long PropertyId, string Status)>("""
            SELECT Id, TransactionNo, LegalEntityId, ProjectId, PropertyId, Status FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @txId;
            """, new { txId });
        if (t.Status != "HOLD") return; // already expired / released: nothing is held any more
        var shortReason = reason.Length > 500 ? reason[..500] : reason;
        await ExecAsync("""
            UPDATE sal.Hold SET Status = 'RELEASED', ClosedAt = @now, ReleasedBy = @UserId, ReleaseReason = @shortReason, UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @UserId
            WHERE TransactionId = @txId AND Status = 'ACTIVE' AND IsDeleted = 0;
            """, new { txId, now, shortReason, me.UserId });
        await CloseTransactionAsync(txId, "HOLD", "RELEASED", shortReason, sourceType, sourceId, now);
        await ChangePropertyAsync(t.PropertyId, "AVAILABLE", txId, sourceType, sourceId, shortReason, ct);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, t.LegalEntityId, txId, t.TransactionNo, t.ProjectId, t.PropertyId, "HOLD",
            "RELEASED", sourceType, sourceId, now), ct);
    }

    internal async Task<IReadOnlyList<PartyDto>> CurrentPartiesAsync(long txId) =>
        (await QueryAsync<PartyDto>("""
            SELECT Id, CustomerId, CAST(NULL AS nvarchar(255)) AS CustomerName, PartyRole, OwnershipPct, ValidFrom, ValidTo
            FROM sal.TransactionParty WHERE TransactionId = @txId AND ValidTo IS NULL ORDER BY Id;
            """, new { txId })).ToList();

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private const string HoldSelect = """
        SELECT h.Id, h.HoldNo, h.TransactionId, t.TransactionNo, h.LegalEntityId, t.ProjectId, t.PropertyId, t.PrimaryCustomerId, t.SalesUserId, h.HeldAt,
               h.ExpiresAt, h.Status, h.ExtendedCount, h.ClosedAt, h.ReleaseReason, h.RowVersion, h.ApprovalStatus
        """;

    private async Task<HoldRow> HoldRowAsync(long id, string permission, CancellationToken ct)
    {
        var h = await FirstAsync<HoldRow>($"{HoldSelect} FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId WHERE h.Id = @id AND h.IsDeleted = 0;",
            new { id });
        if (h is null || !(await access.ForPermissionAsync(permission, ct)).Allows(h.ProjectId)) throw new NotFoundException("Giữ chỗ", id);
        return h;
    }

    private async Task<IReadOnlyList<HoldDto>> DecorateAsync(IReadOnlyList<HoldRow> rows, CancellationToken ct)
    {
        var codes = await properties.CodesAsync(rows.Select(x => x.PropertyId).ToList(), ct);
        var names = await customers.NamesAsync(rows.Select(x => x.PrimaryCustomerId).ToList(), ct);
        var now = clock.UtcNow;
        return rows.Select(h => new HoldDto(h.Id, h.HoldNo, h.TransactionId, h.TransactionNo, h.ProjectId, h.PropertyId, codes.GetValueOrDefault(h.PropertyId),
            h.PrimaryCustomerId, names.GetValueOrDefault(h.PrimaryCustomerId), h.SalesUserId, h.HeldAt, h.ExpiresAt,
            h.Status == "ACTIVE" ? Math.Max(0, (long)(h.ExpiresAt - now).TotalSeconds) : 0, h.Status, h.ExtendedCount, h.ClosedAt, h.ReleaseReason,
            Convert.ToBase64String(h.RowVersion), h.ApprovalStatus)).ToList();
    }

    /// <param name="Policy">Null = zero-duration hold of a direct deposit offer (<see cref="Rule"/> is then SAL_SALES_FLOW).</param>
    internal sealed record HoldPlan(PropertySaleInfo Property, long CustomerId, long PriceLineId, ResolvedRule Rule, HoldPolicy? Policy);

    internal sealed record HoldRow(long Id, string HoldNo, long TransactionId, string TransactionNo, long LegalEntityId, long ProjectId, long PropertyId,
        long PrimaryCustomerId, long SalesUserId, DateTime HeldAt, DateTime ExpiresAt, string Status, short ExtendedCount, DateTime? ClosedAt,
        string? ReleaseReason, byte[] RowVersion, string ApprovalStatus);

    internal sealed record TxRow(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyId, long PrimaryCustomerId,
        string SalesChannel, long? AgencyPartnerId, long SalesUserId, long? OpportunityId, string Status, bool IsActive, DateTime StatusChangedAt,
        long? PriceListLineId, long? AcceptedQuotationId, string? CloseReason, DateTime CreatedAt, byte[] RowVersion);
}
