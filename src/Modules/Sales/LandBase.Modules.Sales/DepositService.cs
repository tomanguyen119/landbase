using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Sales;

public sealed record DepositRequest(long? TransactionId, decimal? Amount, DateOnly? DueDate, DateOnly? SignContractBy, string? Note);
public sealed record DepositListQuery(long? TransactionId, string? Status, int Page = 1, int PageSize = 20);

public sealed record DepositDto(long Id, string DepositNo, long LegalEntityId, long TransactionId, string TransactionNo, long QuotationId, long ProjectId,
    long PropertyId, decimal Amount, DateOnly DueDate, DateOnly SignContractBy, decimal PaidAmount, string Status, bool IsOverdue, long? CreatedBy,
    DateTime CreatedAt, bool IsSignOverdue = false);

/// <summary>
/// M09 deposits (03 §2.3 step 8): from an ACTIVE hold of a transaction with an ACCEPTED quotation, within SAL_DEPOSIT_POLICY (cap on the approved
/// basis, payment and signing deadlines, identity on file), the sales gate at DEPOSIT (checked by M06's status service): Deposit
/// PENDING_PAYMENT, Hold CONVERTED, Transaction and property HOLD → BOOKED – one database transaction. Money is never entered here:
/// PaidAmount / PAID come only from collections: M12 gets the deposit schedule here and sal.usp_SyncDepositPaid writes the amount (ADR-019).
/// </summary>
public sealed partial class DepositService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, TransactionService transactions,
    IPaymentSchedules schedules, IBusinessRules rules, IOutbox outbox, IAuditLog audit, IClock clock, PromotionLedger promotions, QuotationService quotations,
    SalesRuleGate ruleGate)
    : RepositoryBase(db)
{
    public const string Entity = "sal.Deposit";

    public async Task<DepositDto> CreateAsync(DepositRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.DepositCreate);
        var txId = r.TransactionId ?? throw ValidationException.For("transactionId", "Bắt buộc.");
        var amount = r.Amount ?? throw ValidationException.For("amount", "Bắt buộc.");
        var due = r.DueDate ?? throw ValidationException.For("dueDate", "Bắt buộc.");
        var signBy = r.SignContractBy ?? throw ValidationException.For("signContractBy", "Bắt buộc.");
        var note = Input.Optional(r.Note, "note", 1000);
        var t = await transactions.LoadAsync(txId, SalesPermissions.DepositCreate, ct);
        if (t.Status != "HOLD") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ đặt cọc cho giao dịch đang giữ chỗ.");
        await transactions.EnsureNoOpenRequestAsync(txId);
        var now = clock.UtcNow;
        var hold = await FirstAsync<(long Id, DateTime ExpiresAt, string Status)>(
            "SELECT Id, ExpiresAt, Status FROM sal.Hold WHERE TransactionId = @txId AND Status = 'ACTIVE' AND IsDeleted = 0;", new { txId });
        if (hold == default || hold.ExpiresAt <= now) throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ đã hết hạn.");
        await transactions.EnsureHoldApprovedAsync(hold.Id);   // LD-001: SAL_HOLD_APPROVAL_PENDING
        var quotationId = t.AcceptedQuotationId
                          ?? throw new BusinessRuleException("SAL_NO_ACCEPTED_QUOTATION", "Giao dịch chưa có báo giá được khách chấp nhận.");
        var q = await FirstAsync<(decimal NetPriceExVat, decimal VatAmount, decimal TotalPrice, string Status)>(
            "SELECT NetPriceExVat, VatAmount, TotalPrice, Status FROM sal.Quotation WHERE Id = @quotationId;", new { quotationId });
        if (q.Status != "ACCEPTED") throw new BusinessRuleException("SAL_NO_ACCEPTED_QUOTATION", "Báo giá của giao dịch không còn ở trạng thái đã chấp nhận.");
        var price = new QuotedPrice(q.NetPriceExVat, q.VatAmount, q.TotalPrice);
        var (rule, policy) = await CheckPolicyAsync(t.LegalEntityId, t.ProjectId, t.PrimaryCustomerId, amount, due, signBy, price, ct);
        var decision = await EvaluateRulesAsync(t.LegalEntityId, t.ProjectId, t.PropertyId, amount, quotationId, TransactionService.Entity, txId, ct);

        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                if (await ExecAsync("""
                        UPDATE sal.Hold SET Status = 'CONVERTED', ClosedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @Id AND Status = 'ACTIVE' AND ExpiresAt > @now;
                        """, new { hold.Id, now, me.UserId }) == 0)
                    throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ đã hết hạn.");
                var newId = await BookAsync(t, quotationId, amount, due, signBy, note, rule, policy, price, now, ct);
                await ruleGate.RecordAsync(decision, Entity, newId, t.LegalEntityId, ct);
                return newId;
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Giao dịch đã có phiếu đặt cọc đang hiệu lực.", "SAL_DEPOSIT_EXISTS");
        }
    }

    private sealed record QuotedPrice(decimal NetPriceExVat, decimal VatAmount, decimal TotalPrice);

    /// <summary>
    /// LD-060 (ADR-124) SAL.DEPOSIT.CREATE, after SAL_DEPOSIT_POLICY and the legal cap (core first – a rule set never relaxes them). BLOCK is
    /// refused with the rule's code; REQUIRE_APPROVAL (configured or fail-closed) is refused with SAL_DEPOSIT_APPROVAL_REQUIRED because deposits
    /// have no approval workflow (OI-24); WARN proceeds and is written on the deposit's audit log. PRICE is the list price ex VAT of the quotation.
    /// </summary>
    private async Task<RuleDecision> EvaluateRulesAsync(long legalEntityId, long projectId, long propertyId, decimal amount, long quotationId,
        string entityType, long entityId, CancellationToken ct)
    {
        var listPrice = await ScalarAsync<decimal>("SELECT PriceExVat FROM sal.Quotation WHERE Id = @quotationId;", new { quotationId });
        var unit = await ruleGate.UnitAsync(legalEntityId, projectId, propertyId, ct);
        var decision = await ruleGate.EvaluateAsync(SalesRuleGate.DepositCreate, unit, new()
        {
            ["AMOUNT"] = amount, ["PRICE"] = listPrice, ["AMOUNT_PCT_OF_PRICE"] = SalesRuleGate.PctOf(amount, listPrice),
            ["PAYMENT_METHOD"] = null,   // how the deposit is paid is known only when money arrives (M12) – never at creation
        }, entityType, entityId, ct);
        SalesRuleGate.EnsureNoDepositApproval(decision);
        return decision;
    }

    /// <summary>SAL_DEPOSIT_POLICY (cap on the approved basis, minimum, deadlines) and the customer's identity on file – before any write.</summary>
    private async Task<(ResolvedRule Rule, DepositPolicy Policy)> CheckPolicyAsync(long legalEntityId, long projectId, long customerId, decimal amount,
        DateOnly due, DateOnly signBy, QuotedPrice q, CancellationToken ct)
    {
        var today = clock.BusinessToday;
        var rule = await rules.RequireAsync(SalesRules.DepositPolicy, new RuleScope(legalEntityId, projectId), today, ct);
        var policy = SalesPolicies.ParseDeposit(rule.ValueJson);
        policy.Check(amount, due, signBy, today, q.NetPriceExVat, q.VatAmount, q.TotalPrice);
        var c = await transactions.CustomerAsync(customerId, legalEntityId, ct);
        if (!c.HasIdentity || (policy.RequireVerifiedIdentity && !c.HasVerifiedIdentity))
            throw new BusinessRuleException("SAL_CUSTOMER_PROFILE_INCOMPLETE", policy.RequireVerifiedIdentity
                ? "Khách hàng chưa có giấy tờ định danh đã xác minh."
                : "Khách hàng chưa có giấy tờ định danh.");
        return (rule, policy);
    }

    /// <summary>
    /// In the caller's database transaction, the hold already converted: Deposit PENDING_PAYMENT, Transaction and property HOLD → BOOKED (M06 checks
    /// the sales gate ≥ DEPOSIT), the deposit schedule in M12, promotions confirmed, evidence, audit and events. Returns the deposit id.
    /// </summary>
    private async Task<long> BookAsync(TransactionService.TxRow t, long quotationId, decimal amount, DateOnly due, DateOnly signBy, string? note,
        ResolvedRule rule, DepositPolicy policy, QuotedPrice q, DateTime now, CancellationToken ct)
    {
        var txId = t.Id;
        var no = $"DC{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.DepositNo;"):00000000}";
        var newId = await ScalarAsync<long>("""
            INSERT INTO sal.Deposit (TenantId, LegalEntityId, TransactionId, DepositNo, QuotationId, Amount, DueDate, SignContractBy, PaidAmount, Status,
                RuleVersionId, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @txId, @no, @quotationId, @amount, @due, @signBy, 0, 'PENDING_PAYMENT', @VersionId, @UserId);
            """, new { me.TenantId, t.LegalEntityId, txId, no, quotationId, amount, due, signBy, rule.VersionId, me.UserId });
        await transactions.MoveTransactionAsync(txId, "HOLD", "BOOKED", note, "Deposit", newId, now);
        await transactions.AdvanceOpportunityAsync(t.OpportunityId, txId, "DEPOSIT", ct);   // ADR-116
        await promotions.ConfirmTransactionAsync(txId, me.UserId);
        await schedules.CreateDepositScheduleAsync(new DepositScheduleRequest(txId, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.SalesUserId, newId,
            no, amount, due), ct);
        await transactions.ChangePropertyAsync(t.PropertyId, "BOOKED", txId, "Deposit", newId, note, ct);
        await rules.RecordEvaluationAsync(rule, Entity, newId, JsonSerializer.Serialize(new { quotationId, amount, due, signBy }),
            JsonSerializer.Serialize(new { policy.Basis, policy.MaxPctOfPrice, policy.MinAmount,
                maxAmount = policy.MaxAmount(q.NetPriceExVat, q.VatAmount, q.TotalPrice) }), ct);
        await audit.WriteAsync("CREATE", Entity, newId, after: new { no, txId, quotationId, amount, due, signBy }, legalEntityId: t.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new DepositCreated(me.TenantId, t.LegalEntityId, newId, no, txId, amount, due, signBy), ct);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, t.LegalEntityId, txId, t.TransactionNo, t.ProjectId, t.PropertyId, "HOLD", "BOOKED",
            "Deposit", newId, now), ct);
        return newId;
    }

    public async Task<DepositDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.DepositView);
        var d = await FirstAsync<DepositDto>($"{Select} WHERE d.Id = @id AND d.IsDeleted = 0;", new { id, today = clock.BusinessToday });
        if (d is null || !(await access.ForPermissionAsync(SalesPermissions.DepositView, ct)).Allows(d.ProjectId)) throw new NotFoundException("Đặt cọc", id);
        return d;
    }

    public async Task<PagedResult<DepositDto>> ListAsync(DepositListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.DepositView);
        var scope = await access.ForPermissionAsync(SalesPermissions.DepositView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.TransactionId, status = Input.OptionalOneOf(q.Status, "status", ["PENDING_PAYMENT", "PAID", "APPLIED", "REFUND_PENDING", "REFUNDED", "FORFEITED", "CANCELLED"]),
            today = clock.BusinessToday, all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE d.IsDeleted = 0 AND (@all = 1 OR t.ProjectId IN @projectIds) AND (@TransactionId IS NULL OR d.TransactionId = @TransactionId)
              AND (@status IS NULL OR d.Status = @status)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM sal.Deposit d JOIN sal.[Transaction] t ON t.Id = d.TransactionId {where};", p);
        var items = (await QueryAsync<DepositDto>($"{Select} {where} ORDER BY d.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        return new PagedResult<DepositDto>(items, page, size, total);
    }

    private const string Select = """
        SELECT d.Id, d.DepositNo, d.LegalEntityId, d.TransactionId, t.TransactionNo, d.QuotationId, t.ProjectId, t.PropertyId, d.Amount, d.DueDate,
               d.SignContractBy, d.PaidAmount, d.Status,
               CAST(CASE WHEN d.Status = 'PENDING_PAYMENT' AND d.DueDate < @today THEN 1 ELSE 0 END AS bit) AS IsOverdue, d.CreatedBy, d.CreatedAt,
               -- ADR-116: paid deposit, no contract draft yet, signing deadline passed – a flag for follow-up only (what happens then is BQ-96)
               CAST(CASE WHEN d.Status = 'PAID' AND t.Status = 'DEPOSITED' AND d.SignContractBy < @today THEN 1 ELSE 0 END AS bit) AS IsSignOverdue
        FROM sal.Deposit d JOIN sal.[Transaction] t ON t.Id = d.TransactionId
        """;
}
