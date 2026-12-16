using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Workflow;

/// <summary>
/// SLA follow-up for approval tasks (03 §4, ADR-009). Informational only – it never approves, reassigns or skips a task:
///  • reminder: a pending task past its DueAt ⇒ one notification to the assignee (RemindedAt, history REMIND);
///  • escalation: still pending one more SLA period after DueAt ⇒ one notification to the submitter and the tenant administrators
///    (EscalatedAt, history ESCALATE). Who else should be told, and whether escalation may reassign, is open (BQ-73).
/// Each task is marked with a guarded UPDATE in the same transaction as its notification, so concurrent Workers notify once.
/// </summary>
public sealed class WorkflowSlaJob(IDbSession db, IServiceScopeFactory scopes, IClock clock) : IScheduledJob
{
    private sealed record Due(long TaskId, long InstanceId, long AssigneeUserId, long SubmittedBy, string Title);

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var tenants = (await db.Connection.QueryAsync<long>("""
            SELECT DISTINCT t.TenantId FROM wf.WorkflowTask t
            WHERE t.Status = 'PENDING' AND t.DueAt <= @now AND (t.RemindedAt IS NULL OR t.EscalatedAt IS NULL);
            """, new { now })).ToList();
        int reminded = 0, escalated = 0;
        foreach (var tenantId in tenants)
        {
            ct.ThrowIfCancellationRequested();
            var (r, e) = await SystemScopes.ForTenantAsync(scopes, tenantId, $"job:workflow-sla:{now:yyyyMMddHHmm}", sp => RunTenantAsync(sp, now, ct));
            reminded += r;
            escalated += e;
        }
        return $"tenants={tenants.Count} reminded={reminded} escalated={escalated}";
    }

    private static async Task<(int, int)> RunTenantAsync(IServiceProvider sp, DateTime now, CancellationToken ct)
    {
        var session = sp.GetRequiredService<IDbSession>();
        var notify = sp.GetRequiredService<INotificationSink>();
        var users = sp.GetRequiredService<IUserDirectory>();
        var ctx = sp.GetRequiredService<IDataContextAccessor>().Current;

        const string select = """
            SELECT t.Id AS TaskId, t.InstanceId, t.AssigneeUserId, i.SubmittedBy, i.Title
            FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            JOIN wf.WorkflowStep s ON s.Id = t.StepId
            WHERE t.TenantId = @TenantId AND t.Status = 'PENDING' AND i.Status = 'PENDING' AND i.IsDeleted = 0 AND t.DueAt <= @now
            """;
        var toRemind = (await session.Connection.QueryAsync<Due>(select + " AND t.RemindedAt IS NULL;", new { ctx.TenantId, now })).ToList();
        var toEscalate = (await session.Connection.QueryAsync<Due>(
            select + " AND t.EscalatedAt IS NULL AND s.SlaHours IS NOT NULL AND DATEADD(hour, s.SlaHours, t.DueAt) <= @now;",
            new { ctx.TenantId, now })).ToList();

        int reminded = 0, escalated = 0;
        foreach (var d in toRemind)
            if (await session.InTransactionAsync(async () =>
                {
                    if (!await MarkAsync(session, d, "RemindedAt", "REMIND", now, ctx.TenantId!.Value)) return false;
                    await notify.NotifyAsync([d.AssigneeUserId], "APPROVAL_OVERDUE", $"Quá hạn phê duyệt: {d.Title}",
                        "Nhiệm vụ phê duyệt của bạn đã quá thời hạn xử lý.", "wf.WorkflowInstance", d.InstanceId, ct);
                    return true;
                }, ct: ct)) reminded++;

        if (toEscalate.Count > 0)
        {
            var admins = await users.ListTenantAdminsAsync(ct);
            foreach (var d in toEscalate)
                if (await session.InTransactionAsync(async () =>
                    {
                        if (!await MarkAsync(session, d, "EscalatedAt", "ESCALATE", now, ctx.TenantId!.Value)) return false;
                        await notify.NotifyAsync(admins.Append(d.SubmittedBy).Where(u => u != d.AssigneeUserId), "APPROVAL_ESCALATED",
                            $"Phê duyệt chậm quá hạn: {d.Title}",
                            "Một nhiệm vụ phê duyệt đã quá hạn thêm một chu kỳ SLA. Hệ thống không tự chuyển người duyệt.",
                            "wf.WorkflowInstance", d.InstanceId, ct);
                        return true;
                    }, ct: ct)) escalated++;
        }
        return (reminded, escalated);
    }

    private static async Task<bool> MarkAsync(IDbSession session, Due d, string column, string action, DateTime now, long tenantId)
    {
        // column is one of two constants above, never user input
        var updated = await session.Connection.ExecuteAsync($"""
            UPDATE wf.WorkflowTask SET {column} = @now, UpdatedAt = @now
            WHERE Id = @TaskId AND Status = 'PENDING' AND {column} IS NULL;
            """, new { d.TaskId, now }, session.Transaction);
        if (updated == 0) return false;
        await session.Connection.ExecuteAsync("""
            INSERT wf.WorkflowHistory (TenantId, InstanceId, TaskId, Action, ActorUserId, Comment)
            VALUES (@tenantId, @InstanceId, @TaskId, @action, NULL, NULL);
            """, new { tenantId, d.InstanceId, d.TaskId, action }, session.Transaction);
        return true;
    }
}
