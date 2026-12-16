using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.SharedKernel;
using static LandBase.Platform.Authorization.PermissionChecker;

namespace LandBase.UnitTests;

public sealed class ScopeDocumentTests
{
    [Theory] // 05 §3.2 examples
    [InlineData("""{ "v": 1, "all": true }""")]
    [InlineData("""{ "v": 1, "legalEntityIds": [10] }""")]
    [InlineData("""{ "v": 1, "legalEntityIds": [10], "projectIds": [101, 102] }""")]
    [InlineData("""{ "v": 1, "projectIds": [101], "departmentIds": [7] }""")]
    [InlineData("""{ "v": 1, "projectIds": [101], "own": true, "salesChannels": ["DIRECT"] }""")]
    [InlineData("""{ "v": 1, "subdivisionIds": [3001], "salesChannels": ["AGENCY"], "agencyPartnerIds": [501, 502] }""")]
    [InlineData("""{ "v": 1, "assignedProjects": true }""")]
    public void Documented_examples_are_valid(string json) => ScopeDocument.Parse(json);

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "v": 1 }""")]
    [InlineData("""{ "legalEntityIds": [1] }""")]
    [InlineData("""{ "v": 2, "legalEntityIds": [1] }""")]
    [InlineData("""{ "v": 1, "all": true, "projectIds": [1] }""")]
    [InlineData("""{ "v": 1, "all": false }""")]
    [InlineData("""{ "v": 1, "own": false }""")]
    [InlineData("""{ "v": 1, "projectIds": [] }""")]
    [InlineData("""{ "v": 1, "projectIds": [0] }""")]
    [InlineData("""{ "v": 1, "projectIds": [1, 1] }""")]
    [InlineData("""{ "v": 1, "projectIds": ["1"] }""")]
    [InlineData("""{ "v": 1, "salesChannels": ["ONLINE"] }""")]
    [InlineData("""{ "v": 1, "tenant": true }""")]
    [InlineData("""[1]""")]
    [InlineData("""not json""")]
    public void Invalid_scopes_are_refused(string json) => Assert.Throws<ValidationException>(() => ScopeDocument.Parse(json));

    [Fact]
    public void Single_ids_feed_the_indexed_columns()
    {
        var s = ScopeDocument.Parse("""{ "v": 1, "legalEntityIds": [10], "projectIds": [101, 102] }""");
        Assert.Equal(10, s.SingleLegalEntityId);
        Assert.Null(s.SingleProjectId);
    }
}

public sealed class LegalEntityContextTests
{
    private static readonly UserLegalEntity[] Two = [new(10, true), new(11, false)];

    [Fact]
    public void No_header_uses_the_default_legal_entity() => Assert.Equal([10], LegalEntityContext.Resolve(null, false, Two, () => false));

    [Fact]
    public void A_single_membership_is_the_default() => Assert.Equal([11], LegalEntityContext.Resolve("", false, [new(11, false)], () => false));

    [Fact]
    public void Several_memberships_without_default_require_a_choice_for_writes()
    {
        UserLegalEntity[] noDefault = [new(10, false), new(11, false)];
        Assert.Throws<LegalEntityRequiredException>(() => LegalEntityContext.Resolve(null, false, noDefault, () => true));
        Assert.Empty(LegalEntityContext.Resolve(null, true, noDefault, () => true)); // reads: nothing rather than everything
    }

    [Fact]
    public void A_header_outside_the_memberships_is_forbidden() =>
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", Assert.Throws<AccessDeniedException>(() => LegalEntityContext.Resolve("12", true, Two, () => true)).Code);

    [Fact]
    public void All_is_read_only_and_needs_group_view()
    {
        Assert.Equal([10, 11], LegalEntityContext.Resolve("ALL", true, Two, () => true));
        Assert.Throws<AccessDeniedException>(() => LegalEntityContext.Resolve("ALL", true, Two, () => false));
        Assert.Throws<LegalEntityRequiredException>(() => LegalEntityContext.Resolve("all", false, Two, () => true));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("10,11")]
    public void Malformed_headers_are_rejected(string header) =>
        Assert.Throws<ValidationException>(() => LegalEntityContext.Resolve(header, true, Two, () => true));
}

public sealed class PermissionDecisionTests
{
    private static readonly DateTime Now = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly PermissionDefinition View = new("core.rule.view", "PL", "x");
    private static readonly PermissionDefinition Approve = new("core.rule.approve", "PL", "x", PermissionRisk.Critical, true, HumanOnly: true);
    private static readonly PermissionDefinition Manage = new("core.rule.manage", "PL", "x");
    private static readonly PermissionDefinition Portal = new("cs.portal.view", "CS", "x", AllowedUserTypes: "CUSTOMER");

    [Fact]
    public void Unknown_permission_is_denied() => Assert.Equal(Decision.Denied, Evaluate(null, "INTERNAL", true, true, null, Now));

    [Fact]
    public void A_grant_is_required() =>
        Assert.Equal((Decision.Denied, Decision.Allowed), (Evaluate(View, "INTERNAL", false, false, null, Now), Evaluate(View, "INTERNAL", false, true, null, Now)));

    [Fact]
    public void User_type_gate_applies_even_with_a_grant()
    {
        Assert.Equal(Decision.Denied, Evaluate(View, "CUSTOMER", false, true, null, Now));
        Assert.Equal(Decision.Denied, Evaluate(Portal, "INTERNAL", false, true, null, Now));
        Assert.Equal(Decision.Allowed, Evaluate(Portal, "CUSTOMER", false, true, null, Now));
    }

    [Fact]
    public void Step_up_must_be_fresh()
    {
        Assert.Equal(Decision.StepUpRequired, Evaluate(Approve, "INTERNAL", false, true, null, Now));
        Assert.Equal(Decision.StepUpRequired, Evaluate(Approve, "INTERNAL", false, true, Now.AddSeconds(-1), Now));
        Assert.Equal(Decision.Allowed, Evaluate(Approve, "INTERNAL", false, true, Now.AddMinutes(1), Now));
    }

    [Fact]
    public void Ai_and_system_identities_never_hold_human_only_permissions() =>
        Assert.Equal(Decision.Denied, Evaluate(Approve, "SYSTEM", false, true, Now.AddMinutes(1), Now));

    [Fact]
    public void Tenant_admin_is_not_a_business_approver()
    {
        Assert.Equal(Decision.Allowed, Evaluate(View, "INTERNAL", true, false, null, Now));
        Assert.Equal(Decision.Denied, Evaluate(Manage, "INTERNAL", true, false, null, Now));
        Assert.Equal(Decision.Denied, Evaluate(Approve, "INTERNAL", true, false, Now.AddMinutes(1), Now));
    }

    [Fact]
    public void The_catalogue_refuses_bad_codes_and_machine_approvals()
    {
        var r = new ModuleRegistry();
        Assert.Throws<InvalidOperationException>(() => r.AddPermission(new("Core.Rule.View", "PL", "x")));
        Assert.Throws<InvalidOperationException>(() => r.AddPermission(new("core.rule", "PL", "x")));
        Assert.Throws<InvalidOperationException>(() => r.AddPermission(new("sal.quotation.approve", "SAL", "x")));
        foreach (var p in PlatformPermissions.All()) r.AddPermission(p);
        Assert.Throws<InvalidOperationException>(() => r.AddPermission(View));
        Assert.All(PlatformPermissions.TenantAdminImplicit, code => Assert.Contains(r.Permissions, p => p.Code == code));
    }
}
