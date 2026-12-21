using Dapper;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Sales;

/// <summary>
/// LD-003 (1): expires one unpaid deposit offer, in the caller's transaction – the same pattern as <see cref="HoldExpirer"/>. The deposit and the
/// transaction are read again under UPDLOCK; nothing happens unless the deposit is still PENDING_PAYMENT with no money, the transaction BOOKED with
/// no open cancellation / swap request, SAL_DEPOSIT_POLICY.autoExpireUnpaid holds and the end of the due date + paymentGraceHours has passed, and
/// M12 (<see cref="IUnpaidDepositCollection"/>) reports no money allocated, no confirmed receipt and no receipt waiting for confirmation. Then:
/// Deposit → CANCELLED, its deposit schedule CLOSED, Transaction BOOKED → EXPIRED (inactive, history "SYSTEM: quá hạn nộp cọc"), promotions given
/// back, property SALES BOOKED → AVAILABLE (JOB trigger of M09). A deposit with any money is never touched (LD-003 (2) is a person's decision).
/// Idempotent.
/// </summary>
public sealed class UnpaidDepositExpirer(IDbSession db, IPropertyStatusService statuses, IUnpaidDepositCollection collection, IOutbox outbox, IAuditLog audit,
    IDataContextAccessor ctx, IClock clock, PromotionLedger promotions) : RepositoryBase(db)
{
    public const string Reason = "SYSTEM: quá hạn nộp cọc";

    internal async Task<bool> ExpireAsync(long depositId, DepositPolicy policy, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Expiry runs inside a transaction.");
        var now = clock.UtcNow;
        var d = await FirstAsync<(long Id, string DepositNo, long TransactionId, long LegalEntityId, string Status, decimal PaidAmount, DateTime DueDate)>("""
            SELECT Id, DepositNo, TransactionId, LegalEntityId, Status, PaidAmount, CAST(DueDate AS datetime2) AS DueDate
            FROM sal.Deposit WITH (UPDLOCK, ROWLOCK) WHERE Id = @depositId AND IsDeleted = 0;
            """, new { depositId });
        if (d == default || d.Status != "PENDING_PAYMENT" || d.PaidAmount != 0) return false;
        if (!policy.AutoExpireUnpaid || now < policy.ExpiresAtUtc(DateOnly.FromDateTime(d.DueDate))) return false;
        var t = await FirstAsync<(long Id, string TransactionNo, long ProjectId, long PropertyId, string Status)>("""
            SELECT Id, TransactionNo, ProjectId, PropertyId, Status FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @TransactionId;
            """, new { d.TransactionId });
        if (t == default || t.Status != "BOOKED") return false;
        if (await ScalarAsync<int>(OpenRequestSql, new { d.TransactionId }) > 0) return false;   // a person is deciding about this deal
        if (!(await collection.MoneyStateAsync(t.Id, ct)).Untouched) return false;              // money received or a receipt waiting

        var c = ctx.Current;
        if (await ExecAsync("""
                UPDATE sal.Deposit SET Status = 'CANCELLED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'PENDING_PAYMENT' AND PaidAmount = 0;
                """, new { d.Id, c.UserId }) == 0)
            return false;
        await collection.CloseUnpaidDepositScheduleAsync(t.Id, $"{Reason} (phiếu cọc {d.DepositNo})", ct);
        await ExecAsync("""
            UPDATE sal.[Transaction] SET Status = 'EXPIRED', IsActive = 0, CloseReason = @Reason, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @UserId
            WHERE Id = @Id AND Status = 'BOOKED';
            INSERT INTO sal.TransactionStatusHistory (TenantId, TransactionId, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId)
            VALUES (@TenantId, @Id, 'BOOKED', 'EXPIRED', @Reason, @UserId, 'Deposit', @DepositId);
            """, new { t.Id, now, Reason, c.UserId, c.TenantId, DepositId = d.Id });
        await promotions.ReleaseTransactionAsync(t.Id, Reason, c.UserId);
        await statuses.ChangeAsync(new StatusChangeCommand(t.PropertyId, StatusDimensions.Sales, "AVAILABLE", "sal", TriggerKinds.Job, SourceType: "Deposit",
            SourceId: d.Id, Reason: Reason, TransactionId: t.Id), ct);
        await outbox.EnqueueAsync(new TransactionStatusChanged(c.TenantId!.Value, d.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, "BOOKED",
            "EXPIRED", "Deposit", d.Id, now), ct);
        await audit.WriteAsync("EXPIRE", DepositService.Entity, d.Id, before: new { Status = "PENDING_PAYMENT", DueDate = DateOnly.FromDateTime(d.DueDate) },
            after: new { Status = "CANCELLED", TransactionStatus = "EXPIRED", reason = Reason, policy.PaymentGraceHours }, legalEntityId: d.LegalEntityId, ct: ct);
        return true;
    }

    internal const string OpenRequestSql = """
        SELECT (SELECT COUNT(*) FROM sal.Cancellation WHERE TransactionId = @TransactionId AND Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0)
             + (SELECT COUNT(*) FROM sal.UnitSwap WHERE (FromTransactionId = @TransactionId OR ToTransactionId = @TransactionId)
                AND Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0);
        """;
}

/// <summary>
/// Every five minutes (LD-003): unpaid deposit offers whose due date has passed (BOOKED, PENDING_PAYMENT, nothing paid), at most 500 per run, each
/// in its own transaction. The SAL_DEPOSIT_POLICY in force today for the deal's legal entity / project decides (autoExpireUnpaid, absent = true;
/// paymentGraceHours, absent = 0); no approved policy = nothing expires. Needs <see cref="IBusinessRules"/> and M12's
/// <see cref="IUnpaidDepositCollection"/> (AddCollectionJobs) in the Worker.
/// </summary>
public sealed class DepositExpiryJob(IDbSession db, IServiceScopeFactory scopes, IClock clock) : IScheduledJob
{
    public const string JobId = "sal-deposit-expiry";

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var today = clock.BusinessToday;
        var due = (await db.Connection.QueryAsync<(long TenantId, long Id, long LegalEntityId, long ProjectId)>("""
            SELECT TOP (500) d.TenantId, d.Id, t.LegalEntityId, t.ProjectId
            FROM sal.Deposit d JOIN sal.[Transaction] t ON t.Id = d.TransactionId
            WHERE d.Status = 'PENDING_PAYMENT' AND d.PaidAmount = 0 AND d.IsDeleted = 0 AND d.DueDate < @today AND t.Status = 'BOOKED'
            ORDER BY d.DueDate, d.Id;
            """, new { today = today.ToDateTime(TimeOnly.MinValue) })).ToList();
        int expired = 0, kept = 0, failed = 0;
        foreach (var tenant in due.GroupBy(d => d.TenantId))
        {
            ct.ThrowIfCancellationRequested();
            var (ok, skip, ko) = await SystemScopes.ForTenantAsync(scopes, tenant.Key, $"job:{JobId}:{clock.UtcNow:yyyyMMddHHmm}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                var rules = sp.GetRequiredService<IBusinessRules>();
                var expirer = sp.GetRequiredService<UnpaidDepositExpirer>();
                int a = 0, s = 0, f = 0;
                foreach (var (_, id, le, project) in tenant)
                {
                    try
                    {
                        var rule = await rules.ResolveAsync(SalesRules.DepositPolicy, new RuleScope(le, project), today, ct);
                        if (rule is null) { s++; continue; }
                        var policy = SalesPolicies.ParseDeposit(rule.ValueJson);
                        if (await session.InTransactionAsync(() => expirer.ExpireAsync(id, policy, ct), ct: ct)) a++;
                        else s++;
                    }
                    catch (AppException) { f++; }
                }
                return (a, s, f);
            });
            expired += ok;
            kept += skip;
            failed += ko;
        }
        return $"due={due.Count} expired={expired} kept={kept} failed={failed}";
    }
}
