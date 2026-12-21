using LandBase.Modules.Sales;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>M09 rule values (ADR-017): parsed strictly, no defaults; discount tiers and deposit caps decided only from the approved value.</summary>
public sealed class SalesRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    [Fact]
    public void Hold_policy_parses_and_limits_extensions()
    {
        var p = SalesPolicies.ParseHold("""{"durationHours":24,"maxActivePerSale":3,"allowMoney":false,"queueEnabled":false,"extensionHours":12,"maxExtensions":2}""");
        Assert.Equal((24, 3), (p.DurationHours, p.MaxActivePerSale));
        Assert.True(p.CanExtend(1));
        Assert.False(p.CanExtend(2));
        var noExt = SalesPolicies.ParseHold("""{"durationHours":24,"maxActivePerSale":3,"allowMoney":false,"queueEnabled":false}""");
        Assert.False(noExt.CanExtend(0));
    }

    [Theory]
    [InlineData("""{"durationHours":0,"maxActivePerSale":3,"allowMoney":false,"queueEnabled":false}""")]
    [InlineData("""{"maxActivePerSale":3,"allowMoney":false,"queueEnabled":false}""")]
    [InlineData("not json")]
    public void Invalid_hold_values_are_refused(string json) =>
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => SalesPolicies.ParseHold(json)).Code);

    private static DiscountApproval Tiers() => SalesPolicies.ParseDiscount(
        """{"tiers":[{"maxPct":2,"approverRole":"NONE"},{"maxPct":5,"approverRole":"SALES_MANAGER"},{"maxPct":10,"approverRole":"SALES_DIRECTOR"}]}""");

    [Theory]
    [InlineData(0, false, false, null, false)]
    [InlineData(2, false, false, null, false)]
    [InlineData(2.01, false, true, "SALES_MANAGER", false)]
    [InlineData(5, false, true, "SALES_MANAGER", false)]
    [InlineData(9.5, false, true, "SALES_DIRECTOR", false)]
    [InlineData(10.01, false, false, null, true)]
    [InlineData(1, true, true, "SALES_MANAGER", false)]   // a manual discount always needs a person
    public void Discount_tiers_decide_the_approval_level(decimal pct, bool manual, bool requires, string? role, bool exceeds)
    {
        var d = Tiers().Decide(pct, manual);
        Assert.Equal((requires, role, exceeds), (d.RequiresApproval, d.ApproverRole, d.ExceedsLimit));
    }

    [Fact]
    public void Manual_discount_with_only_a_no_approval_tier_is_refused()
    {
        var only = SalesPolicies.ParseDiscount("""{"tiers":[{"maxPct":3,"approverRole":"NONE"}]}""");
        Assert.True(only.Decide(1, true).ExceedsLimit);
        Assert.False(only.Decide(1, false).RequiresApproval);
    }

    [Theory]
    [InlineData("""{"tiers":[{"maxPct":5,"approverRole":"NONE"},{"maxPct":3,"approverRole":"SALES_DIRECTOR"}]}""")]   // not increasing
    [InlineData("""{"tiers":[{"maxPct":5,"approverRole":"CEO_FRIEND"}]}""")]                                          // not an approval level
    [InlineData("""{"tiers":[]}""")]
    public void Invalid_discount_tiers_are_refused(string json) =>
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => SalesPolicies.ParseDiscount(json)).Code);

    [Theory]
    [InlineData("NET_PRICE_EX_VAT", 300_000_000)]
    [InlineData("PRICE_INC_VAT", 330_000_000)]
    [InlineData("TOTAL_PRICE", 336_000_000)]
    public void Deposit_cap_uses_the_approved_basis(string basis, decimal max)
    {
        var p = SalesPolicies.ParseDeposit($$"""{"basis":"{{basis}}","maxPctOfPrice":10,"daysToPay":7,"daysToSignContract":30,"requireVerifiedIdentity":true}""");
        Assert.Equal(max, p.MaxAmount(3_000_000_000m, 300_000_000m, 3_360_000_000m));
        p.Check(max, Today.AddDays(7), Today.AddDays(30), Today, 3_000_000_000m, 300_000_000m, 3_360_000_000m);
        var e = Assert.Throws<BusinessRuleException>(() => p.Check(max + 1, Today, Today, Today, 3_000_000_000m, 300_000_000m, 3_360_000_000m));
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", e.Code);
    }

    [Fact]
    public void Deposit_deadlines_are_checked()
    {
        var p = SalesPolicies.ParseDeposit("""{"basis":"NET_PRICE_EX_VAT","maxPctOfPrice":10,"daysToPay":7,"daysToSignContract":30,"requireVerifiedIdentity":false}""");
        void Check(DateOnly due, DateOnly sign) => p.Check(1_000_000m, due, sign, Today, 3_000_000_000m, 0, 0);
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", Assert.Throws<BusinessRuleException>(() => Check(Today.AddDays(8), Today.AddDays(9))).Code);
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", Assert.Throws<BusinessRuleException>(() => Check(Today.AddDays(-1), Today)).Code);
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", Assert.Throws<BusinessRuleException>(() => Check(Today.AddDays(5), Today.AddDays(4))).Code);
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", Assert.Throws<BusinessRuleException>(() => Check(Today.AddDays(5), Today.AddDays(31))).Code);
        Assert.Throws<ValidationException>(() => p.Check(0, Today, Today, Today, 1, 0, 0));
        Check(Today, Today);
    }
    private const string BaseDeposit =
        "\"basis\":\"NET_PRICE_EX_VAT\",\"maxPctOfPrice\":5,\"daysToPay\":7,\"daysToSignContract\":30,\"requireVerifiedIdentity\":false";

    [Fact]
    public void Deposit_minimum_is_optional_and_refuses_below_it()
    {
        void Check(DepositPolicy p, decimal amount) => p.Check(amount, Today, Today, Today, 3_000_000_000m, 0, 0);
        var none = SalesPolicies.ParseDeposit("{" + BaseDeposit + "}");
        Assert.Null(none.MinAmount);
        Check(none, 1m);   // absent: as before
        var min = SalesPolicies.ParseDeposit("{" + BaseDeposit + ""","minAmount":50000000}""");
        var e = Assert.Throws<BusinessRuleException>(() => Check(min, 49_999_999m));
        Assert.Equal("SAL_DEPOSIT_BELOW_MIN", e.Code);
        Check(min, 50_000_000m);
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", Assert.Throws<BusinessRuleException>(() => Check(min, 150_000_001m)).Code);   // the 5 % cap stays
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => SalesPolicies.ParseDeposit("{" + BaseDeposit + ""","minAmount":-1}""")).Code);
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => SalesPolicies.ParseDeposit("{" + BaseDeposit + ""","minAmount":1.5}""")).Code);
    }

    [Fact]
    public void Unpaid_deposit_expiry_defaults_and_deadline()
    {
        var p = SalesPolicies.ParseDeposit("{" + BaseDeposit + "}");
        Assert.True(p.AutoExpireUnpaid);   // absent = true (LD-003)
        Assert.Equal(0, p.PaymentGraceHours);
        // End of the due date in Vietnam (UTC+7) = 17:00 UTC of the due date.
        Assert.Equal(new DateTime(2026, 12, 16, 17, 0, 0, DateTimeKind.Utc), p.ExpiresAtUtc(Today));
        var grace = SalesPolicies.ParseDeposit("{" + BaseDeposit + ""","paymentGraceHours":48,"autoExpireUnpaid":false}""");
        Assert.False(grace.AutoExpireUnpaid);
        Assert.Equal(new DateTime(2026, 12, 18, 17, 0, 0, DateTimeKind.Utc), grace.ExpiresAtUtc(Today));
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => SalesPolicies.ParseDeposit("{" + BaseDeposit + ""","paymentGraceHours":-1}""")).Code);
    }

    [Fact]
    public void Sales_flow_without_a_row_keeps_the_hold()
    {
        Assert.False(SalesPolicies.ParseSkipHold(null));
        Assert.False(SalesPolicies.ParseSkipHold("""{"skipHold":false}"""));
        Assert.True(SalesPolicies.ParseSkipHold("""{"skipHold":true}"""));
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => SalesPolicies.ParseSkipHold("{}")).Code);
    }
}
