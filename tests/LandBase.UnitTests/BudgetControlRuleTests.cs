using LandBase.Modules.Budget;
using LandBase.Modules.Budget.Contracts;

namespace LandBase.UnitTests;

/// <summary>LD-020 / BR-FIN-02: reading FIN_BUDGET_CONTROL. Not configured = WARN, 0 % – the commitment is never refused (the behaviour before the rule).</summary>
public sealed class BudgetControlRuleTests
{
    [Theory]
    [InlineData(null, "WARN", 0)]
    [InlineData("", "WARN", 0)]
    [InlineData("""{"overBudgetAction":"ALLOW","tolerancePct":0}""", "ALLOW", 0)]
    [InlineData("""{"overBudgetAction":"REQUIRE_APPROVAL","tolerancePct":7.5}""", "REQUIRE_APPROVAL", 7.5)]
    [InlineData("""{"overBudgetAction":"BLOCK","tolerancePct":100}""", "BLOCK", 100)]
    public void The_rule_value_or_the_WARN_default_is_read(string? json, string action, double tolerance) =>
        Assert.Equal((action, (decimal)tolerance), BudgetControl.Read(json));

    [Fact]
    public void The_schema_lists_exactly_the_four_actions() =>
        Assert.Equal(["ALLOW", "WARN", "REQUIRE_APPROVAL", "BLOCK"], BudgetControlRule.Actions);

    [Fact]
    public void Remaining_uses_the_larger_of_committed_and_actual()
    {
        Assert.False(new BudgetMeasures(1, 1, 1, 100, 60, 70, 0, 70, 30, 1).OverBudget);
        Assert.True(new CostCodeBudgetMeasures("XD", true, 100, 120, 10, 0, 10, -20).OverBudget);
    }
}
