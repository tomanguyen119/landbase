using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Workflow;

namespace LandBase.UnitTests;

public sealed class WorkflowRegistrationTests
{
    private static ModuleRegistry Registry()
    {
        var r = new ModuleRegistry();
        foreach (var p in PlatformPermissions.All()) r.AddPermission(p);
        return r;
    }

    [Fact]
    public void A_document_type_must_be_approved_through_a_human_only_critical_permission()
    {
        var r = Registry();
        Assert.Throws<InvalidOperationException>(() => r.AddWorkflowDocumentType(new("X_DOC", "x", "PL", "core.rule.manage", [])));   // not human-only
        Assert.Throws<InvalidOperationException>(() => r.AddWorkflowDocumentType(new("X_DOC", "x", "PL", "core.nothing.approve", []))); // unknown
        Assert.Throws<InvalidOperationException>(() => r.AddWorkflowDocumentType(new("x-doc", "x", "PL", "core.rule.approve", [])));    // bad code
        r.AddWorkflowDocumentType(new("X_DOC", "x", "PL", "core.rule.approve", []));
        Assert.Throws<InvalidOperationException>(() => r.AddWorkflowDocumentType(new("X_DOC", "x", "PL", "core.rule.approve", [])));    // twice
    }

    [Fact] // ADR-129
    public void Rights_administration_and_security_types_can_never_be_self_approved()
    {
        Assert.False(RoleAssignmentWorkflowHandler.Registration.SelfApprovalPossible);
        Assert.False(LandBase.Platform.AI.DataPolicyWorkflowHandler.Registration.SelfApprovalPossible);
        // whatever a registration says, the platform's own list wins
        Assert.False(new WorkflowDocumentType("BUSINESS_RULE", "x", "PL", "core.rule.approve", []).SelfApprovalPossible);
        Assert.False(new WorkflowDocumentType("ROLE_ASSIGNMENT", "x", "PL", "core.role.assignment.approve", []).SelfApprovalPossible);
        Assert.True(new WorkflowDocumentType("PRICE_LIST", "x", "M04", "prop.pricelist.approve", []).SelfApprovalPossible);
        Assert.False(new WorkflowDocumentType("X_DOC", "x", "PL", "core.rule.approve", [], SelfApprovalForbidden: true).SelfApprovalPossible);
    }

    [Theory] // ADR-129: the module check – forbidden unless the workflow allows it; then the result marks the self-approval
    [InlineData(7L, false, false, false)]   // another approver
    [InlineData(7L, true, false, false)]
    [InlineData(5L, true, false, true)]     // the maker, allowed
    [InlineData(9L, true, false, true)]     // the subject (second person given), allowed
    [InlineData(5L, false, true, false)]    // the maker, not allowed
    [InlineData(9L, false, true, false)]
    public void Module_self_approval_check(long actor, bool allowed, bool throws, bool self)
    {
        var o = new WorkflowOutcome(1, "PRICE_LIST", 2, "APPROVED", 5, actor, null, allowed);
        if (throws)
        {
            var ex = Assert.Throws<LandBase.SharedKernel.BusinessRuleException>(() => WorkflowSelfApproval.Check(o, "msg", 5L, null, 9L));
            Assert.Equal("WF_SELF_APPROVAL", ex.Code);
            Assert.Equal("SELF_APPROVAL_FORBIDDEN",
                Assert.Throws<LandBase.SharedKernel.BusinessRuleException>(() => WorkflowSelfApproval.Check(o, "SELF_APPROVAL_FORBIDDEN", "msg", 5L, 9L)).Code);
        }
        else Assert.Equal(self, WorkflowSelfApproval.Check(o, "msg", 5L, null, 9L));
    }

    [Fact]
    public void An_outcome_does_not_allow_self_approval_unless_told() =>
        Assert.False(new WorkflowOutcome(1, "X", 2, "APPROVED", 5, 5, null).SelfApprovalAllowed);

    private sealed class Handler(string type) : IWorkflowDocumentHandler
    {
        public string DocumentType => type;
        public Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct) => Task.CompletedTask;
        public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => Task.CompletedTask;
        public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => Task.CompletedTask;
        public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public void Every_document_type_needs_exactly_one_handler()
    {
        var r = Registry();
        r.AddWorkflowDocumentType(RoleAssignmentWorkflowHandler.Registration);
        Assert.Throws<InvalidOperationException>(() => WorkflowServiceCollectionExtensions.EnsureWorkflowHandlers(r, []));
        Assert.Throws<InvalidOperationException>(() => WorkflowServiceCollectionExtensions.EnsureWorkflowHandlers(r,
            [new Handler("ROLE_ASSIGNMENT"), new Handler("ROLE_ASSIGNMENT")]));
        Assert.Throws<InvalidOperationException>(() => WorkflowServiceCollectionExtensions.EnsureWorkflowHandlers(r,
            [new Handler("ROLE_ASSIGNMENT"), new Handler("ORPHAN")]));
        WorkflowServiceCollectionExtensions.EnsureWorkflowHandlers(r, [new Handler("ROLE_ASSIGNMENT")]);
    }

    [Theory] // which assignment scopes make someone an approver for a whole legal entity (null = every legal entity)
    [InlineData("""{ "v": 1, "all": true }""", 10L, true)]
    [InlineData("""{ "v": 1, "all": true }""", null, true)]
    [InlineData("""{ "v": 1, "legalEntityIds": [10, 11] }""", 10L, true)]
    [InlineData("""{ "v": 1, "legalEntityIds": [10, 11] }""", 12L, false)]
    [InlineData("""{ "v": 1, "legalEntityIds": [10] }""", null, false)]
    [InlineData("""{ "v": 1, "legalEntityIds": [10], "projectIds": [5] }""", 10L, false)]
    [InlineData("""{ "v": 1, "legalEntityIds": [10], "own": true }""", 10L, false)]
    [InlineData("""{ "v": 1, "projectIds": [5] }""", 10L, false)]
    public void Only_unrestricted_scopes_cover_a_legal_entity(string json, long? legalEntityId, bool covers) =>
        Assert.Equal(covers, ScopeDocument.Parse(json).CoversWholeLegalEntity(legalEntityId));

    [Fact]
    public void Tenant_administrators_approve_role_assignments_but_never_business_documents()
    {
        Assert.Contains(PlatformPermissions.RoleAssignmentApprove, PlatformPermissions.TenantAdminImplicit);
        Assert.DoesNotContain(PlatformPermissions.RuleApprove, PlatformPermissions.TenantAdminImplicit);
        Assert.True(PlatformPermissions.All().Single(p => p.Code == PlatformPermissions.RoleAssignmentApprove).HumanOnly);
    }
}
