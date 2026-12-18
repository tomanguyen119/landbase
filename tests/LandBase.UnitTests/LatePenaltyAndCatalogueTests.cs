using LandBase.Modules.Collection;
using LandBase.Modules.Crm;
using LandBase.Modules.CustomerService;
using LandBase.Platform.Abstractions;

namespace LandBase.UnitTests;

/// <summary>ADR-082: deterministic daily accrual of late-payment penalties (no legal rate assumed) and the catalogue registration rules.</summary>
public sealed class LatePenaltyAndCatalogueTests
{
    private static readonly DateOnly Due = new(2026, 1, 10);
    private static PenaltyTerms Terms(string rateType = "PCT_PER_DAY", decimal? rate = 0.05m, decimal? fixedAmount = null, int grace = 0,
        string start = "AFTER_DUE", string cap = "NONE", decimal? capPct = null) => new(rateType, rate, fixedAmount, grace, start, cap, capPct);

    [Fact]
    public void Percent_per_day_accrues_on_the_overdue_principal_for_each_day_after_the_due_date()
    {
        var a = PenaltyCalculator.Accrue(Terms(), Due, 100_000_000m, [], Due.AddDays(10));
        Assert.Equal((Due.AddDays(1), 10), (a.AccrualStart, a.Days));
        Assert.Equal(500_000m, a.Uncapped);                // 100,000,000 × 0.05 % × 10 days
        Assert.Single(a.Segments);
        Assert.Equal(100_000_000m, a.OverdueAtEnd);
    }

    [Fact]
    public void Percent_per_year_uses_actual_days_over_365_and_fixed_amount_counts_days_with_a_balance()
    {
        var year = PenaltyCalculator.Accrue(Terms("PCT_PER_YEAR_ACT365", 18m), Due, 365_000_000m, [], Due.AddDays(30));
        Assert.Equal(5_400_000m, year.Uncapped);           // 365,000,000 × 18 % / 365 × 30
        var fix = PenaltyCalculator.Accrue(Terms("FIXED_PER_DAY", null, 200_000m), Due, 50_000_000m, [new(Due.AddDays(7), 50_000_000m)], Due.AddDays(30));
        Assert.Equal((6, 1_200_000m), (fix.Days, fix.Uncapped));   // days 1..6 – paid in full on day 7 stops the accrual that day
    }

    [Fact]
    public void Grace_period_paid_in_time_means_no_penalty_and_the_start_rule_decides_whether_grace_days_count()
    {
        // Paid within the grace: nothing, whatever the start rule.
        Assert.Null(PenaltyCalculator.Accrue(Terms(grace: 5), Due, 10_000_000m, [new(Due.AddDays(4), 10_000_000m)], Due.AddDays(20)).AccrualStart);
        // Still inside the grace on the calculation date: nothing yet.
        Assert.Equal(0m, PenaltyCalculator.Accrue(Terms(grace: 5), Due, 10_000_000m, [], Due.AddDays(5)).Uncapped);
        // Unpaid after the grace: AFTER_DUE counts from the day after the due date, AFTER_GRACE from the day after the grace end.
        var afterDue = PenaltyCalculator.Accrue(Terms(grace: 5), Due, 10_000_000m, [], Due.AddDays(10));
        var afterGrace = PenaltyCalculator.Accrue(Terms(grace: 5, start: "AFTER_GRACE"), Due, 10_000_000m, [], Due.AddDays(10));
        Assert.Equal((10, 50_000m), (afterDue.Days, afterDue.Uncapped));
        Assert.Equal((5, 25_000m), (afterGrace.Days, afterGrace.Uncapped));
    }

    [Fact]
    public void Partial_payments_reduce_the_daily_basis_from_the_day_they_are_received()
    {
        var a = PenaltyCalculator.Accrue(Terms(rate: 0.1m), Due, 100_000_000m,
            [new(Due.AddDays(5), 40_000_000m), new(Due.AddDays(8), 10_000_000m), new(Due.AddDays(8), 20_000_000m)], Due.AddDays(12));
        // days 1–4 on 100m (4 × 100,000), days 5–7 on 60m (3 × 60,000), days 8–12 on 30m (5 × 30,000)
        Assert.Equal(400_000m + 180_000m + 150_000m, a.Uncapped);
        Assert.Equal([100_000_000m, 60_000_000m, 30_000_000m], a.Segments.Select(s => s.Balance).ToArray());
        Assert.Equal([4, 3, 5], a.Segments.Select(s => s.Days).ToArray());
        Assert.Equal((100_000_000m, 30_000_000m), (a.MaxOverdue, a.OverdueAtEnd));
        // A reversal (negative) on a later day raises the basis again – also when the money had come in before the due date.
        var r = PenaltyCalculator.Accrue(Terms(rate: 0.1m), Due, 10_000_000m, [new(Due.AddDays(1), 10_000_000m), new(Due.AddDays(2), -10_000_000m)], Due.AddDays(3));
        Assert.Equal((2, 20_000m), (r.Days, r.Uncapped));
        var early = PenaltyCalculator.Accrue(Terms(rate: 0.1m, grace: 1), Due, 10_000_000m,
            [new(Due.AddDays(-3), 10_000_000m), new(Due.AddDays(4), -10_000_000m)], Due.AddDays(5));
        Assert.Equal((2, 20_000m), (early.Days, early.Uncapped));   // grace day 1 never counts; days 4 and 5 do
    }

    [Fact]
    public void Caps_are_a_percentage_of_the_overdue_amount_or_of_the_contract_value_rounded_down()
    {
        var t = Terms(cap: "PCT_OF_OVERDUE", capPct: 8m);
        Assert.Equal(800_000m, PenaltyCalculator.Cap(t, 10_000_000m, null));
        Assert.Equal(12_345m, PenaltyCalculator.Cap(Terms(cap: "PCT_OF_CONTRACT_VALUE", capPct: 1m), 0m, 1_234_599m));
        Assert.Null(PenaltyCalculator.Cap(Terms(cap: "PCT_OF_CONTRACT_VALUE", capPct: 1m), 0m, null));   // no contract ⇒ the caller refuses to charge
        Assert.Null(PenaltyCalculator.Cap(Terms(), 1m, 1m));
        Assert.Equal(1m, PenaltyCalculator.RoundDown(1.9999m));
        // The same inputs always give the same result (deterministic).
        var x = PenaltyCalculator.Accrue(Terms("PCT_PER_YEAR_ACT365", 10m), Due, 123_456_789m, [new(Due.AddDays(3), 1_000m)], Due.AddDays(40));
        var y = PenaltyCalculator.Accrue(Terms("PCT_PER_YEAR_ACT365", 10m), Due, 123_456_789m, [new(Due.AddDays(3), 1_000m)], Due.AddDays(40));
        Assert.Equal(x.Uncapped, y.Uncapped);
    }

    [Fact]
    public void Catalogue_types_are_registered_once_with_valid_codes_and_known_parents()
    {
        var registry = new ModuleRegistry();
        foreach (var c in CrmModule.Catalogues()) registry.AddCatalogueType(c);
        Assert.Throws<InvalidOperationException>(() => registry.AddCatalogueType(CrmModule.Catalogues().First()));
        Assert.Throws<InvalidOperationException>(() => registry.AddCatalogueType(new("bad code", "M08", "x", "x", true, false, false, [])));
        Assert.Throws<InvalidOperationException>(() => registry.AddCatalogueType(new("X_CHILD", "M08", "x", "x", true, false, false,
            [new("A", "A", 1), new("B", "B", 2, ParentCode: "A")])));   // children not allowed
        Assert.Throws<InvalidOperationException>(() => registry.AddCatalogueType(new("X_DUP", "M08", "x", "x", true, false, false,
            [new("A", "A", 1), new("A", "A", 2)])));
        var lead = registry.CatalogueTypes.Single(t => t.TypeCode == "CRM_LEAD_SOURCE");
        Assert.Equal(12, lead.Seeds.Count);   // the values the enum had: existing rows stay valid
        Assert.All(TicketService.Categories, c => Assert.True(CatalogueTypeDefinition.IsValidCode(c)));
    }
}
