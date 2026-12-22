using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.AI;

/// <summary>
/// Effect of workflow AI_DATA_POLICY (BQ-45: what data may leave for which AI provider is a legal / management decision, not a technical one).
/// Approved: the previously approved policy of the same data class is retired and this one becomes APPROVED with ApprovedBy = the final
/// approver (the CHECK ApprovedBy &lt;&gt; CreatedBy and the immutability trigger of V104 still guard the table). Rejected: REJECTED (final).
/// Returned / withdrawn: back to DRAFT.
/// </summary>
public sealed class DataPolicyWorkflowHandler(IDbSession db, IAuditLog audit) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string DocumentType = "AI_DATA_POLICY";

    string IWorkflowDocumentHandler.DocumentType => DocumentType;

    public static WorkflowDocumentType Registration =>
        new(DocumentType, "Chính sách dữ liệu gửi tới AI", "PL", PlatformPermissions.AiDataPolicyApprove, AiAdministration.DataClasses,
            SelfApprovalForbidden: true);   // ADR-129: security setting, never self-approved

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await FirstAsync<DataPolicyDto>($"SELECT {AiAdministration.PolicyColumns} FROM ai.DataPolicy WITH (UPDLOCK) WHERE Id = @DocumentId AND IsDeleted = 0",
                    new { o.DocumentId }) ?? throw new NotFoundException("Chính sách dữ liệu AI", o.DocumentId);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Chính sách không ở trạng thái chờ duyệt.");
        // (No OUTPUT clause: the table has an immutability trigger.)
        var retired = (await QueryAsync<long>("""
            SELECT Id FROM ai.DataPolicy WITH (UPDLOCK, HOLDLOCK) WHERE DataClass = @DataClass AND Status = 'APPROVED' AND IsDeleted = 0;
            """, new { p.DataClass })).ToList();
        if (retired.Count > 0)
            await ExecAsync("""
                UPDATE ai.DataPolicy SET Status = 'RETIRED', UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME() WHERE Id IN @retired;
                """, new { retired, UserId = o.ActorUserId });
        await ExecAsync("""
            UPDATE ai.DataPolicy SET Status = 'APPROVED', ApprovedBy = @UserId, ApprovedAt = SYSUTCDATETIME(), UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { p.Id, UserId = o.ActorUserId });
        await audit.WriteAsync("APPROVE", "ai.DataPolicy", p.Id, new { p.Status },
            new { Status = "APPROVED", RetiredPolicyIds = retired, WorkflowInstanceId = o.InstanceId }, ct: ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "RETURN", "DRAFT", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "WITHDRAW", "DRAFT", ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, CancellationToken ct)
    {
        if (await ExecAsync("""
                UPDATE ai.DataPolicy SET Status = @status, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, UserId = o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Chính sách không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, "ai.DataPolicy", o.DocumentId, new { Status = "PENDING_APPROVAL" },
            new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, ct: ct);
    }
}
