using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>
/// Workflow SAL_HOLD (LD-001, gap G-B): a hold placed under SAL_HOLD_POLICY.requireApproval = true already locks the unit (nobody else can hold
/// it meanwhile); a person holding sal.hold.approve – never the seller or whoever placed the hold – decides. Approved: ApprovalStatus APPROVED
/// (a deposit is allowed from then on). Rejected, or withdrawn by the submitter: the hold is RELEASED, the transaction closed and the unit back to
/// AVAILABLE. The expiry is never moved; a hold that expires or is released while waiting has its request withdrawn (ApprovalStatus WITHDRAWN, no task
/// left in the inbox). No return to draft.
/// </summary>
public sealed class HoldWorkflowHandler(IDbSession db, TransactionService transactions, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "SAL_HOLD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt giữ chỗ", SalesModule.Code, SalesPermissions.HoldApprove, [], SupportsReturn: false);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var h = await LoadAsync(o);
        // ADR-129: the seller of the hold is the person it is about (subject); allowed only together with the maker.
        WorkflowSelfApproval.Check(o, "Người bán / người giữ chỗ không tự duyệt giữ chỗ.", h.CreatedBy, h.SalesUserId);
        await SetApprovalAsync(h, HoldApproval.Approved, o);
        await audit.WriteAsync("APPROVE", TransactionService.HoldEntity, h.Id, before: new { ApprovalStatus = HoldApproval.Pending, h.Status },
            after: new { ApprovalStatus = HoldApproval.Approved, h.Status, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: h.LegalEntityId, ct: ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "REJECT", HoldApproval.Rejected, "Giữ chỗ bị từ chối duyệt", ct);

    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) =>
        throw new BusinessRuleException("INVALID_TRANSITION", "Duyệt giữ chỗ không hỗ trợ trả lại; hãy duyệt hoặc từ chối.");

    /// <summary>The submitter withdrew the request: the hold is given up, as a release by its owner.</summary>
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "WITHDRAW", HoldApproval.Withdrawn, "Rút yêu cầu duyệt giữ chỗ", ct);

    private async Task CloseAsync(WorkflowOutcome o, string action, string approval, string why, CancellationToken ct)
    {
        var h = await LoadAsync(o);
        await SetApprovalAsync(h, approval, o);
        var released = false;
        if (h.Status == "ACTIVE")
        {
            var reason = string.IsNullOrWhiteSpace(o.Comment) ? why : $"{why}: {o.Comment.Trim()}";
            await transactions.ReleaseHeldTransactionAsync(h.TransactionId, reason, "Hold", h.Id, clock.UtcNow, ct);
            released = true;
        }
        await audit.WriteAsync(action, TransactionService.HoldEntity, h.Id, before: new { ApprovalStatus = HoldApproval.Pending, h.Status },
            after: new { ApprovalStatus = approval, Status = released ? "RELEASED" : h.Status, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: h.LegalEntityId, ct: ct);
    }

    private async Task<HoldState> LoadAsync(WorkflowOutcome o)
    {
        var h = await FirstAsync<HoldState>("""
            SELECT h.Id, h.LegalEntityId, h.TransactionId, h.Status, h.ApprovalStatus, h.CreatedBy, t.SalesUserId
            FROM sal.Hold h WITH (UPDLOCK, ROWLOCK) JOIN sal.[Transaction] t ON t.Id = h.TransactionId
            WHERE h.Id = @DocumentId AND h.IsDeleted = 0;
            """, new { o.DocumentId });
        if (h is null) throw new NotFoundException("Giữ chỗ", o.DocumentId);
        if (h.ApprovalStatus != HoldApproval.Pending) throw new BusinessRuleException("INVALID_TRANSITION", "Giữ chỗ không ở trạng thái chờ duyệt.");
        return h;
    }

    private async Task SetApprovalAsync(HoldState h, string approval, WorkflowOutcome o)
    {
        if (await ExecAsync("""
                UPDATE sal.Hold SET ApprovalStatus = @approval, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @Id AND ApprovalStatus = 'PENDING';
                """, new { approval, o.ActorUserId, h.Id }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Giữ chỗ không ở trạng thái chờ duyệt.");
    }

    private sealed record HoldState(long Id, long LegalEntityId, long TransactionId, string Status, string ApprovalStatus, long? CreatedBy, long SalesUserId);
}
