using System.Text.Json;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>
/// Quota / budget of promotions (ADR-083), kept in sal.PromotionReservation – one row per (quotation, applied policy):
///  • RESERVED when a quotation of a transaction is issued (or sent for discount approval), expiring with the quotation (ExpiresAt = ValidUntil);
///    accepting the quotation pins it (ExpiresAt NULL) and releases the reservations of the other quotations of the transaction;
///  • CONFIRMED when the deposit is created (HOLD → BOOKED);
///  • RELEASED when the quotation is cancelled / rejected / returned, or the transaction is closed (cancelled, swapped out, hold released or
///    expired). An expired quotation's reservation simply stops counting (no job needed).
/// Usage counts one unit per transaction (several quotations of one deal never take two units) and its largest amount. Reserving takes an
/// application lock per (tenant, project, policy code), re-reads the usage and refuses SAL_PROMOTION_QUOTA_EXHAUSTED (409) when the quota,
/// budget or per-customer limit is used up meanwhile – two concurrent issues can never both take the last unit.
/// </summary>
public sealed class PromotionLedger(IDbSession db, IClock clock) : RepositoryBase(db)
{
    private const string ActiveWhere = "IsDeleted = 0 AND (Status = 'CONFIRMED' OR (Status = 'RESERVED' AND (ExpiresAt IS NULL OR ExpiresAt > @now)))";

    /// <summary>Used quota per policy code of a project; the customer's share separately; a transaction's own reservations excluded.</summary>
    public async Task<IReadOnlyDictionary<string, PromotionUsage>> UsageAsync(long projectId, long? customerId, long? excludeTransactionId,
        string? policyCode = null)
    {
        var rows = await QueryAsync<(string PolicyCode, int Units, decimal Amount, int CustomerUnits, decimal CustomerAmount)>($"""
            WITH a AS (
                SELECT PolicyCode, TransactionId, CustomerId, MAX(Amount) AS Amount FROM sal.PromotionReservation
                WHERE ProjectId = @projectId AND {ActiveWhere} AND (@excludeTransactionId IS NULL OR TransactionId <> @excludeTransactionId)
                  AND (@policyCode IS NULL OR PolicyCode = @policyCode)
                GROUP BY PolicyCode, TransactionId, CustomerId)
            SELECT PolicyCode, COUNT(*) AS Units, ISNULL(SUM(Amount), 0) AS Amount,
                   SUM(CASE WHEN CustomerId = @customerId THEN 1 ELSE 0 END) AS CustomerUnits,
                   ISNULL(SUM(CASE WHEN CustomerId = @customerId THEN Amount ELSE 0 END), 0) AS CustomerAmount
            FROM a GROUP BY PolicyCode;
            """, new { projectId, customerId, excludeTransactionId, policyCode, now = clock.UtcNow });
        return rows.ToDictionary(r => r.PolicyCode, r => new PromotionUsage(r.Units, r.Amount, r.CustomerUnits, r.CustomerAmount), StringComparer.Ordinal);
    }

    /// <summary>Reserves every applied promotion of an issued quotation (in the caller's database transaction).</summary>
    public async Task ReserveAsync(long tenantId, long legalEntityId, long quotationId, long transactionId, long customerId, QuotePricing p,
        DateTime expiresAt, long? userId)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Promotion reservations are taken inside a transaction.");
        var applied = p.Policies.Where(l => l.Result == "APPLIED" && l.Effect != "PAYMENT_TERM").OrderBy(l => l.PolicyCode, StringComparer.Ordinal).ToList();
        foreach (var l in applied)
        {
            if (l.Quota is { Any: true } quota)
            {
                await ExecAsync("EXEC sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
                    new { res = $"sal.promotion:{tenantId}:{p.ProjectId}:{l.PolicyCode}" });
                var used = (await UsageAsync(p.ProjectId, customerId, transactionId, l.PolicyCode)).GetValueOrDefault(l.PolicyCode)
                           ?? new PromotionUsage(0, 0m, 0, 0m);
                string? why = null;
                if (quota.MaxUnits is { } mu && used.Units + 1 > mu) why = $"hết suất ({used.Units}/{mu} căn)";
                else if (quota.MaxAmount is { } ma && used.Amount + l.Amount > ma) why = $"vượt ngân sách ({used.Amount:N0} + {l.Amount:N0} > {ma:N0})";
                else if (quota.PerCustomerMaxUnits is { } cu && used.CustomerUnits + 1 > cu) why = $"khách đã hưởng {used.CustomerUnits}/{cu} căn";
                else if (quota.PerCustomerMaxAmount is { } ca && used.CustomerAmount + l.Amount > ca) why = "vượt hạn mức của khách hàng";
                if (why is not null)
                    throw new SalesConflictException("SAL_PROMOTION_QUOTA_EXHAUSTED",
                        $"Khuyến mãi {l.PolicyCode}: {why}. Tính lại báo giá để xem giá không có khuyến mãi này.",
                        new Dictionary<string, string[]> { ["policyCode"] = [l.PolicyCode] });
            }
            await ExecAsync("""
                INSERT INTO sal.PromotionReservation (TenantId, LegalEntityId, ProjectId, SalesPolicyId, PolicyCode, QuotationId, TransactionId, PropertyId,
                    CustomerId, Effect, BenefitKind, Amount, Status, ExpiresAt, CreatedBy)
                VALUES (@tenantId, @legalEntityId, @ProjectId, @PolicyId, @PolicyCode, @quotationId, @transactionId, @PropertyId, @customerId, @Effect,
                    @BenefitKind, @Amount, 'RESERVED', @expiresAt, @userId);
                """, new
            {
                tenantId, legalEntityId, p.ProjectId, l.PolicyId, l.PolicyCode, quotationId, transactionId, p.PropertyId, customerId, l.Effect,
                BenefitKind = l.Benefit?.Kind, l.Amount, expiresAt, userId,
            });
        }
    }

    /// <summary>Accepted quotation: its reservations no longer expire; the other quotations of the transaction give theirs back.</summary>
    public Task PinAcceptedAsync(long quotationId, long transactionId, long? userId) =>
        ExecAsync("""
            UPDATE sal.PromotionReservation SET ExpiresAt = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE QuotationId = @quotationId AND Status = 'RESERVED';
            UPDATE sal.PromotionReservation SET Status = 'RELEASED', ReleasedAt = @now, ReleaseReason = N'Báo giá khác của giao dịch được chấp nhận',
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TransactionId = @transactionId AND QuotationId <> @quotationId AND Status = 'RESERVED';
            """, new { quotationId, transactionId, userId, now = clock.UtcNow });

    public Task ConfirmTransactionAsync(long transactionId, long? userId) =>
        ExecAsync("""
            UPDATE sal.PromotionReservation SET Status = 'CONFIRMED', ConfirmedAt = @now, ExpiresAt = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TransactionId = @transactionId AND Status = 'RESERVED' AND ExpiresAt IS NULL;
            """, new { transactionId, userId, now = clock.UtcNow });

    public Task ReleaseQuotationAsync(long quotationId, string reason, long? userId) =>
        ExecAsync("""
            UPDATE sal.PromotionReservation SET Status = 'RELEASED', ReleasedAt = @now, ReleaseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE QuotationId = @quotationId AND Status = 'RESERVED';
            """, new { quotationId, reason = Short(reason), userId, now = clock.UtcNow });

    /// <summary>The accepted quotation is replaced by another one of the same deal (ADR-090): its reservations, confirmed or not, are given back.</summary>
    public Task ReleaseReplacedQuotationAsync(long quotationId, string reason, long? userId) =>
        ExecAsync("""
            UPDATE sal.PromotionReservation SET Status = 'RELEASED', ReleasedAt = @now, ReleaseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE QuotationId = @quotationId AND Status IN ('RESERVED','CONFIRMED');
            """, new { quotationId, reason = Short(reason), userId, now = clock.UtcNow });

    /// <summary>The transaction is closed (cancelled, swapped out, released, expired): every reservation, confirmed or not, is given back.</summary>
    public Task ReleaseTransactionAsync(long transactionId, string reason, long? userId) =>
        ExecAsync("""
            UPDATE sal.PromotionReservation SET Status = 'RELEASED', ReleasedAt = @now, ReleaseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TransactionId = @transactionId AND Status IN ('RESERVED','CONFIRMED');
            """, new { transactionId, reason = Short(reason), userId, now = clock.UtcNow });

    private static string Short(string s) => s.Length > 500 ? s[..500] : s;

    internal static string BenefitJson(PromotionBenefit? b) => b is null ? "" : JsonSerializer.Serialize(b, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}
