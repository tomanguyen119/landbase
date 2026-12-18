using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Handover;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>M21 eligibility (ADR-022): the HDO_FINANCIAL_CONDITIONS value is read strictly and the evaluation asks for exactly what it says –
/// never "100 % paid" by default; a missing rule is INCOMPLETE, not PASS.</summary>
public sealed class HandoverEligibilityTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    private static CollectionInstallmentInfo I(long id, short seq, string component, string trigger, int? dueInDays, decimal due, decimal paid,
        string status = "DUE", decimal waived = 0) =>
        new(id, seq, $"Đợt {seq}", component, trigger, dueInDays is { } d ? Today.AddDays(d) : null, due, paid, waived, status);

    private static readonly IReadOnlyList<CollectionInstallmentInfo> Schedule =
    [
        I(1, 0, "DEPOSIT", "ON_DEPOSIT", -30, 300, 300, "PAID"),
        I(2, 1, "PRINCIPAL", "ON_SIGNING", -10, 1000, 600, "PARTIALLY_PAID"),
        I(3, 2, "PRINCIPAL", "DAYS_AFTER_SIGNING", 20, 1500, 0, "NOT_DUE"),
        I(4, 3, "PRINCIPAL", "ON_HANDOVER", null, 2000, 0, "NOT_DUE"),
        I(5, 4, "MAINTENANCE_FEE", "ON_HANDOVER", null, 80, 0, "NOT_DUE"),
        I(6, 5, "OTHER", "MANUAL", -5, 50, 0, "CANCELLED"),
    ];

    private static FinancialConditions Rule(bool due = true, string[]? components = null, string[]? triggers = null, decimal tolerance = 0) =>
        new(FinancialConditions.ContractSchedule, due, FinancialConditions.CheckDate, components ?? [], triggers ?? [], tolerance);

    [Fact]
    public void Rule_value_parses_and_refuses_what_is_not_supported()
    {
        var r = FinancialConditions.Parse("""
            {"basis":"CONTRACT_SCHEDULE","requireDueInstallmentsPaid":true,"asOf":"PLANNED_HANDOVER_DATE","requiredComponents":["MAINTENANCE_FEE"],
             "requiredTriggerTypes":["ON_HANDOVER"],"toleranceAmount":100000}
            """);
        Assert.Equal((true, "PLANNED_HANDOVER_DATE", 100_000m), (r.RequireDueInstallmentsPaid, r.AsOf, r.ToleranceAmount));
        Assert.Equal(["MAINTENANCE_FEE"], r.RequiredComponents);
        Assert.Equal(["ON_HANDOVER"], r.RequiredTriggerTypes);
        foreach (var bad in new[]
                 {
                     """{"basis":"FULL_PRICE","requireDueInstallmentsPaid":true,"asOf":"CHECK_DATE"}""",
                     """{"basis":"CONTRACT_SCHEDULE","requireDueInstallmentsPaid":true,"asOf":"TOMORROW"}""",
                     """{"basis":"CONTRACT_SCHEDULE","requireDueInstallmentsPaid":true,"asOf":"CHECK_DATE","requiredComponents":["RENT"]}""",
                     """{"basis":"CONTRACT_SCHEDULE","requireDueInstallmentsPaid":true,"asOf":"CHECK_DATE","toleranceAmount":-1}""",
                     """{"basis":"CONTRACT_SCHEDULE","asOf":"CHECK_DATE"}""",
                     "not json",
                 })
            Assert.Equal("HDO_FINANCIAL_CONDITIONS_UNSUPPORTED", Assert.Throws<BusinessRuleException>(() => FinancialConditions.Parse(bad)).Code);
    }

    [Fact]
    public void Due_installments_only_count_up_to_the_reference_date_and_cancelled_ones_never()
    {
        var e = FinancialEvaluator.Evaluate(Rule(), Schedule, Today);
        Assert.False(e.DuePaid.Pass);
        Assert.Equal(400m, e.DuePaid.Shortfall);   // 1000 − 600 on the signing installment; the deposit is paid, the cancelled line ignored
        Assert.Equal([1L, 2L], e.DuePaid.Lines.Select(l => l.InstallmentId).ToList());
        Assert.False(e.RequiredComponents.Applicable);
        Assert.True(e.RequiredComponents.Pass);
        Assert.Equal(400m, e.TotalShortfall);

        var later = FinancialEvaluator.Evaluate(Rule(), Schedule, Today.AddDays(30));   // the 60-day installment is now due as well
        Assert.Equal(1900m, later.DuePaid.Shortfall);
        Assert.DoesNotContain(later.DuePaid.Lines, l => l.TriggerType == "ON_HANDOVER");   // undated: never "due" by assumption
    }

    [Fact]
    public void Required_components_and_triggers_are_paid_in_full_whatever_their_due_date()
    {
        var e = FinancialEvaluator.Evaluate(Rule(due: false, components: ["MAINTENANCE_FEE"]), Schedule, Today);
        Assert.True(e.DuePaid.Pass);
        Assert.False(e.DuePaid.Applicable);
        Assert.Equal((false, 80m), (e.RequiredComponents.Pass, e.RequiredComponents.Shortfall));

        var both = FinancialEvaluator.Evaluate(Rule(components: ["MAINTENANCE_FEE"], triggers: ["ON_HANDOVER"]), Schedule, Today);
        Assert.Equal(2080m, both.RequiredComponents.Shortfall);   // ON_HANDOVER principal + maintenance fee, counted once
        Assert.Equal(2480m, both.TotalShortfall);
    }

    [Fact]
    public void Tolerance_lets_a_small_shortfall_pass_and_a_rule_requiring_nothing_passes()
    {
        Assert.True(FinancialEvaluator.Evaluate(Rule(tolerance: 400), Schedule, Today).DuePaid.Pass);
        Assert.False(FinancialEvaluator.Evaluate(Rule(tolerance: 399.99m), Schedule, Today).DuePaid.Pass);
        var nothing = FinancialEvaluator.Evaluate(Rule(due: false), Schedule, Today);
        Assert.True(nothing.DuePaid.Pass && nothing.RequiredComponents.Pass);
        Assert.Equal(0m, nothing.TotalShortfall);
    }

    [Fact]
    public void Outcome_is_pass_only_without_fail_or_not_checked()
    {
        RequirementResult R(string code, string result) => new(code, "CONTRACT", "AUTO", result, null, null, null, null, null);
        Assert.Equal("PASS", HandoverRequirements.Outcome([R("A", "PASS"), R("B", "NOT_APPLICABLE")]));
        Assert.Equal("INCOMPLETE", HandoverRequirements.Outcome([R("A", "PASS"), R("B", "NOT_CHECKED")]));
        Assert.Equal("FAIL", HandoverRequirements.Outcome([R("A", "FAIL"), R("B", "NOT_CHECKED")]));
        Assert.NotEqual(HandoverRequirements.Signature([R("A", "PASS")]), HandoverRequirements.Signature([R("A", "FAIL")]));
        Assert.Equal(HandoverRequirements.Signature([R("A", "PASS"), R("B", "PASS")]), HandoverRequirements.Signature([R("B", "PASS"), R("A", "PASS")]));
    }

    [Fact]
    public void Handover_instant_is_the_handover_date_never_in_the_future()
    {
        var now = new DateTime(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc);
        Assert.Equal(now, HandoverService.HandoverInstant(Today, now));
        Assert.Equal(new DateTime(2026, 12, 15, 3, 0, 0, DateTimeKind.Utc), HandoverService.HandoverInstant(Today.AddDays(-2), now));
        Assert.Equal(9, HandoverRequirements.All.Count);
        Assert.Equal(3, HandoverRequirements.All.Count(r => r.Mode == "MANUAL"));
    }
}
