using LandBase.Modules.Property;
using LandBase.Modules.Property.Contracts;
using LandBase.SharedKernel;
using D = LandBase.Modules.Property.Contracts.StatusDimensions;

namespace LandBase.UnitTests;

/// <summary>Audit A03 (ADR-114): the SUSPENDED sales status and the inventory invariants of the status rules (pure, no database).</summary>
public sealed class AuditInventoryRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    private static PropertyState State(string sales) =>
        new(1, 10, 100, 1000, "APARTMENT", "RESIDENTIAL_APARTMENT", new Dictionary<string, string>(PropertyStatusRules.Initial) { [D.Sales] = sales }, 1, 0);

    private static StatusChangeCommand Cmd(string to, string source = "prop", string trigger = TriggerKinds.Command, string? reason = "lý do") =>
        new(1, D.Sales, to, source, trigger, Reason: reason);

    private static string Code(Action a) => Assert.ThrowsAny<AppException>(a).Code;

    [Theory]
    [InlineData("NOT_RELEASED")]
    [InlineData("READY_FOR_SALE")]
    [InlineData("AVAILABLE")]
    [InlineData("LOCKED")]
    public void Only_unsold_units_can_be_suspended_with_the_suspend_permission_and_a_reason(string from)
    {
        var t = PropertyStatusRules.FindTransition(State(from), Cmd("SUSPENDED"));
        Assert.Equal(PropertyPermissions.Suspend, t.Permission);
        Assert.True(t.RequiresReason);
        Assert.Equal("VALIDATION_ERROR", Code(() => PropertyStatusRules.CheckAfter(State(from), Cmd("SUSPENDED", reason: null), t, new("CLOSED", false, Today))));
        Assert.Empty(PropertyStatusRules.CheckAfter(State(from), Cmd("SUSPENDED"), t, new("CLOSED", false, Today)));
    }

    [Theory]
    [InlineData("HOLD")]
    [InlineData("BOOKED")]
    [InlineData("DEPOSITED")]
    [InlineData("CONTRACT_SIGNED")]
    [InlineData("LIQUIDATING")]
    public void A_unit_in_a_transaction_is_not_suspended_or_locked(string from)
    {
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(from), Cmd("SUSPENDED"))));
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(from), Cmd("LOCKED"))));
    }

    [Fact]
    public void A_cancelled_unit_is_not_suspended_and_leaves_only_by_the_rerelease_policy()
    {
        var s = State("CANCELLED");
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(s, Cmd("SUSPENDED"))));
        foreach (var to in new[] { "LOCKED", "AVAILABLE", "NOT_RELEASED" })
        {
            var t = PropertyStatusRules.FindTransition(s, Cmd(to));
            Assert.Equal(PropertyPermissions.Rerelease, t.Permission);
            // Fails closed until PROP_RERELEASE_POLICY exists (BQ-57/BQ-78).
            Assert.Equal("RULE_NOT_CONFIGURED", Code(() => PropertyStatusRules.CheckAfter(s, Cmd(to), t, new("CONTRACT", true, Today))));
        }
    }

    [Fact]
    public void A_suspended_unit_is_never_opened_for_sale_or_held_directly()
    {
        var s = State("SUSPENDED");
        foreach (var to in new[] { "AVAILABLE", "LOCKED", "CANCELLED" })
            Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(s, Cmd(to))));
        foreach (var to in new[] { "HOLD", "BOOKED", "AVAILABLE" })
            Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(s, Cmd(to, source: "sal"))));
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(s, Cmd("AVAILABLE", "sal", TriggerKinds.Job))));
        // Resume: READY_FOR_SALE only with an active price, NOT_RELEASED always; both need a reason.
        var ready = PropertyStatusRules.FindTransition(s, Cmd("READY_FOR_SALE"));
        Assert.Equal("PROP_PRICE_NOT_ACTIVE", Code(() => PropertyStatusRules.CheckAfter(s, Cmd("READY_FOR_SALE"), ready, new("CONTRACT", false, Today))));
        Assert.Empty(PropertyStatusRules.CheckAfter(s, Cmd("READY_FOR_SALE"), ready, new("CLOSED", true, Today)));
        var back = PropertyStatusRules.FindTransition(s, Cmd("NOT_RELEASED"));
        Assert.Equal("VALIDATION_ERROR", Code(() => PropertyStatusRules.CheckAfter(s, Cmd("NOT_RELEASED", reason: null), back, new("CLOSED", false, Today))));
    }

    [Fact]
    public void Unlocking_passes_the_same_guard_as_release_LD015()
    {
        // LD-015 / CR-04 (A03-L2): every way into AVAILABLE from M06 checks gate ≥ HOLD and an active price.
        var locked = State("LOCKED");
        var unlock = PropertyStatusRules.FindTransition(locked, Cmd("AVAILABLE"));
        var release = PropertyStatusRules.FindTransition(State("READY_FOR_SALE"), Cmd("AVAILABLE"));
        Assert.Equal(release.Guards, unlock.Guards);
        Assert.Equal("SAL_SALES_GATE_CLOSED", Code(() => PropertyStatusRules.CheckAfter(locked, Cmd("AVAILABLE"), unlock, new("CLOSED", true, Today))));
        Assert.Equal("PROP_PRICE_NOT_ACTIVE", Code(() => PropertyStatusRules.CheckAfter(locked, Cmd("AVAILABLE"), unlock, new("HOLD", false, Today))));
        Assert.Equal("VALIDATION_ERROR", Code(() => PropertyStatusRules.CheckAfter(locked, Cmd("AVAILABLE", reason: null), unlock, new("HOLD", true, Today))));
        Assert.Empty(PropertyStatusRules.CheckAfter(locked, Cmd("AVAILABLE"), unlock, new("HOLD", true, Today)));
        // SUSPENDED has no direct way into AVAILABLE: it resumes to READY_FOR_SALE and the release command applies the guard.
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State("SUSPENDED"), Cmd("AVAILABLE"))));
        Assert.All(PropertyStatusRules.Transitions.Where(t => t.Dimension == D.Sales && t.To == "AVAILABLE" && t.Sources.Contains("prop")),
            t => Assert.Contains(PropertyStatusRules.GuardHasActivePrice, t.Guards ?? []));
    }

    [Fact]
    public void Suspended_is_unsold_for_the_cross_dimension_constraints()
    {
        Assert.Contains("SUSPENDED", PropertyStatusRules.Unsold);
        var s = new PropertyState(1, 10, 100, 1000, "APARTMENT", "RESIDENTIAL_APARTMENT",
            new Dictionary<string, string>(PropertyStatusRules.Initial) { [D.Sales] = "AVAILABLE", [D.Payment] = "ON_TRACK" }, 1, 0);
        var t = PropertyStatusRules.FindTransition(s, Cmd("SUSPENDED"));
        Assert.Equal("PROP_STATUS_CONFLICT", Code(() => PropertyStatusRules.CheckAfter(s, Cmd("SUSPENDED"), t, new("CLOSED", false, Today))));
    }

    [Fact]
    public void Transaction_moves_stay_with_the_sales_module_and_manual_commands_cannot_fake_them()
    {
        foreach (var (from, to) in new[] { ("AVAILABLE", "HOLD"), ("HOLD", "BOOKED"), ("BOOKED", "DEPOSITED"), ("DEPOSITED", "CONTRACT_SIGNED"),
                     ("HOLD", "AVAILABLE"), ("DEPOSITED", "CANCELLED") })
        {
            Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(from), Cmd(to))));
            Assert.NotNull(PropertyStatusRules.FindTransition(State(from), Cmd(to, source: "sal")));
        }
        // The sales module cannot open, lock or suspend inventory.
        foreach (var (from, to) in new[] { ("READY_FOR_SALE", "AVAILABLE"), ("AVAILABLE", "LOCKED"), ("AVAILABLE", "SUSPENDED") })
            Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", Code(() => PropertyStatusRules.FindTransition(State(from), Cmd(to, source: "sal"))));
    }
}
