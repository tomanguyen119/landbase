using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>
/// Workflow QUOTATION_DISCOUNT (03 §4): a person holding sal.quotation.approve – of the role named by the SAL_DISCOUNT_APPROVAL tier (the
/// definition's variant) – approves the discount. Approved: ISSUED (approver ≠ creator ≠ submitter; ApprovedBy ≠ CreatedBy is also a CHECK);
/// rejected: REJECTED; returned or withdrawn by the submitter: DRAFT (recalculated again at the next issue). The amounts never change here.
/// </summary>
public sealed class QuotationWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock, PromotionLedger promotions) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "QUOTATION_DISCOUNT";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt chiết khấu báo giá", SalesModule.Code, SalesPermissions.QuotationApprove, SalesPolicies.ApprovalLevels);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var q = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy, long? IssuedBy)>("""
            SELECT Id, LegalEntityId, Status, CreatedBy, IssuedBy FROM sal.Quotation WITH (UPDLOCK, ROWLOCK) WHERE Id = @DocumentId AND IsDeleted = 0;
            """, new { o.DocumentId });
        if (q == default) throw new NotFoundException("Báo giá", o.DocumentId);
        if (q.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Báo giá không ở trạng thái chờ duyệt.");
        if (o.ActorUserId == q.CreatedBy || o.ActorUserId == q.IssuedBy)
            throw new BusinessRuleException("WF_SELF_APPROVAL", "Người lập/trình báo giá không tự duyệt chiết khấu.");
        var now = clock.UtcNow;
        await ExecAsync("""
            UPDATE sal.Quotation SET Status = 'ISSUED', ApprovedBy = @ActorUserId, ApprovedAt = @now, IssuedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, now, q.Id });
        await audit.WriteAsync("APPROVE", QuotationService.Entity, q.Id, before: new { q.Status },
            after: new { Status = "ISSUED", o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: q.LegalEntityId, ct: ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "RETURN", "DRAFT", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "WITHDRAW", "DRAFT", ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, CancellationToken ct)
    {
        var le = await FirstAsync<long?>("SELECT LegalEntityId FROM sal.Quotation WHERE Id = @DocumentId;", new { o.DocumentId });
        if (await ExecAsync("""
                UPDATE sal.Quotation SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Báo giá không ở trạng thái chờ duyệt.");
        // Rejected, returned or withdrawn: the quota reserved at submission is given back (taken again at the next issue – ADR-083).
        await promotions.ReleaseQuotationAsync(o.DocumentId, $"Duyệt chiết khấu: {action}", o.ActorUserId);
        await audit.WriteAsync(action, QuotationService.Entity, o.DocumentId, before: new { Status = "PENDING_APPROVAL" },
            after: new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: le, ct: ct);
    }
}
