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
/// Unit swaps (ADR-018): holds of the source or target of a swap waiting for approval do not expire (the approval decides); a draft swap whose
/// source or target hold expires is dropped (CANCELLED) and, when the source expired, the target hold is released.
/// </summary>
public sealed class HoldExpirer(IDbSession db, IPropertyStatusService statuses, IOutbox outbox, IAuditLog audit, IDataContextAccessor ctx, IClock clock,
    PromotionLedger promotions, IWorkflowWithdrawal workflow) : RepositoryBase(db)
{
    public const string Reason = "Hết thời hạn giữ chỗ";

    public async Task<bool> ExpireAsync(long holdId, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Expiry runs inside a transaction.");
        var now = clock.UtcNow;
        var h = await FirstAsync<(long Id, long TransactionId, long LegalEntityId, string Status, DateTime ExpiresAt, string ApprovalStatus)>("""
            SELECT Id, TransactionId, LegalEntityId, Status, ExpiresAt, ApprovalStatus FROM sal.Hold WITH (UPDLOCK, ROWLOCK) WHERE Id = @holdId AND IsDeleted = 0;
            """, new { holdId });
        if (h == default || h.Status != "ACTIVE" || h.ExpiresAt > now) return false;
        if (await ScalarAsync<int>(PendingSwapSql, new { h.TransactionId }) > 0) return false;
        var t = await FirstAsync<(long Id, string TransactionNo, long ProjectId, long PropertyId, string Status)>("""
            SELECT Id, TransactionNo, ProjectId, PropertyId, Status FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @TransactionId;
            """, new { h.TransactionId });
        var c = ctx.Current;
        await ExecAsync("""
            UPDATE sal.Hold SET Status = 'EXPIRED', ClosedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId,
                ApprovalStatus = CASE WHEN ApprovalStatus = 'PENDING' THEN 'WITHDRAWN' ELSE ApprovalStatus END
            WHERE Id = @holdId AND Status = 'ACTIVE';
            """, new { holdId, now, c.UserId });
        // LD-001: a hold that expires while waiting for approval leaves no task behind – the SAL_HOLD request is withdrawn in the same transaction.
        var pending = h.ApprovalStatus == HoldApproval.Pending;
        if (pending) await workflow.WithdrawAsync(HoldWorkflowHandler.Type, holdId, Reason, ct);
        if (t.Status == "HOLD")
        {
            await ExecAsync("""
                UPDATE sal.[Transaction] SET Status = 'EXPIRED', IsActive = 0, CloseReason = @Reason, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'HOLD';
                INSERT INTO sal.TransactionStatusHistory (TenantId, TransactionId, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId)
                VALUES (@TenantId, @Id, 'HOLD', 'EXPIRED', @Reason, @UserId, 'Hold', @holdId);
                """, new { t.Id, now, Reason, c.UserId, c.TenantId, holdId });
            await promotions.ReleaseTransactionAsync(t.Id, Reason, c.UserId);
            await statuses.ChangeAsync(new StatusChangeCommand(t.PropertyId, StatusDimensions.Sales, "AVAILABLE", "sal", TriggerKinds.Job, SourceType: "Hold",
                SourceId: holdId, Reason: Reason, TransactionId: t.Id), ct);
            await outbox.EnqueueAsync(new TransactionStatusChanged(c.TenantId!.Value, h.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, "HOLD",
                "EXPIRED", "Hold", holdId, now), ct);
        }
        await audit.WriteAsync("EXPIRE", TransactionService.HoldEntity, holdId, before: new { Status = "ACTIVE", h.ExpiresAt, h.ApprovalStatus },
            after: new { Status = "EXPIRED", ApprovalStatus = pending ? HoldApproval.Withdrawn : h.ApprovalStatus },
            legalEntityId: h.LegalEntityId, ct: ct);
        await DropDraftSwapsAsync(h.TransactionId, now, ct);
        return true;
    }

    /// <summary>Source or target of a swap waiting for approval (used by the job's selection too).</summary>
    internal const string PendingSwapSql = """
        SELECT COUNT(*) FROM sal.UnitSwap WHERE (FromTransactionId = @TransactionId OR ToTransactionId = @TransactionId) AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
        """;

    private async Task DropDraftSwapsAsync(long txId, DateTime now, CancellationToken ct)
    {
        var c = ctx.Current;
        var swaps = (await QueryAsync<(long Id, string SwapNo, long LegalEntityId, long FromTransactionId, long ToTransactionId)>("""
            SELECT Id, SwapNo, LegalEntityId, FromTransactionId, ToTransactionId FROM sal.UnitSwap WITH (UPDLOCK, ROWLOCK)
            WHERE (FromTransactionId = @txId OR ToTransactionId = @txId) AND Status = 'DRAFT' AND IsDeleted = 0;
            """, new { txId })).ToList();
        foreach (var w in swaps)
        {
            var reason = w.ToTransactionId == txId ? "Giữ chỗ căn đích hết hạn" : "Giữ chỗ căn hiện tại hết hạn";
            await ExecAsync("""
                UPDATE sal.UnitSwap SET Status = 'CANCELLED', DiscardReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'DRAFT';
                """, new { w.Id, reason, c.UserId });
            await audit.WriteAsync("EXPIRE", SwapService.Entity, w.Id, before: new { Status = "DRAFT" }, after: new { Status = "CANCELLED", reason },
                legalEntityId: w.LegalEntityId, ct: ct);
            if (w.FromTransactionId != txId) continue;
            // The source is gone: the target hold taken for the swap is released at once.
            var t = await FirstAsync<(long Id, string TransactionNo, long ProjectId, long PropertyId, string Status)>("""
                SELECT Id, TransactionNo, ProjectId, PropertyId, Status FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @ToTransactionId;
                """, new { w.ToTransactionId });
            if (t.Status != "HOLD") continue;
            var why = $"Đề nghị đổi căn {w.SwapNo} bị hủy: {reason}";
            await ExecAsync("""
                UPDATE sal.Hold SET Status = 'RELEASED', ClosedAt = @now, ReleaseReason = @why, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE TransactionId = @Id AND Status = 'ACTIVE';
                UPDATE sal.[Transaction] SET Status = 'RELEASED', IsActive = 0, CloseReason = @why, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'HOLD';
                INSERT INTO sal.TransactionStatusHistory (TenantId, TransactionId, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId)
                VALUES (@TenantId, @Id, 'HOLD', 'RELEASED', @why, @UserId, @SourceType, @SwapId);
                """, new { t.Id, now, why, c.UserId, c.TenantId, SourceType = SwapService.Entity, SwapId = w.Id });
            await promotions.ReleaseTransactionAsync(t.Id, why, c.UserId);
            await statuses.ChangeAsync(new StatusChangeCommand(t.PropertyId, StatusDimensions.Sales, "AVAILABLE", "sal", TriggerKinds.Job, SourceType: "UnitSwap",
                SourceId: w.Id, Reason: why, TransactionId: t.Id), ct);
            await outbox.EnqueueAsync(new TransactionStatusChanged(c.TenantId!.Value, w.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, "HOLD",
                "RELEASED", "UnitSwap", w.Id, now), ct);
        }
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
            SELECT TOP (500) h.TenantId, h.Id FROM sal.Hold h
            WHERE h.Status = 'ACTIVE' AND h.IsDeleted = 0 AND h.ExpiresAt <= @now
              AND NOT EXISTS (SELECT 1 FROM sal.UnitSwap w WHERE (w.FromTransactionId = h.TransactionId OR w.ToTransactionId = h.TransactionId)
                              AND w.Status = 'PENDING_APPROVAL' AND w.IsDeleted = 0)
            ORDER BY h.ExpiresAt, h.Id;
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
