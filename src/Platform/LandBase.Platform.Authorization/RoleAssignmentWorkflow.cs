using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

public static class RoleAssignmentStatus
{
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Active = "ACTIVE";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
}

/// <summary>
/// Effect of workflow ROLE_ASSIGNMENT (05 §9 #15): a role holding a critical permission becomes effective only when a second person approves.
/// The approver differs from the assigner (engine: submitter) and from the person receiving the role (excluded approver; also a CHECK).
/// No "return for revision": an assignment is approved or rejected as requested.
/// </summary>
public sealed class RoleAssignmentWorkflowHandler(IDbSession db, IAuditLog audit) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string DocumentType = "ROLE_ASSIGNMENT";

    string IWorkflowDocumentHandler.DocumentType => DocumentType;

    public static WorkflowDocumentType Registration =>
        new(DocumentType, "Gán vai trò có quyền trọng yếu", "PL", PlatformPermissions.RoleAssignmentApprove, [], SupportsReturn: false,
            SelfApprovalForbidden: true);   // ADR-129: granting rights is never self-approved

    public Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct) =>
        SetAsync(o, RoleAssignmentStatus.Active, "APPROVE_ROLE", "ApprovedBy = @UserId, ApprovedAt = SYSUTCDATETIME(),", ct);

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, RoleAssignmentStatus.Rejected, "REJECT_ROLE", "", ct);

    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) =>
        throw new BusinessRuleException("INVALID_TRANSITION", "Phân công vai trò không hỗ trợ trả lại.");

    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, RoleAssignmentStatus.Cancelled, "CANCEL_ROLE", "", ct);

    private async Task SetAsync(WorkflowOutcome o, string status, string action, string extra, CancellationToken ct)
    {
        if (await ExecAsync($"""
                UPDATE core.RoleAssignment SET Status = @status, {extra} UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, UserId = o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Phân công vai trò không còn ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, "core.RoleAssignment", o.DocumentId, new { Status = RoleAssignmentStatus.PendingApproval },
            new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, null, ct);
    }
}
