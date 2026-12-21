using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Workflow;

/// <summary>The one implementation of withdrawing a pending approval (used by <see cref="WorkflowEngine"/> and registered alone in the Worker).</summary>
public sealed class WorkflowWithdrawal(IDbSession db, IDataContextAccessor ctx, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowWithdrawal
{
    public async Task WithdrawAsync(string documentType, long documentId, string reason, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Workflow withdrawal must run inside the document's transaction.");
        var id = await FirstAsync<long?>("""
            SELECT Id FROM wf.WorkflowInstance WITH (UPDLOCK)
            WHERE DocumentType = @documentType AND DocumentId = @documentId AND Status = 'PENDING' AND IsDeleted = 0;
            """, new { documentType, documentId });
        if (id is null) return;
        var c = ctx.Current;
        await ExecAsync("""
            UPDATE wf.WorkflowTask SET Status = 'CANCELLED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE InstanceId = @id AND Status = 'PENDING';
            UPDATE wf.WorkflowInstance SET Status = 'CANCELLED', CompletedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @id AND Status = 'PENDING';
            INSERT wf.WorkflowHistory (TenantId, InstanceId, TaskId, Action, ActorUserId, Comment)
            VALUES (@TenantId, @id, NULL, 'WITHDRAW', @UserId, @reason);
            """, new { id, now = clock.UtcNow, c.UserId, c.TenantId, reason });
        await audit.WriteAsync("WITHDRAW", "wf.WorkflowInstance", id, null, new { documentType, documentId, reason }, null, ct);
    }
}
