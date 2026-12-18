using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>
/// Effect of an approval on a versioned sales-catalogue document (sales policy, payment plan template). Approved: APPROVED (approver ≠
/// creator ≠ submitter, also a CHECK) and an outbox event; rejected: REJECTED; returned/withdrawn: DRAFT. Runs in the engine's transaction.
/// </summary>
public abstract class SalesCatalogWorkflowHandler(IDbSession db, IOutbox outbox, IAuditLog audit, IDataContextAccessor ctx) : RepositoryBase(db),
    IWorkflowDocumentHandler
{
    protected abstract string Table { get; }
    protected abstract string CodeColumn { get; }
    protected abstract string Entity { get; }
    protected abstract string Label { get; }
    public abstract string DocumentType { get; }

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var d = await FirstAsync<Doc>($"""
            SELECT Id, LegalEntityId, ProjectId, {CodeColumn} AS Code, VersionNo, EffectiveFrom, EffectiveTo, Status, CreatedBy, SubmittedBy
            FROM {Table} WITH (UPDLOCK, ROWLOCK) WHERE Id = @DocumentId AND IsDeleted = 0;
            """, new { o.DocumentId }) ?? throw new NotFoundException(Label, o.DocumentId);
        if (d.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", $"{Label} không ở trạng thái chờ duyệt.");
        if (o.ActorUserId == d.CreatedBy || o.ActorUserId == d.SubmittedBy)
            throw new BusinessRuleException("WF_SELF_APPROVAL", $"Người lập/trình {Label.ToLowerInvariant()} không tự duyệt.");
        await BeforeApproveAsync(d.Id, d.LegalEntityId, d.ProjectId, d.EffectiveFrom, ct);
        await ExecAsync($"""
            UPDATE {Table} SET Status = 'APPROVED', ApprovedBy = @ActorUserId, ApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, d.Id });
        await audit.WriteAsync("APPROVE", Entity, d.Id, before: new { d.Status }, after: new { Status = "APPROVED", o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: d.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new SalesCatalogApproved(ctx.Current.TenantId!.Value, d.LegalEntityId, d.ProjectId, DocumentType, d.Id, d.Code, d.VersionNo,
            d.EffectiveFrom, d.EffectiveTo), ct);
    }

    /// <summary>Document-specific checks repeated at approval (inside the engine's transaction); a failure keeps the document pending.</summary>
    protected virtual Task BeforeApproveAsync(long id, long legalEntityId, long projectId, DateOnly effectiveFrom, CancellationToken ct) => Task.CompletedTask;

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "RETURN", "DRAFT", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "WITHDRAW", "DRAFT", ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, CancellationToken ct)
    {
        var le = await FirstAsync<long?>($"SELECT LegalEntityId FROM {Table} WHERE Id = @DocumentId;", new { o.DocumentId });
        if (await ExecAsync($"""
                UPDATE {Table} SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", $"{Label} không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, Entity, o.DocumentId, before: new { Status = "PENDING_APPROVAL" },
            after: new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: le, ct: ct);
    }

    private sealed record Doc(long Id, long LegalEntityId, long ProjectId, string Code, int VersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
        string Status, long? CreatedBy, long? SubmittedBy);
}

/// <summary>Workflow SALES_POLICY (03 §4): a person holding prop.salespolicy.approve approves a policy version.</summary>
public sealed class SalesPolicyWorkflowHandler(IDbSession db, IOutbox outbox, IAuditLog audit, IDataContextAccessor ctx)
    : SalesCatalogWorkflowHandler(db, outbox, audit, ctx)
{
    public const string Type = "SALES_POLICY";
    public static WorkflowDocumentType Registration => new(Type, "Chính sách bán hàng", PropertyModule.Code, PropertyPermissions.SalesPolicyApprove, []);
    public override string DocumentType => Type;
    protected override string Table => "prop.SalesPolicy";
    protected override string CodeColumn => "PolicyCode";
    protected override string Entity => SalesPolicyService.Entity;
    protected override string Label => "Chính sách bán hàng";
}

/// <summary>Workflow PAYMENT_PLAN_TEMPLATE (03 §4): a person holding prop.paymentplan.approve approves a payment method version. The late-penalty
/// policy it references must still be approved and effective (ADR-089) – checked again here, not only at submit.</summary>
public sealed class PaymentPlanWorkflowHandler(IDbSession db, IOutbox outbox, IAuditLog audit, IDataContextAccessor ctx, IPenaltyPolicyDirectory penalties,
    IClock clock, IBusinessRules rules, IFormulaDirectory formulas) : SalesCatalogWorkflowHandler(db, outbox, audit, ctx)
{
    public const string Type = "PAYMENT_PLAN_TEMPLATE";
    public static WorkflowDocumentType Registration => new(Type, "Phương thức thanh toán", PropertyModule.Code, PropertyPermissions.PaymentPlanApprove, []);
    public override string DocumentType => Type;
    protected override string Table => "prop.PaymentPlanTemplate";
    protected override string CodeColumn => "PlanCode";
    protected override string Entity => PaymentPlanService.Entity;
    protected override string Label => "Phương thức thanh toán";

    protected override async Task BeforeApproveAsync(long id, long legalEntityId, long projectId, DateOnly effectiveFrom, CancellationToken ct)
    {
        var (policyId, formulaCode) = await FirstAsync<(long? PenaltyPolicyId, string? PriceFormulaCode)>(
            "SELECT PenaltyPolicyId, PriceFormulaCode FROM prop.PaymentPlanTemplate WHERE Id = @id;", new { id });
        var day = clock.BusinessToday > effectiveFrom ? clock.BusinessToday : effectiveFrom;
        await PaymentPlanService.CheckPenaltyPolicyAsync(penalties, policyId, legalEntityId, projectId, day, ct);
        await PaymentPlanService.RequirePenaltyIfConfiguredAsync(rules, PaymentPlanService.Entity, id, policyId, legalEntityId, projectId, day, ct);   // BQ-186
        await PaymentPlanService.CheckPriceFormulaAsync(formulas, formulaCode, legalEntityId, projectId, day, true, ct);   // ADR-092
    }
}

/// <summary>Payment methods as quotations, contracts and the portal show them (ADR-089). Versions are immutable once submitted.</summary>
public sealed class PaymentMethodDirectory(IDbSession db, IPenaltyPolicyDirectory penalties) : RepositoryBase(db), IPaymentMethodDirectory
{
    public async Task<PaymentMethodSummary?> GetAsync(long paymentPlanTemplateId, CancellationToken ct = default)
    {
        var t = await FirstAsync<(long Id, string PlanCode, string PlanName, string PlanType, int VersionNo, string Status, long? PenaltyPolicyId,
            string? PriceFormulaCode)>("""
            SELECT Id, PlanCode, PlanName, PlanType, VersionNo, Status, PenaltyPolicyId, PriceFormulaCode FROM prop.PaymentPlanTemplate
            WHERE Id = @paymentPlanTemplateId AND IsDeleted = 0;
            """, new { paymentPlanTemplateId });
        if (t == default) return null;
        return new PaymentMethodSummary(t.Id, t.PlanCode, t.PlanName, t.PlanType, t.VersionNo, t.Status,
            await PaymentPlanService.PenaltyTermsAsync(penalties, t.PenaltyPolicyId, ct), t.PriceFormulaCode);
    }
}
