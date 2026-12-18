using LandBase.Modules.Collection;
using LandBase.Modules.Property;
using LandBase.Modules.Property.Contracts;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>ADR-095: legal cap of late interest in the pure calculator, late-penalty settings, promotion DSL (installment shown, conditional offer).</summary>
public sealed class RealEstateExpertReviewTests
{
    private static readonly DateOnly Due = new(2026, 1, 10);

    [Fact]
    public void Late_interest_above_the_legal_cap_is_clamped_day_by_day_and_only_while_the_cap_is_in_force()
    {
        // 0.06 %/day = 21.9 %/year; the cap is 20 %/year ⇒ 100M × 20 % / 365 per day
        var caps = new[] { new LegalCapPeriod(new DateOnly(2017, 1, 1), null, 20m) };
        var t = new PenaltyTerms("PCT_PER_DAY", 0.06m, null, 0, "AFTER_DUE", "NONE", null, caps);
        var a = PenaltyCalculator.Accrue(t, Due, 100_000_000m, [], Due.AddDays(10));
        Assert.True(a.LegalCapApplied);
        Assert.Equal(100_000_000m * 0.20m / 365m * 10, a.Uncapped, 6);
        // within the cap: unchanged
        var ok = PenaltyCalculator.Accrue(t with { RatePct = 0.05m }, Due, 100_000_000m, [], Due.AddDays(10));
        Assert.False(ok.LegalCapApplied);
        Assert.Equal(500_000m, ok.Uncapped);
        // no caps given (earlier behaviour)
        Assert.Equal(600_000m, PenaltyCalculator.Accrue(t with { LegalCaps = null }, Due, 100_000_000m, [], Due.AddDays(10)).Uncapped);
        // a cap not yet in force does not apply
        var later = t with { LegalCaps = [new LegalCapPeriod(Due.AddDays(100), null, 20m)] };
        Assert.False(PenaltyCalculator.Accrue(later, Due, 100_000_000m, [], Due.AddDays(10)).LegalCapApplied);
    }

    [Fact]
    public void Only_a_contract_penalty_accrues_no_interest_and_annual_rates_are_compared_on_365_days()
    {
        Assert.Equal(0m, PenaltyCalculator.Accrue(new PenaltyTerms("NONE", null, null, 0, "AFTER_DUE", "NONE", null), Due, 100_000_000m, [], Due.AddDays(30)).Uncapped);
        Assert.Equal(18.25m, PenaltyCalculator.AnnualPct("PCT_PER_DAY", 0.05m));
        Assert.Equal(20m, PenaltyCalculator.AnnualPct("PCT_PER_YEAR_ACT365", 20m));
        Assert.Equal(0m, PenaltyCalculator.AnnualPct("NONE", null));
        Assert.Null(PenaltyCalculator.AnnualPct("FIXED_PER_DAY", null));
    }

    [Fact]
    public void Late_penalty_settings_default_to_the_expert_recommendation_and_round_as_configured()
    {
        var d = LatePenaltySettings.Default;
        Assert.Equal(("INSTALLMENT_INC_VAT", false, false, "DOWN"), (d.Basis, d.AllowDepositComponent, d.AllowMaintenanceFeeComponent, d.Rounding));
        Assert.Equal(1234m, d.Round(1234.99m));
        Assert.Equal(1235m, (d with { Rounding = "HALF_UP" }).Round(1234.5m));
        Assert.Equal(1235m, (d with { Rounding = "UP" }).Round(1234.01m));
        Assert.Equal(1m, d.Factor(100m, 10m));                                                   // VAT included: the whole installment
        Assert.Equal(100m / 110m, (d with { Basis = LatePenaltySettings.ExVat }).Factor(100m, 10m));   // ex VAT: the principal share
        Assert.Equal(1m, (d with { Basis = LatePenaltySettings.ExVat }).Factor(100m, 0m));      // no VAT split (deposit, fees): in full
    }

    private static readonly RoundingRule Vnd = new(0, MoneyRoundingMode.AwayFromZero);
    private static readonly DateOnly Day = new(2027, 3, 10);

    private static PolicyCandidate P(string code, string condition, string calculation) =>
        new(code.GetHashCode() & 0xFFFF, code, 1, 10, true, null, new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31),
            SalesPolicyDsl.ParseCondition(condition), SalesPolicyDsl.ParseCalculation(calculation), null);

    private static PolicyEvaluationResult Run(IEnumerable<PolicyCandidate> ps, Dictionary<string, object?> facts) =>
        PolicyEvaluator.Evaluate(ps, new PolicyEvaluationInput(4_000_000_000m, Day, facts, null, Vnd, null, null,
            new Dictionary<short, decimal> { [1] = 30m, [2] = 65m }));

    [Fact]
    public void Early_deposit_is_a_conditional_offer_while_the_deposit_date_is_provisional()
    {
        var early = P("COC_SOM", """{"v":1,"fact":"date.deposit","op":"lte","value":"2027-03-15"}""",
            """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":1}""");
        var provisional = Run([early], new() { ["date.deposit"] = Day, ["date.deposit#provisional"] = true });
        Assert.Equal(("APPLIED", true), (provisional.Lines[0].Result, provisional.Lines[0].Conditional));
        Assert.Contains("nộp đủ tiền cọc", provisional.Lines[0].ConditionNote);
        var paid = Run([early], new() { ["date.deposit"] = new DateOnly(2027, 3, 12) });
        Assert.Equal(("APPLIED", false, (string?)null), (paid.Lines[0].Result, paid.Lines[0].Conditional, paid.Lines[0].ConditionNote));
        Assert.Equal("CONDITION_FALSE", Run([early], new() { ["date.deposit"] = new DateOnly(2027, 3, 20) }).Lines[0].Result);   // paid too late
    }

    [Fact]
    public void A_reduction_can_be_shown_against_an_installment_and_flagged_conditional_but_still_reduces_the_price()
    {
        var p = P("DUNG_HAN", """{"v":1}""",
            """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":2,"displaySeqNo":2,"conditional":true,"conditionNote":"Chậm đợt 2 thì mất ưu đãi"}""");
        var r = Run([p], new());
        var l = r.Lines[0];
        Assert.Equal(((short?)2, true, "Chậm đợt 2 thì mất ưu đãi"), (l.DisplaySeqNo, l.Conditional, l.ConditionNote));
        Assert.Equal(80_000_000m, r.DiscountTotal);
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCalculation(
            """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":2,"conditionNote":"x"}"""));   // note without the flag
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCalculation(
            """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":2,"displaySeqNo":0}"""));
    }
}
