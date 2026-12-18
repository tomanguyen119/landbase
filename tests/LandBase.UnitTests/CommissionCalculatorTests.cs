using LandBase.Modules.Agency.Commission;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>Agency commission arithmetic (ADR-076): every rule form, caps, overrides, rounding, stage split, config validation.</summary>
public sealed class CommissionCalculatorTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 18);
    private static readonly CommissionPrice P1 = new(2_000_000_000m, 100_000_000m, 1_900_000_000m, 400_000_000m, 150_000_000m, 38_000_000m, 2_088_000_000m);

    private static CommissionRules Rules(string json) => CommissionConfig.ParseRules(json);
    private static readonly IReadOnlyList<CommissionStage> OneStage = CommissionConfig.ParseStages("""[{"trigger":"DEPOSIT_PAID","pct":100}]""");
    private static CommissionDeal Deal(long id, decimal netExVat, DateOnly? count, long project = 1, string? type = "APT") =>
        new(id, project, type, new CommissionPrice(netExVat, 0, netExVat, 0, netExVat / 10, 0, netExVat * 1.1m), count);

    [Fact]
    public void Percent_uses_the_configured_base()
    {
        decimal Total(string @base) => CommissionCalculator.Calculate(Rules($$$"""
            {"base":"{{{@base}}}","components":[{"type":"PERCENT","pct":2}],"rounding":{"mode":"DOWN","unit":1}}
            """), OneStage, [new CommissionDeal(1, 1, "APT", P1, null)], AsOf).Deals[0].Total;
        Assert.Equal(40_000_000m, Total("LIST_PRICE_EX_VAT"));
        Assert.Equal(38_000_000m, Total("NET_PRICE_EX_VAT"));
        Assert.Equal(30_000_000m, Total("NET_PRICE_EX_VAT_EX_LAND"));    // 1.5 bn
        Assert.Equal(41_000_000m, Total("NET_PRICE_INC_VAT"));           // 2.05 bn
        Assert.Equal(41_760_000m, Total("TOTAL_PRICE"));
    }

    [Fact]
    public void Fixed_per_unit_by_property_type_and_overrides_by_project_and_type()
    {
        var rules = Rules("""
            {"base":"NET_PRICE_EX_VAT","components":[{"type":"PERCENT","pct":1},{"type":"FIXED","amount":5000000,"byPropertyType":{"SHOP":20000000}}],
             "overrides":[{"projectId":7,"pct":2},{"propertyType":"VILLA","fixedAmount":50000000},{"projectId":7,"propertyType":"VILLA","pct":3}],
             "rounding":{"mode":"DOWN","unit":1}}
            """);
        var r = CommissionCalculator.Calculate(rules, OneStage, [Deal(1, 1_000_000_000m, null), Deal(2, 1_000_000_000m, null, type: "SHOP"),
            Deal(3, 1_000_000_000m, null, project: 7), Deal(4, 1_000_000_000m, null, type: "VILLA"), Deal(5, 1_000_000_000m, null, project: 7, type: "VILLA")], AsOf).Deals;
        Assert.Equal(15_000_000m, r[0].Total);   // 1% + 5M
        Assert.Equal(30_000_000m, r[1].Total);   // 1% + 20M (shop)
        Assert.Equal(25_000_000m, r[2].Total);   // project 7: 2% + 5M
        Assert.Equal(60_000_000m, r[3].Total);   // villa: 1% + 50M
        Assert.Equal(35_000_000m, r[4].Total);   // project 7 + villa (most specific): 3% + 5M
    }

    [Fact]
    public void Tiered_whole_pays_every_unit_at_the_reached_tier_marginal_pays_each_band()
    {
        const string tiers = """[{"from":0,"pct":1},{"from":3,"pct":2}]""";
        var deals = Enumerable.Range(1, 4).Select(i => Deal(i, 1_000_000_000m, new DateOnly(2026, 11, i))).ToList();
        var whole = CommissionCalculator.Calculate(Rules($$$"""
            {"base":"NET_PRICE_EX_VAT","components":[{"type":"TIERED","measure":"UNITS","mode":"WHOLE","tiers":{{{tiers}}}}],
             "period":{"countOn":"DEPOSIT_PAID","kind":"MONTH"},"rounding":{"mode":"DOWN","unit":1}}
            """), OneStage, deals, AsOf).Deals;
        Assert.All(whole, d => Assert.Equal(20_000_000m, d.Total));   // 4 units ≥ 3 ⇒ all at 2%
        var marginal = CommissionCalculator.Calculate(Rules($$$"""
            {"base":"NET_PRICE_EX_VAT","components":[{"type":"TIERED","measure":"UNITS","mode":"MARGINAL","tiers":{{{tiers}}}}],
             "period":{"countOn":"DEPOSIT_PAID","kind":"MONTH"},"rounding":{"mode":"DOWN","unit":1}}
            """), OneStage, deals, AsOf).Deals;
        Assert.Equal([10_000_000m, 10_000_000m, 20_000_000m, 20_000_000m], marginal.Select(d => d.Total));

        // revenue, marginal: bands [0, 1.5bn) 1%, [1.5bn, ∞) 2% – the second 1 bn deal spans both bands.
        var rev = CommissionCalculator.Calculate(Rules("""
            {"base":"NET_PRICE_EX_VAT","components":[{"type":"TIERED","measure":"REVENUE","mode":"MARGINAL","tiers":[{"from":0,"pct":1},{"from":1500000000,"pct":2}]}],
             "period":{"countOn":"DEPOSIT_PAID","kind":"QUARTER"},"rounding":{"mode":"DOWN","unit":1}}
            """), OneStage, deals.Take(2).ToList(), AsOf).Deals;
        Assert.Equal(10_000_000m, rev[0].Total);
        Assert.Equal(15_000_000m, rev[1].Total);   // 0.5 bn × 1% + 0.5 bn × 2%
        Assert.Equal("2026-Q4", rev[1].PeriodKey);
    }

    [Fact]
    public void Bonus_extra_pct_and_fixed_bonus_per_period_and_caps()
    {
        var deals = Enumerable.Range(1, 3).Select(i => Deal(i, 1_000_000_000m, new DateOnly(2026, 11, i))).ToList();
        var r = CommissionCalculator.Calculate(Rules("""
            {"base":"NET_PRICE_EX_VAT","components":[{"type":"PERCENT","pct":1},{"type":"BONUS","measure":"UNITS","threshold":3,"pct":0.5},
               {"type":"BONUS","measure":"REVENUE","threshold":5000000000,"amount":100000000},{"type":"BONUS","measure":"UNITS","threshold":2,"amount":30000000}],
             "caps":{"perTransaction":14000000,"perPeriod":40000000},
             "period":{"countOn":"DEPOSIT_PAID","kind":"MONTH"},"rounding":{"mode":"DOWN","unit":1}}
            """), OneStage, deals, AsOf);
        // 1% + 0.5% = 15M, capped at 14M per transaction; the period cap 40M leaves 12M for the third deal and nothing for the fixed bonus.
        Assert.Equal([14_000_000m, 14_000_000m, 12_000_000m], r.Deals.Select(d => d.Total));
        Assert.True(r.Deals[0].CappedPerTransaction);
        Assert.True(r.Deals[2].CappedPerPeriod);
        Assert.False(r.Bonuses.Single(b => b.Index == 2).Met);   // revenue 3 bn < 5 bn
        var met = r.Bonuses.Single(b => b.Index == 3);
        Assert.True(met.Met);
        Assert.Equal(0m, met.Amount);   // cap used up
        Assert.Equal(new DateOnly(2026, 11, 30), met.PeriodEnd);
    }

    [Fact]
    public void Provisional_deals_do_not_change_counted_ones_and_rounding_and_stage_split_add_up()
    {
        var rules = Rules("""
            {"base":"NET_PRICE_EX_VAT","components":[{"type":"TIERED","measure":"UNITS","mode":"WHOLE","tiers":[{"from":0,"pct":1},{"from":2,"pct":2}]}],
             "period":{"countOn":"DEPOSIT_PAID","kind":"MONTH"},"rounding":{"mode":"HALF_UP","unit":1000}}
            """);
        var r = CommissionCalculator.Calculate(rules, OneStage, [Deal(1, 1_234_567_890m, new DateOnly(2026, 12, 1)), Deal(2, 1_000_000_000m, null)], AsOf).Deals;
        Assert.Equal(12_346_000m, r[0].Total);    // 1 counted unit: 1% = 12,345,678.9 → half-up to 1,000 đ
        Assert.True(r[1].Provisional);
        Assert.Equal(20_000_000m, r[1].Total);    // would be the 2nd unit of December
        var stages = CommissionConfig.ParseStages("""[{"trigger":"DEPOSIT_PAID","pct":33.33},{"trigger":"PAID_PCT","paidPct":30,"pct":33.33},{"trigger":"HANDOVER_COMPLETED","pct":33.34}]""");
        var split = CommissionCalculator.Split(rules, stages, 10_000_000m);
        Assert.Equal(10_000_000m, split.Sum(s => s.Amount));
        Assert.Equal(["DEPOSIT_PAID", "PAID_PCT_30", "HANDOVER_COMPLETED"], split.Select(s => s.Key));
        Assert.Equal(3_333_000m, split[0].Amount);
        Assert.Equal(3_334_000m, split[2].Amount);
        var down = Rules("""{"base":"NET_PRICE_EX_VAT","components":[{"type":"PERCENT","pct":1}],"rounding":{"mode":"DOWN","unit":1}}""");
        Assert.Equal(12_345_678m, CommissionCalculator.Round(down, 12_345_678.9m));
    }

    [Theory]
    [InlineData("""{"base":"GROSS","components":[{"type":"PERCENT","pct":1}],"rounding":{"mode":"DOWN","unit":1}}""", "rules.base")]
    [InlineData("""{"base":"NET_PRICE_EX_VAT","components":[],"rounding":{"mode":"DOWN","unit":1}}""", "rules.components")]
    [InlineData("""{"base":"NET_PRICE_EX_VAT","components":[{"type":"PERCENT","pct":101}],"rounding":{"mode":"DOWN","unit":1}}""", "rules.components[0].pct")]
    [InlineData("""{"base":"NET_PRICE_EX_VAT","components":[{"type":"PERCENT","pct":1,"formula":"x*2"}],"rounding":{"mode":"DOWN","unit":1}}""", "rules.components[0].formula")]
    [InlineData("""{"base":"NET_PRICE_EX_VAT","components":[{"type":"TIERED","measure":"UNITS","mode":"WHOLE","tiers":[{"from":1,"pct":1}]}],"period":{"countOn":"DEPOSIT_PAID","kind":"MONTH"},"rounding":{"mode":"DOWN","unit":1}}""", "rules.components[0].tiers[0].from")]
    [InlineData("""{"base":"NET_PRICE_EX_VAT","components":[{"type":"TIERED","measure":"UNITS","mode":"WHOLE","tiers":[{"from":0,"pct":1}]}],"rounding":{"mode":"DOWN","unit":1}}""", "rules.period")]
    [InlineData("""{"base":"NET_PRICE_EX_VAT","components":[{"type":"FIXED","amount":1}],"overrides":[{"projectId":1,"pct":2}],"rounding":{"mode":"DOWN","unit":1}}""", "rules.overrides[0].pct")]
    [InlineData("""{"base":"NET_PRICE_EX_VAT","components":[{"type":"PERCENT","pct":1}],"rounding":{"mode":"DOWN","unit":7}}""", "rules.rounding.unit")]
    public void Invalid_rules_are_refused_on_the_field(string json, string field)
    {
        var e = Assert.Throws<ValidationException>(() => CommissionConfig.ParseRules(json));
        Assert.Contains(field, e.Details!.Keys);
    }

    [Fact]
    public void Stages_must_add_up_to_100_and_be_distinct()
    {
        Assert.Throws<ValidationException>(() => CommissionConfig.ParseStages("""[{"trigger":"DEPOSIT_PAID","pct":50}]"""));
        Assert.Throws<ValidationException>(() => CommissionConfig.ParseStages("""[{"trigger":"DEPOSIT_PAID","pct":50},{"trigger":"DEPOSIT_PAID","pct":50}]"""));
        Assert.Throws<ValidationException>(() => CommissionConfig.ParseStages("""[{"trigger":"PAID_PCT","pct":100}]"""));
        Assert.Equal(2, CommissionConfig.ParseStages("""[{"trigger":"CONTRACT_SIGNED","pct":40},{"trigger":"PAID_PCT","paidPct":50,"pct":60}]""").Count);
    }
}
