using LandBase.Modules.Project;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Authorization;
using LandBase.SharedKernel;
using D = LandBase.Modules.Property.Contracts.StatusDimensions;

namespace LandBase.UnitTests;

/// <summary>System layer of the property status configuration (10 §2–§5) and the project scope matching (05 §3.1).</summary>
public sealed class PropertyStatusTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly GuardContext ClosedGate = new("CLOSED", HasActivePrice: false, Today);

    private static PropertyState State(string category = "APARTMENT", int openDefects = 0, params (string Dim, string Status)[] overrides)
    {
        var s = new Dictionary<string, string>(PropertyStatusRules.Initial);
        foreach (var (dim, status) in overrides) s[dim] = status;
        return new PropertyState(1, 10, 100, 1000, category, "RESIDENTIAL_APARTMENT", s, 3, openDefects);
    }

    private static StatusChangeCommand Cmd(string dim, string to, string source = "prop", string trigger = TriggerKinds.Command, string? reason = "lý do") =>
        new(1, dim, to, source, trigger, Reason: reason);

    private static string Code(Action a) => Assert.ThrowsAny<AppException>(a).Code;

    [Fact]
    public void Catalogue_is_complete_and_consistent()
    {
        Assert.Equal(StatusDimensions.All.Order(), PropertyStatusRules.Codes.Keys.Order());
        Assert.Equal(StatusDimensions.All.Order(), PropertyStatusRules.Owners.Keys.Order());
        Assert.Equal(StatusDimensions.All.Order(), PropertyStatusRules.Columns.Keys.Order());
        foreach (var t in PropertyStatusRules.Transitions)
        {
            Assert.Contains(t.From, PropertyStatusRules.Codes[t.Dimension]);
            Assert.Contains(t.To, PropertyStatusRules.Codes[t.Dimension]);
            Assert.NotEqual(t.From, t.To);
            Assert.All(t.Sources, src => Assert.Contains(src, PropertyStatusRules.Owners[t.Dimension]));
        }
        foreach (var c in PropertyStatusRules.Constraints)
        {
            Assert.All(c.IfStatuses, x => Assert.Contains(x, PropertyStatusRules.Codes[c.IfDimension]));
            Assert.All(c.ThenAllowed, x => Assert.Contains(x, PropertyStatusRules.Codes[c.ThenDimension]));
        }
        // The initial vector satisfies every constraint.
        foreach (var c in PropertyStatusRules.Constraints)
            Assert.True(!c.IfStatuses.Contains(PropertyStatusRules.Initial[c.IfDimension]) || c.ThenAllowed.Contains(PropertyStatusRules.Initial[c.ThenDimension]), c.Code);
    }

    [Fact]
    public void Lock_and_unlock_need_an_available_property_and_a_reason()
    {
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(), Cmd(D.Sales, "LOCKED"))));
        var available = State(overrides: (D.Sales, "AVAILABLE"));
        var t = PropertyStatusRules.FindTransition(available, Cmd(D.Sales, "LOCKED"));
        Assert.Equal(PropertyPermissions.Lock, t.Permission);
        Assert.Equal("VALIDATION_ERROR", Code(() => PropertyStatusRules.CheckAfter(available, Cmd(D.Sales, "LOCKED", reason: null), t, ClosedGate)));
        Assert.Empty(PropertyStatusRules.CheckAfter(available, Cmd(D.Sales, "LOCKED"), t, ClosedGate));
        var locked = State(overrides: (D.Sales, "LOCKED"));
        Assert.Equal("AVAILABLE", PropertyStatusRules.FindTransition(locked, Cmd(D.Sales, "AVAILABLE")).To);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(overrides: (D.Sales, "AVAILABLE")), Cmd(D.Sales, "AVAILABLE"))));
    }

    [Fact]
    public void Release_fails_closed_without_open_sales_gate_and_active_price()
    {
        var ready = State(overrides: (D.Sales, "READY_FOR_SALE"));
        var t = PropertyStatusRules.FindTransition(ready, Cmd(D.Sales, "AVAILABLE"));
        Assert.Equal("SAL_SALES_GATE_CLOSED", Code(() => PropertyStatusRules.CheckAfter(ready, Cmd(D.Sales, "AVAILABLE"), t, ClosedGate)));
        Assert.Equal("PROP_PRICE_NOT_ACTIVE", Code(() => PropertyStatusRules.CheckAfter(ready, Cmd(D.Sales, "AVAILABLE"), t, new("HOLD", false, Today))));
        Assert.Empty(PropertyStatusRules.CheckAfter(ready, Cmd(D.Sales, "AVAILABLE"), t, new("HOLD", true, Today)));
        // NOT_RELEASED → READY_FOR_SALE only on the price-list event, not by command.
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(), Cmd(D.Sales, "READY_FOR_SALE"))));
        Assert.NotNull(PropertyStatusRules.FindTransition(State(), Cmd(D.Sales, "READY_FOR_SALE", trigger: TriggerKinds.Event)));
    }

    [Fact]
    public void Transaction_driven_sales_moves_belong_to_sal_and_check_the_gate_per_level()
    {
        var available = State(overrides: (D.Sales, "AVAILABLE"));
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(available, Cmd(D.Sales, "HOLD"))));
        var hold = PropertyStatusRules.FindTransition(available, Cmd(D.Sales, "HOLD", source: "sal"));
        Assert.Equal("SAL_SALES_GATE_CLOSED", Code(() => PropertyStatusRules.CheckAfter(available, Cmd(D.Sales, "HOLD", "sal"), hold, ClosedGate)));
        Assert.Empty(PropertyStatusRules.CheckAfter(available, Cmd(D.Sales, "HOLD", "sal"), hold, new("HOLD", false, Today)));
        var onHold = State(overrides: (D.Sales, "HOLD"));
        var booked = PropertyStatusRules.FindTransition(onHold, Cmd(D.Sales, "BOOKED", "sal"));
        Assert.Equal("SAL_SALES_GATE_CLOSED", Code(() => PropertyStatusRules.CheckAfter(onHold, Cmd(D.Sales, "BOOKED", "sal"), booked, new("HOLD", false, Today))));
        Assert.Equal("PROP_STATUS_NOT_OWNER", Code(() => PropertyStatusRules.FindTransition(available, Cmd(D.Payment, "ON_TRACK", "sal", TriggerKinds.Derived))));
    }

    [Fact]
    public void Rerelease_and_certificate_delivery_need_rules_that_are_not_configured()
    {
        var cancelled = State(overrides: (D.Sales, "CANCELLED"));
        var t = PropertyStatusRules.FindTransition(cancelled, Cmd(D.Sales, "NOT_RELEASED"));
        Assert.Equal("RULE_NOT_CONFIGURED", Code(() => PropertyStatusRules.CheckAfter(cancelled, Cmd(D.Sales, "NOT_RELEASED"), t, ClosedGate)));
        var issued = State(overrides: [(D.Sales, "CONTRACT_SIGNED"), (D.Legal, "CERTIFICATE_ISSUED")]);
        var d = PropertyStatusRules.FindTransition(issued, Cmd(D.Legal, "CERTIFICATE_DELIVERED", "lgl", TriggerKinds.Event));
        Assert.Equal("RULE_NOT_CONFIGURED", Code(() => PropertyStatusRules.CheckAfter(issued, Cmd(D.Legal, "CERTIFICATE_DELIVERED", "lgl", TriggerKinds.Event), d, ClosedGate)));
    }

    [Fact]
    public void Construction_moves_one_enabled_stage_forward_and_land_plots_skip_disabled_stages()
    {
        Assert.NotNull(PropertyStatusRules.FindTransition(State(), Cmd(D.Construction, "FOUNDATION")));
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(), Cmd(D.Construction, "STRUCTURE"))));
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED",
            Code(() => PropertyStatusRules.FindTransition(State(overrides: (D.Construction, "FINISHING")), Cmd(D.Construction, "STRUCTURE"))));
        Assert.Equal("PROP_STATUS_DISABLED", Code(() => PropertyStatusRules.FindTransition(State("LAND_PLOT"), Cmd(D.Construction, "FOUNDATION"))));
        Assert.NotNull(PropertyStatusRules.FindTransition(State("LAND_PLOT"), Cmd(D.Construction, "FINISHING")));
        var t = PropertyStatusRules.FindTransition(State(), Cmd(D.Construction, "FOUNDATION"));
        Assert.Equal(PropertyPermissions.StatusChange, t.Permission);
        Assert.True(t.RequiresReason);
        // Progress events of the construction module need no reason; the handover-readiness verdict comes from hdo only.
        Assert.False(PropertyStatusRules.FindTransition(State(), Cmd(D.Construction, "FOUNDATION", "prj", TriggerKinds.Event)).RequiresReason);
        var accepted = State(overrides: (D.Construction, "TECHNICALLY_ACCEPTED"));
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(accepted, Cmd(D.Construction, "HANDOVER_READY"))));
        Assert.NotNull(PropertyStatusRules.FindTransition(accepted, Cmd(D.Construction, "HANDOVER_READY", "hdo", TriggerKinds.Event)));
    }

    [Fact]
    public void Cross_dimension_constraints_block_inconsistent_vectors()
    {
        static string Conflict(PropertyState s, StatusChangeCommand c)
        {
            var t = PropertyStatusRules.FindTransition(s, c);
            var e = Assert.Throws<BusinessRuleException>(() => PropertyStatusRules.CheckAfter(s, c, t, new("CONTRACT", true, Today)));
            Assert.Equal("PROP_STATUS_CONFLICT", e.Code);
            return e.Details!["constraintCode"][0];
        }
        // C01 (unsold) and C02 (not yet signed): no handover planning.
        Assert.Equal("C01", Conflict(State(overrides: (D.Sales, "AVAILABLE")), Cmd(D.Handover, "PENDING_ELIGIBILITY", "hdo")));
        Assert.Equal("C02", Conflict(State(overrides: (D.Sales, "DEPOSITED")), Cmd(D.Handover, "PENDING_ELIGIBILITY", "hdo")));
        // C03: eligible overall requires technical readiness.
        Assert.Equal("C03", Conflict(State(overrides: [(D.Sales, "CONTRACT_SIGNED"), (D.Handover, "PENDING_ELIGIBILITY")]),
            Cmd(D.Handover, "ELIGIBLE", "hdo")));
        // C04: not handed over while liquidating.
        Assert.Equal("C04", Conflict(State(overrides: [(D.Sales, "LIQUIDATING"), (D.Handover, "MINUTES_DRAFTING"), (D.Construction, "HANDOVER_READY")]),
            Cmd(D.Handover, "HANDED_OVER", "hdo")));
        // C07/C01: no payment on an unsold/locked property.
        Assert.Equal("C01", Conflict(State(overrides: (D.Sales, "LOCKED")), Cmd(D.Payment, "ON_TRACK", "col", TriggerKinds.Derived)));
        // C01: a property with payments cannot be locked.
        Assert.Equal("C01", Conflict(State(overrides: [(D.Sales, "AVAILABLE"), (D.Payment, "ON_TRACK")]), Cmd(D.Sales, "LOCKED")));
        // C06: warranty only after handover.
        Assert.Equal("C06", Conflict(State(overrides: (D.Sales, "CONTRACT_SIGNED")), Cmd(D.Warranty, "UNDER_WARRANTY", "hdo")));

        // A consistent handover passes; C11 warns when no defect is open any more.
        var ready = State(overrides: [(D.Sales, "CONTRACT_SIGNED"), (D.Handover, "MINUTES_DRAFTING"), (D.Construction, "HANDOVER_READY")]);
        var cmd = Cmd(D.Handover, "HANDED_OVER_WITH_DEFECTS", "hdo");
        var warnings = PropertyStatusRules.CheckAfter(ready, cmd, PropertyStatusRules.FindTransition(ready, cmd), ClosedGate);
        Assert.Equal("C11", Assert.Single(warnings).ConstraintCode);
    }

    [Fact]
    public void Unknown_dimension_or_code_is_a_validation_error()
    {
        Assert.Equal("VALIDATION_ERROR", Code(() => PropertyStatusRules.FindTransition(State(), Cmd("PRICE", "X"))));
        Assert.Equal("VALIDATION_ERROR", Code(() => PropertyStatusRules.FindTransition(State(), Cmd(D.Sales, "SOLD"))));
    }

    [Fact]
    public void Correlation_guid_is_stable_for_a_request()
    {
        var g = Guid.NewGuid();
        Assert.Equal(g, PropertyStatusService.CorrelationGuid(g.ToString()));
        Assert.Equal(PropertyStatusService.CorrelationGuid("0HNQ:00000001"), PropertyStatusService.CorrelationGuid("0HNQ:00000001"));
        Assert.NotEqual(PropertyStatusService.CorrelationGuid("a"), PropertyStatusService.CorrelationGuid("b"));
    }

    [Fact]
    public void Project_scope_matching_is_AND_within_an_assignment_and_fails_closed_on_unanchored_dimensions()
    {
        var p = new ProjectAccessResolver.ProjectAnchor(101, 10, ProjectDirectorUserId: null);
        var assigned = new HashSet<long> { 101 };
        Assert.True(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"all":true}"""), p, new HashSet<long>()));
        Assert.True(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"legalEntityIds":[10]}"""), p, new HashSet<long>()));
        Assert.False(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"legalEntityIds":[11]}"""), p, new HashSet<long>()));
        Assert.True(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"legalEntityIds":[10],"projectIds":[101]}"""), p, new HashSet<long>()));
        Assert.False(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"legalEntityIds":[10],"projectIds":[102]}"""), p, new HashSet<long>()));
        Assert.True(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"assignedProjects":true}"""), p, assigned));
        Assert.False(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"assignedProjects":true}"""), p, new HashSet<long>()));
        Assert.False(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"projectIds":[101],"own":true}"""), p, assigned));
        Assert.False(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"subdivisionIds":[5]}"""), p, assigned));
        Assert.False(ProjectAccessResolver.Matches(ScopeDocument.Parse("""{"v":1,"projectIds":[101],"salesChannels":["DIRECT"]}"""), p, assigned));
    }

    [Fact]
    public void Subdivision_tree_and_cycle_detection()
    {
        var parents = new Dictionary<long, long?> { [1] = null, [2] = 1, [3] = 2, [4] = null };
        Assert.True(ProjectService.CreatesCycle(parents, self: 1, newParent: 3));
        Assert.True(ProjectService.CreatesCycle(parents, self: 2, newParent: 2));
        Assert.False(ProjectService.CreatesCycle(parents, self: 3, newParent: 4));
        Assert.False(ProjectService.CreatesCycle(parents, self: 4, newParent: 3));

        static SubdivisionDto S(long id, long? parent, string code, int sort = 0) =>
            new(id, 1, null, parent, code, code, "ZONE", null, null, null, sort, "CLOSED", null, "ACTIVE", "");
        var tree = ProjectService.BuildTree([S(1, null, "B"), S(2, null, "A"), S(3, 1, "B1"), S(4, 3, "B1a")]);
        Assert.Equal(["A", "B"], tree.Select(t => t.SubdivisionCode));
        Assert.Equal("B1a", tree[1].Children![0].Children![0].SubdivisionCode);
    }

    [Fact]
    public void Sales_gate_levels_are_ordered()
    {
        Assert.True(SalesGate.AtLeast("DEPOSIT", "HOLD"));
        Assert.False(SalesGate.AtLeast("HOLD", "DEPOSIT"));
        Assert.False(SalesGate.AtLeast("BOGUS", "HOLD"));
        Assert.True(ProjectAccess.None.IsEmpty);
    }
}
