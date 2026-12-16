using Dapper;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Sales;

/// <summary>
/// Expires one hold whose time is over (03 §2.3 step 5), in the caller's transaction: reads the hold again under UPDLOCK (it may have been
/// converted or released meanwhile – then nothing happens), Hold → EXPIRED, Transaction → EXPIRED (inactive, reason), property SALES
/// HOLD → AVAILABLE (JOB trigger of M09). Idempotent. The hold queue (BQ-36) is not part of this slice.
/// </summary>
public sealed class HoldExpirer(IDbSession db, IPropertyStatusService statuses, IOutbox outbox, IAuditLog audit, IDataContextAccessor ctx, IClock clock)
    : RepositoryBase(db)
{
    public const string Reason = "Hết thời hạn giữ chỗ";

    public async Task<bool> ExpireAsync(long holdId, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Expiry runs inside a transaction.");
        var now = clock.UtcNow;
        var h = await FirstAsync<(long Id, long TransactionId, long LegalEntityId, string Status, DateTime ExpiresAt)>("""
            SELECT Id, TransactionId, LegalEntityId, Status, ExpiresAt FROM sal.Hold WITH (UPDLOCK, ROWLOCK) WHERE Id = @holdId AND IsDeleted = 0;
            """, new { holdId });
        if (h == default || h.Status != "ACTIVE" || h.ExpiresAt > now) return false;
        var t = await FirstAsync<(long Id, string TransactionNo, long ProjectId, long PropertyId, string Status)>("""
            SELECT Id, TransactionNo, ProjectId, PropertyId, Status FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @TransactionId;
            """, new { h.TransactionId });
        var c = ctx.Current;
        await ExecAsync("""
            UPDATE sal.Hold SET Status = 'EXPIRED', ClosedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @holdId AND Status = 'ACTIVE';
            """, new { holdId, now, c.UserId });
        if (t.Status == "HOLD")
        {
            await ExecAsync("""
                UPDATE sal.[Transaction] SET Status = 'EXPIRED', IsActive = 0, CloseReason = @Reason, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'HOLD';
                INSERT INTO sal.TransactionStatusHistory (TenantId, TransactionId, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId)
                VALUES (@TenantId, @Id, 'HOLD', 'EXPIRED', @Reason, @UserId, 'Hold', @holdId);
                """, new { t.Id, now, Reason, c.UserId, c.TenantId, holdId });
            await statuses.ChangeAsync(new StatusChangeCommand(t.PropertyId, StatusDimensions.Sales, "AVAILABLE", "sal", TriggerKinds.Job, SourceType: "Hold",
                SourceId: holdId, Reason: Reason, TransactionId: t.Id), ct);
            await outbox.EnqueueAsync(new TransactionStatusChanged(c.TenantId!.Value, h.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, "HOLD",
                "EXPIRED", "Hold", holdId, now), ct);
        }
        await audit.WriteAsync("EXPIRE", TransactionService.HoldEntity, holdId, before: new { Status = "ACTIVE", h.ExpiresAt }, after: new { Status = "EXPIRED" },
            legalEntityId: h.LegalEntityId, ct: ct);
        return true;
    }
}

/// <summary>Every minute: expires holds past their time, at most 500 per run, each in its own transaction (one failure does not stop the batch).</summary>
public sealed class HoldExpiryJob(IDbSession db, IServiceScopeFactory scopes, IClock clock) : IScheduledJob
{
    public const string JobId = "sal-hold-expiry";

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var due = (await db.Connection.QueryAsync<(long TenantId, long Id)>("""
            SELECT TOP (500) TenantId, Id FROM sal.Hold WHERE Status = 'ACTIVE' AND IsDeleted = 0 AND ExpiresAt <= @now ORDER BY ExpiresAt, Id;
            """, new { now })).ToList();
        int expired = 0, failed = 0;
        foreach (var tenant in due.GroupBy(d => d.TenantId))
        {
            ct.ThrowIfCancellationRequested();
            var (ok, ko) = await SystemScopes.ForTenantAsync(scopes, tenant.Key, $"job:{JobId}:{now:yyyyMMddHHmm}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                var expirer = sp.GetRequiredService<HoldExpirer>();
                int a = 0, f = 0;
                foreach (var (_, id) in tenant)
                {
                    try
                    {
                        if (await session.InTransactionAsync(() => expirer.ExpireAsync(id, ct), ct: ct)) a++;
                    }
                    catch (AppException) { f++; }
                }
                return (a, f);
            });
            expired += ok;
            failed += ko;
        }
        return $"due={due.Count} expired={expired} failed={failed}";
    }
}
