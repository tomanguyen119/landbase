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
