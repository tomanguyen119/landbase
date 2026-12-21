using LandBase.Modules.Sales;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>LD-060 / ADR-124: how M09 applies a rule engine decision – never below the core decision, never ALLOW from a fail-closed result.</summary>
public sealed class SalesRuleGateTests
{
    private static RuleDecision Decision(RuleAction a, bool failClosed = false) =>
        new("SAL.DISCOUNT.APPLY", a, "R", 1, 1, failClosed, null, null, []);

    private static readonly DiscountDecision NoApproval = new(false, null, false);

    [Fact]
    public void Discount_require_approval_raises_the_level_and_never_lowers_the_core_one()
    {
        Assert.Same(NoApproval, QuotationService.ApplyRules(NoApproval, Decision(RuleAction.Allow)));
        Assert.Same(NoApproval, QuotationService.ApplyRules(NoApproval, Decision(RuleAction.Warn("x"))));
        Assert.Equal(new DiscountDecision(true, "GENERAL_DIRECTOR", false),
            QuotationService.ApplyRules(NoApproval, Decision(RuleAction.RequireApproval("GENERAL_DIRECTOR"))));
        // a workflow code that is not a level (e.g. the fail-closed SAL_DISCOUNT) = the lowest level
        Assert.Equal(new DiscountDecision(true, "SALES_MANAGER", false),
            QuotationService.ApplyRules(NoApproval, Decision(RuleAction.RequireApproval("SAL_DISCOUNT"), failClosed: true)));
        var core = new DiscountDecision(true, "SALES_DIRECTOR", false);
        Assert.Equal(core, QuotationService.ApplyRules(core, Decision(RuleAction.RequireApproval("SALES_MANAGER"))));
    }

    [Fact]
    public void Deposit_require_approval_is_refused_with_a_code_and_other_actions_pass()
    {
        SalesRuleGate.EnsureNoDepositApproval(Decision(RuleAction.Allow));
        SalesRuleGate.EnsureNoDepositApproval(Decision(RuleAction.Warn("x")));
        var configured = Assert.Throws<BusinessRuleException>(() =>
            SalesRuleGate.EnsureNoDepositApproval(Decision(RuleAction.RequireApproval("SAL_DEPOSIT", "Cọc ngoài giờ hành chính cần duyệt."))));
        Assert.Equal("SAL_DEPOSIT_APPROVAL_REQUIRED", configured.Code);
        Assert.Contains("Cọc ngoài giờ hành chính cần duyệt", configured.Message);
        var failed = Assert.Throws<BusinessRuleException>(() =>
            SalesRuleGate.EnsureNoDepositApproval(Decision(RuleAction.RequireApproval("SAL_DEPOSIT"), failClosed: true)));
        Assert.Equal("SAL_DEPOSIT_APPROVAL_REQUIRED", failed.Code);
    }

    [Fact]
    public void Deposit_percentage_of_the_list_price()
    {
        Assert.Equal(7.9470m, SalesRuleGate.PctOf(300_000_000m, 3_775_000_000m));
        Assert.Null(SalesRuleGate.PctOf(1m, null));
        Assert.Null(SalesRuleGate.PctOf(1m, 0m));
    }
}
