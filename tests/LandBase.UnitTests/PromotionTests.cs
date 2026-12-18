using LandBase.Modules.Property;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>
/// ADR-083 promotions on the existing policy engine: each condition type, each benefit type, stacking / exclusivity / maximum total, quota and
/// budget against the usage, and the explanation of every line. Numbers are illustrative, not business rules.
/// </summary>
public sealed class PromotionTests
{
    private static readonly RoundingRule Vnd = new(0, MoneyRoundingMode.AwayFromZero);
    private static readonly DateOnly Day = new(2027, 3, 10);
    private const string Pct5 = """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":5}""";

    private static PolicyCandidate P(string code, string condition, string calculation, int priority = 10, string? group = null, bool stackable = true,
        decimal? maxPct = null, DateOnly? from = null, DateOnly? to = null) =>
        new(code.GetHashCode() & 0xFFFF, code, 1, priority, stackable, group, from ?? new DateOnly(2027, 1, 1), to ?? new DateOnly(2027, 12, 31),
            SalesPolicyDsl.ParseCondition(condition), SalesPolicyDsl.ParseCalculation(calculation), maxPct);

    private static Dictionary<string, object?> Facts(Action<Dictionary<string, object?>>? change = null)
    {
        var f = new Dictionary<string, object?>
        {
            ["property.code"] = "A-1203", ["property.typeCode"] = "APT", ["property.subdivisionCode"] = "T1", ["property.subdivisionPath"] = new[] { "ZA", "T1" },
            ["property.floorNumber"] = 12m, ["property.areaM2"] = 75m, ["property.listPriceExVat"] = 4_000_000_000m, ["priceList.code"] = "DOT1",
            ["property.phaseCode"] = "GD1", ["channel"] = "AGENCY", ["agency.partnerCode"] = "DL01", ["customer.isExistingBuyer"] = false,
            ["customer.segment"] = "VIP", ["deal.unitCount"] = 1m, ["plan.type"] = "STANDARD", ["date.quote"] = Day, ["date.hold"] = new DateOnly(2027, 3, 2),
            ["plan.pctDueWithinDays"] = new DueCurve([new DuePoint(0, 30m), new DuePoint(30, 65m), new DuePoint(60, 5m)]),
        };
        change?.Invoke(f);
        return f;
    }

    private static PolicyEvaluationResult Run(IEnumerable<PolicyCandidate> ps, Dictionary<string, object?>? facts = null, PromotionStacking? stacking = null,
        IReadOnlyDictionary<string, PromotionUsage>? usage = null, decimal list = 4_000_000_000m) =>
        PolicyEvaluator.Evaluate(ps, new PolicyEvaluationInput(list, Day, facts ?? Facts(), null, Vnd, stacking, usage,
            new Dictionary<short, decimal> { [1] = 30m, [2] = 65m }));

    private static string Cond(string fact, string op, string value, string extra = "") => $$"""{"v":1,"fact":"{{fact}}","op":"{{op}}","value":{{value}}{{extra}}}""";

    // ------------------------------------------------------------------ conditions

    [Theory]
    [InlineData("property.code", "in", """["A-1203","A-1204"]""", "", true)]                 // specific units
    [InlineData("property.code", "in", """["B-0101"]""", "", false)]
    [InlineData("property.floorNumber", "between", "[10,15]", "", true)]                   // floor range
    [InlineData("property.floorNumber", "between", "[1,5]", "", false)]
    [InlineData("property.areaM2", "between", "[70,80]", "", true)]                        // area range
    [InlineData("property.listPriceExVat", "lte", "3000000000", "", false)]                // price range
    [InlineData("property.subdivisionPath", "containsAny", """["ZA"]""", "", true)]        // block / zone
    [InlineData("property.typeCode", "eq", "\"APT\"", "", true)]                           // property type
    [InlineData("priceList.code", "eq", "\"DOT1\"", "", true)]                             // sales wave (price list)
    [InlineData("property.phaseCode", "eq", "\"GD2\"", "", false)]                         // sales wave (phase)
    [InlineData("channel", "eq", "\"AGENCY\"", "", true)]                                  // channel
    [InlineData("agency.partnerCode", "in", """["DL02"]""", "", false)]                    // specific partner
    [InlineData("customer.isExistingBuyer", "eq", "true", "", false)]                      // existing customer
    [InlineData("customer.segment", "eq", "\"VIP\"", "", true)]                            // employee / VIP via segment
    [InlineData("deal.unitCount", "gte", "2", "", false)]                                  // bulk purchase
    [InlineData("plan.type", "in", """["FAST","BANK_LOAN"]""", "", false)]                 // payment method
    [InlineData("plan.pctDueWithinDays", "gte", "95", ",\"days\":30", true)]               // fast payment ≥ 95 % within 30 days
    [InlineData("plan.pctDueWithinDays", "gte", "95", ",\"days\":10", false)]
    [InlineData("date.hold", "lte", "\"2027-03-05\"", "", true)]                           // early booking
    [InlineData("date.quote", "between", """["2027-03-01","2027-03-31"]""", "", true)]     // date window of the opening event
    public void Each_condition_type_is_evaluated_from_its_fact(string fact, string op, string value, string extra, bool applies)
    {
        var r = Run([P("X", Cond(fact, op, value, extra), Pct5)]);
        Assert.Equal(applies ? "APPLIED" : "CONDITION_FALSE", r.Lines[0].Result);
        if (!applies) Assert.Contains(fact, r.Lines[0].Detail);   // the explanation names the failing fact and its actual value
    }

    [Fact]
    public void Missing_fact_or_wrong_parameter_is_refused_when_saved()
    {
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCondition(Cond("plan.pctDueWithinDays", "gte", "95")));          // days required
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCondition(Cond("plan.type", "eq", "\"FAST\"", ",\"days\":3")));  // days only there
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCondition(Cond("property.floorNumber", "eq", "\"12\"")));          // number fact
        Assert.False(Run([P("X", Cond("customer.isEmployee", "eq", "true"), Pct5)]).Lines[0].Result == "APPLIED");   // not derived: never true
    }

    [Fact]
    public void Validity_window_outside_the_quote_date_is_explained()
    {
        var r = Run([P("LATE", """{"v":1}""", Pct5, from: new DateOnly(2027, 4, 1))]);
        Assert.Equal("NOT_EFFECTIVE", r.Lines[0].Result);
        Assert.Contains("2027-04-01", r.Lines[0].Detail);
    }

    // ------------------------------------------------------------------ benefits

    [Fact]
    public void Percent_and_fixed_discounts_are_on_the_price_before_vat_and_capped_per_unit()
    {
        var r = Run(
        [
            P("PCT", """{"v":1}""", Pct5, 1),
            P("FIX", """{"v":1}""", """{"v":1,"effect":"PRICE_REDUCTION","type":"FIXED_AMOUNT","amount":300000000,"cap":{"maxAmount":100000000}}""", 2),
            P("RUN", """{"v":1}""", """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"RUNNING_PRICE_EX_VAT","pct":10}""", 3, maxPct: 2),
        ]);
        Assert.Equal([200_000_000m, 100_000_000m, 80_000_000m], r.Lines.Select(l => l.Amount));
        Assert.Equal([false, true, true], r.Lines.Select(l => l.Capped));
        Assert.Equal(3_620_000_000m, r.NetPriceExVat);
        Assert.Contains("giá chưa VAT", r.Lines[0].Detail);
        Assert.Contains("phí bảo trì", r.Lines[0].Detail);
        Assert.Contains("200.000.000 ₫", r.Lines[0].Detail);   // Vietnamese grouping, as everywhere else on screen (not 200,000,000)
    }

    [Fact]
    public void Discount_on_a_specific_installment_takes_that_installment_as_base()
    {
        var calc = """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_INSTALLMENT","seqNo":2,"pct":10}""";
        var r = Run([P("DOT2", """{"v":1}""", calc)]);
        Assert.Equal(2_600_000_000m, r.Lines[0].BaseAmount);   // installment 2 = 65 % of 4 tỷ
        Assert.Equal(260_000_000m, r.Lines[0].Amount);
        Assert.Equal((short)2, r.Lines[0].InstallmentSeqNo);
        var missing = Run([P("DOT9", """{"v":1}""", calc.Replace("\"seqNo\":2", "\"seqNo\":9"))]);
        Assert.Equal("INSTALLMENT_NOT_FOUND", missing.Lines[0].Result);
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCalculation("""{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_INSTALLMENT","pct":10}"""));
    }

    [Fact]
    public void Gift_interest_support_and_fee_waiver_never_reduce_the_price()
    {
        var r = Run(
        [
            P("GIFT", """{"v":1}""", """{"v":1,"effect":"NON_PRICE_BENEFIT","type":"FIXED_AMOUNT","amount":50000000,"benefit":{"kind":"GIFT","description":"Gói nội thất"}}""", 1),
            P("LAI", """{"v":1}""", """{"v":1,"effect":"NON_PRICE_BENEFIT","type":"COMMITMENT","benefit":{"kind":"INTEREST_SUPPORT","months":18,"maxRatePct":8.5,"maxLoanPctOfPrice":70}}""", 2),
            P("PQL", """{"v":1}""", """{"v":1,"effect":"NON_PRICE_BENEFIT","type":"COMMITMENT","benefit":{"kind":"MANAGEMENT_FEE_WAIVER","months":24}}""", 3),
        ]);
        Assert.All(r.Lines, l => Assert.Equal("APPLIED", l.Result));
        Assert.Equal(0m, r.DiscountTotal);
        Assert.Equal(4_000_000_000m, r.NetPriceExVat);
        Assert.Equal(50_000_000m, r.NonPriceBenefitTotal);
        Assert.Equal([50_000_000m, 0m, 0m], r.Lines.Select(l => l.Amount));
        Assert.Equal(18, r.Lines[1].Benefit!.Months);
        Assert.Contains("không phải khoản chi trả", r.Lines[1].Detail);
        Assert.Contains("chi phí", r.Lines[0].Detail);
    }

    [Theory]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"COMMITMENT","benefit":{"kind":"OTHER","description":"x"}}""")]
    [InlineData("""{"v":1,"effect":"NON_PRICE_BENEFIT","type":"COMMITMENT"}""")]
    [InlineData("""{"v":1,"effect":"NON_PRICE_BENEFIT","type":"COMMITMENT","benefit":{"kind":"GIFT","description":"Xe máy"}}""")]
    [InlineData("""{"v":1,"effect":"NON_PRICE_BENEFIT","type":"FIXED_AMOUNT","amount":1,"benefit":{"kind":"GIFT"}}""")]
    [InlineData("""{"v":1,"effect":"NON_PRICE_BENEFIT","type":"COMMITMENT","benefit":{"kind":"INTEREST_SUPPORT","months":12}}""")]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"FIXED_AMOUNT","amount":1,"benefit":{"kind":"OTHER","description":"x"}}""")]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"FIXED_AMOUNT","amount":1,"quota":{}}""")]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"FIXED_AMOUNT","amount":1,"quota":{"maxUnits":0}}""")]
    public void Benefit_and_quota_shapes_are_validated(string calculation) =>
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCalculation(calculation));

    // ------------------------------------------------------------------ stacking

    [Fact]
    public void Groups_combine_only_as_configured_and_exclusive_policies_stand_alone()
    {
        var policies = new[]
        {
            P("EARLY", """{"v":1}""", Pct5, 1, "EARLY"),
            P("PAY", """{"v":1}""", Pct5, 2, "PAYMENT"),
            P("VIP", """{"v":1}""", Pct5, 3, "LOYALTY"),
        };
        var free = Run(policies);
        Assert.Equal(["APPLIED", "APPLIED", "APPLIED"], free.Lines.Select(l => l.Result));   // no rule: groups combine (as before)

        var rule = new PromotionStacking(null, PromotionStacking.Cap, null, [["EARLY", "PAYMENT"]]);
        var r = Run(policies, stacking: rule);
        Assert.Equal(["APPLIED", "APPLIED", "SKIPPED_COMBINATION"], r.Lines.Select(l => l.Result));
        Assert.Contains("LOYALTY", r.Lines[2].Detail);
        Assert.Contains("EARLY", r.Lines[2].Detail);

        var exclusive = Run([P("ALONE", """{"v":1}""", Pct5, 0, stackable: false), .. policies]);
        Assert.Equal(["APPLIED", "SKIPPED_STACK", "SKIPPED_STACK", "SKIPPED_STACK"], exclusive.Lines.Select(l => l.Result));
        Assert.Contains("ALONE", exclusive.Lines[1].Detail);
    }

    [Fact]
    public void Maximum_total_discount_caps_or_requires_approval()
    {
        var policies = new[] { P("A", """{"v":1}""", Pct5, 1), P("B", """{"v":1}""", Pct5, 2), P("C", """{"v":1}""", Pct5, 3) };
        var cap = Run(policies, stacking: new PromotionStacking(8m, PromotionStacking.Cap, null, null));
        Assert.Equal([200_000_000m, 120_000_000m, 0m], cap.Lines.Select(l => l.Amount));
        Assert.Equal(["APPLIED", "APPLIED", "MAX_TOTAL_REACHED"], cap.Lines.Select(l => l.Result));
        Assert.Equal(8m, cap.DiscountPctOfList);
        Assert.False(cap.ExceedsMaxTotal);

        var approve = Run(policies, stacking: new PromotionStacking(8m, PromotionStacking.RequireApproval, "SALES_DIRECTOR", null));
        Assert.Equal(15m, approve.DiscountPctOfList);
        Assert.True(approve.ExceedsMaxTotal);
        Assert.Contains("cần duyệt", approve.Lines[1].Detail);
    }

    [Fact]
    public void Evaluation_is_deterministic_whatever_the_input_order()
    {
        var policies = new[] { P("B", """{"v":1}""", Pct5, 5, "G"), P("A", """{"v":1}""", Pct5, 5, "G"), P("C", """{"v":1}""", Pct5, 1, "G") };
        var one = Run(policies);
        var two = Run(policies.Reverse());
        Assert.Equal(one.Lines, two.Lines);
        Assert.Equal(["C", "A", "B"], one.Lines.Select(l => l.PolicyCode));
        Assert.Equal(["APPLIED", "SKIPPED_GROUP", "SKIPPED_GROUP"], one.Lines.Select(l => l.Result));
        Assert.Contains("C", one.Lines[1].Detail);
    }

    // ------------------------------------------------------------------ quota / budget

    [Fact]
    public void Quota_budget_and_customer_limit_come_from_the_usage()
    {
        var calc = """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":5,"quota":{"maxUnits":10,"maxAmount":1000000000,"perCustomerMaxUnits":1}}""";
        var p = P("FIRST10", """{"v":1}""", calc);
        Assert.Equal(10, p.Calculation.Quota!.MaxUnits);

        Assert.Equal("QUOTA_EXHAUSTED", Run([p], usage: new Dictionary<string, PromotionUsage> { ["FIRST10"] = new(10, 0m, 0, 0m) }).Lines[0].Result);
        Assert.Equal("CUSTOMER_LIMIT", Run([p], usage: new Dictionary<string, PromotionUsage> { ["FIRST10"] = new(3, 0m, 1, 0m) }).Lines[0].Result);
        Assert.Equal("BUDGET_EXHAUSTED", Run([p], usage: new Dictionary<string, PromotionUsage> { ["FIRST10"] = new(3, 1_000_000_000m, 0, 0m) }).Lines[0].Result);

        var partial = Run([p], usage: new Dictionary<string, PromotionUsage> { ["FIRST10"] = new(3, 950_000_000m, 0, 0m) });
        Assert.Equal(("APPLIED", 50_000_000m, true), (partial.Lines[0].Result, partial.Lines[0].Amount, partial.Lines[0].Capped));
        Assert.Contains("ngân sách", partial.Lines[0].Detail);

        var free = Run([p], usage: new Dictionary<string, PromotionUsage>());
        Assert.Equal(200_000_000m, free.Lines[0].Amount);
        var unchecked_ = Run([p]);   // preview without usage: applied, said so
        Assert.Contains("chưa kiểm tra suất", unchecked_.Lines[0].Detail);
    }

    // ------------------------------------------------------------------ helpers of the calculator and of M09

    [Fact]
    public void Payment_speed_curve_and_numeric_floor_are_derived_from_the_data()
    {
        var sign = new DateOnly(2027, 3, 10);
        var lines = new List<PlanLine>
        {
            new(1, "Ký", "ON_SIGNING", null, null, null, "PCT_OF_PRICE_EX_VAT", 50m, null, "PRINCIPAL", 0),
            new(2, "15 ngày", "DAYS_AFTER_SIGNING", 15, null, null, "PCT_OF_PRICE_EX_VAT", 45m, null, "PRINCIPAL", 0),
            new(3, "Bàn giao", "ON_HANDOVER", null, null, null, "REMAINDER", null, null, "PRINCIPAL", 0),
        };
        var curve = QuotationPricing.DueCurveOf(lines, sign, Vnd);
        Assert.Equal(50m, curve.PctWithin(0));
        Assert.Equal(95m, curve.PctWithin(30));    // the handover installment never counts
        Assert.Equal(12m, QuotationPricing.FloorNumber("12A"));
        Assert.Null(QuotationPricing.FloorNumber("G"));
    }

    [Fact]
    public void Stacking_rule_parses_and_approval_is_raised_to_its_level()
    {
        var s = PromotionStackingRule.Parse("""{"maxTotalDiscountPct":10,"onExceed":"REQUIRE_APPROVAL","exceedApproverRole":"GENERAL_DIRECTOR","combinations":[["early","pay"]]}""");
        Assert.True(s.Combine("EARLY", "PAY"));
        Assert.False(s.Combine("EARLY", "VIP"));
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() =>
            PromotionStackingRule.Parse("""{"maxTotalDiscountPct":10,"onExceed":"REQUIRE_APPROVAL"}""")).Code);

        Assert.Equal(new DiscountDecision(true, "GENERAL_DIRECTOR", false),
            SalesPolicies.RequireAtLeast(new DiscountDecision(true, "SALES_DIRECTOR", false), "GENERAL_DIRECTOR"));
        Assert.Equal(new DiscountDecision(true, "BOARD", false), SalesPolicies.RequireAtLeast(new DiscountDecision(true, "BOARD", false), "SALES_MANAGER"));
        Assert.Equal(new DiscountDecision(true, "SALES_MANAGER", false), SalesPolicies.RequireAtLeast(new DiscountDecision(false, null, false), "SALES_MANAGER"));
    }
}
