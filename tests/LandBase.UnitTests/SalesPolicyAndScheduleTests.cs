using LandBase.Modules.Property;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>The policy language and evaluator against the worked example of 03 §5.6 (illustrative numbers, not rules).</summary>
public sealed class SalesPolicyTests
{
    private static readonly RoundingRule Vnd = new(0, MoneyRoundingMode.AwayFromZero);

    private static PolicyCandidate P(long id, string code, int priority, string? group, string condition, string calculation, bool stackable = true,
        decimal? maxPct = null) =>
        new(id, code, 1, priority, stackable, group, new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), SalesPolicyDsl.ParseCondition(condition),
            SalesPolicyDsl.ParseCalculation(calculation), maxPct);

    private static readonly PolicyCandidate[] Example =
    [
        P(1, "CK_TT_NHANH", 10, "PAYMENT", """{"v":1,"fact":"plan.type","op":"eq","value":"FAST"}""",
            """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":5}"""),
        P(2, "CK_VAY_NH", 15, "PAYMENT", """{"v":1,"fact":"plan.type","op":"eq","value":"BANK_LOAN"}""",
            """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":3}"""),
        P(3, "CK_SO_LUONG", 20, null, """{"v":1,"fact":"deal.unitCount","op":"gte","value":2}""",
            """{"v":1,"effect":"PRICE_REDUCTION","type":"TIERED","base":"RUNNING_PRICE_EX_VAT","tierFact":"deal.unitCount","tiers":[{"from":2,"to":2,"pct":1.0},{"from":3,"pct":2.0}]}"""),
        P(4, "HT_RA_MAT", 30, null, """{"v":1,"fact":"date.quote","op":"between","value":["2027-01-01","2027-03-31"]}""",
            """{"v":1,"effect":"PRICE_REDUCTION","type":"PER_M2","amountPerM2":500000,"cap":{"maxAmount":30000000}}"""),
        P(5, "QUA_NOI_THAT", 40, null, """{"v":1,"all":[{"fact":"property.typeCategory","op":"eq","value":"APARTMENT"}]}""",
            """{"v":1,"effect":"NON_PRICE_BENEFIT","type":"FIXED_AMOUNT","amount":50000000}"""),
    ];

    private static Dictionary<string, object?> Facts(string plan) => new()
    {
        ["property.typeCategory"] = "APARTMENT", ["property.areaM2"] = 70m, ["plan.type"] = plan, ["deal.unitCount"] = 2m,
        ["date.quote"] = new DateOnly(2027, 2, 15), ["channel"] = "DIRECT",
    };

    [Fact]
    public void Worked_example_of_03_5_6_gives_the_documented_discount()
    {
        var r = PolicyEvaluator.Evaluate(Example, new PolicyEvaluationInput(3_500_000_000m, new DateOnly(2027, 2, 15), Facts("FAST"), null, Vnd));
        Assert.Equal(238_250_000m, r.DiscountTotal);
        Assert.Equal(3_261_750_000m, r.NetPriceExVat);
        Assert.Equal(50_000_000m, r.NonPriceBenefitTotal);
        Assert.Equal(6.8071m, r.DiscountPctOfList);
        Assert.Equal(["APPLIED", "CONDITION_FALSE", "APPLIED", "APPLIED", "APPLIED"], r.Lines.Select(l => l.Result));
        Assert.Equal([175_000_000m, 0m, 33_250_000m, 30_000_000m, 50_000_000m], r.Lines.Select(l => l.Amount));
        Assert.True(r.Lines.Single(l => l.PolicyCode == "HT_RA_MAT").Capped);
    }

    [Fact]
    public void Same_stack_group_keeps_only_one_policy_and_order_is_by_priority()
    {
        var r = PolicyEvaluator.Evaluate(Example, new PolicyEvaluationInput(3_500_000_000m, new DateOnly(2027, 2, 15), Facts("BANK_LOAN"), null, Vnd));
        Assert.Equal("CONDITION_FALSE", r.Lines[0].Result);
        Assert.Equal(105_000_000m, r.Lines[1].Amount);

        // Both conditions true: the lower priority number wins, the other is skipped by its group.
        var both = Example.Take(2).Select(p => p with { Condition = PolicyCondition.True }).ToList();
        var g = PolicyEvaluator.Evaluate(both, new PolicyEvaluationInput(1_000_000_000m, new DateOnly(2027, 2, 15), Facts("FAST"), null, Vnd));
        Assert.Equal(["APPLIED", "SKIPPED_GROUP"], g.Lines.Select(l => l.Result));
    }

    [Fact]
    public void A_non_stackable_reduction_blocks_later_reductions_and_max_value_pct_caps()
    {
        var policies = new[]
        {
            P(1, "A", 1, null, """{"v":1}""", """{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":10}""",
                stackable: false, maxPct: 4),
            P(2, "B", 2, null, """{"v":1}""", """{"v":1,"effect":"PRICE_REDUCTION","type":"FIXED_AMOUNT","amount":1000}"""),
            P(3, "C", 3, null, """{"v":1}""", """{"v":1,"effect":"PAYMENT_TERM"}"""),
        };
        var r = PolicyEvaluator.Evaluate(policies, new PolicyEvaluationInput(1_000_000m, new DateOnly(2027, 6, 1), Facts("FAST"), null, Vnd));
        Assert.Equal(["APPLIED", "SKIPPED_STACK", "APPLIED"], r.Lines.Select(l => l.Result));
        Assert.Equal(40_000m, r.DiscountTotal);
        Assert.Equal("NOT_EFFECTIVE", PolicyEvaluator.Evaluate(policies,
            new PolicyEvaluationInput(1_000_000m, new DateOnly(2028, 1, 1), Facts("FAST"), null, Vnd)).Lines[0].Result);
    }

    [Fact]
    public void Manual_bounded_needs_a_value_within_bounds()
    {
        var p = new[] { P(1, "CK_TAY", 1, null, """{"v":1}""", """{"v":1,"effect":"PRICE_REDUCTION","type":"MANUAL_BOUNDED","min":{"pct":0},"max":{"pct":2}}""") };
        var input = new PolicyEvaluationInput(1_000_000_000m, new DateOnly(2027, 6, 1), Facts("FAST"), null, Vnd);
        Assert.Equal("MANUAL_NOT_ENTERED", PolicyEvaluator.Evaluate(p, input).Lines[0].Result);
        var ok = PolicyEvaluator.Evaluate(p, input with { ManualValues = new Dictionary<string, decimal> { ["CK_TAY"] = 1.5m } });
        Assert.Equal(15_000_000m, ok.DiscountTotal);
        Assert.True(ok.HasManualDiscount);
        Assert.Equal("PROP_POLICY_MANUAL_OUT_OF_BOUNDS", Assert.Throws<BusinessRuleException>(() =>
            PolicyEvaluator.Evaluate(p, input with { ManualValues = new Dictionary<string, decimal> { ["CK_TAY"] = 3m } })).Code);
    }

    [Fact]
    public void Missing_facts_make_a_leaf_false_except_exists_false()
    {
        var c = SalesPolicyDsl.ParseCondition("""{"v":1,"any":[{"fact":"agency.partnerCode","op":"in","value":["F1"]},{"fact":"agency.partnerCode","op":"exists","value":false}]}""");
        Assert.True(c.Evaluate(new Dictionary<string, object?>()));
        Assert.False(c.Evaluate(new Dictionary<string, object?> { ["agency.partnerCode"] = "F2" }));
        var path = SalesPolicyDsl.ParseCondition("""{"v":1,"fact":"property.subdivisionPath","op":"containsAny","value":["A","B"]}""");
        Assert.True(path.Evaluate(new Dictionary<string, object?> { ["property.subdivisionPath"] = new[] { "Z", "B" } }));
    }

    [Theory]
    [InlineData("""{"fact":"plan.type","op":"eq","value":"FAST"}""", "conditionJson.v")]
    [InlineData("""{"v":1,"fact":"customer.salary","op":"gt","value":1}""", "conditionJson.fact")]
    [InlineData("""{"v":1,"fact":"plan.type","op":"gt","value":"A"}""", "conditionJson.op")]
    [InlineData("""{"v":1,"fact":"deal.unitCount","op":"eq","value":"two"}""", "conditionJson.value")]
    [InlineData("""{"v":1,"fact":"date.quote","op":"between","value":["2027-03-31","2027-01-01"]}""", "conditionJson.value")]
    [InlineData("""{"v":1,"all":[]}""", "conditionJson.all")]
    [InlineData("""{"v":1,"sql":"select 1"}""", "conditionJson")]
    public void Invalid_conditions_are_rejected_with_their_path(string json, string key)
    {
        var e = Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCondition(json));
        Assert.Contains(key, e.Details!.Keys);
    }

    [Fact]
    public void Conditions_deeper_than_five_levels_are_rejected()
    {
        var json = """{"v":1,"not":{"not":{"not":{"not":{"not":{"fact":"channel","op":"eq","value":"DIRECT"}}}}}}""";
        Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCondition(json));
    }

    [Theory]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","pct":5}""", "calculationJson.base")]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"PCT_OF_BASE","base":"LIST_PRICE_EX_VAT","pct":150}""", "calculationJson.pct")]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"TIERED","base":"LIST_PRICE_EX_VAT","tierFact":"deal.unitCount","tiers":[{"from":1,"pct":1},{"from":3,"pct":2}]}""", "calculationJson.tiers")]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"FIXED_AMOUNT","amount":1,"script":"x"}""", "calculationJson.script")]
    [InlineData("""{"v":1,"effect":"PAYMENT_TERM","type":"FIXED_AMOUNT"}""", "calculationJson.type")]
    [InlineData("""{"v":1,"effect":"PRICE_REDUCTION","type":"MANUAL_BOUNDED","min":{"pct":0},"max":{"amount":5}}""", "calculationJson.max")]
    public void Invalid_calculations_are_rejected_with_their_path(string json, string key)
    {
        var e = Assert.Throws<ValidationException>(() => SalesPolicyDsl.ParseCalculation(json));
        Assert.Contains(key, e.Details!.Keys);
    }
}

/// <summary>Schedule generation and cap check against the worked example of 03 §2.6.1 (illustrative numbers, not rules).</summary>
public sealed class PaymentScheduleTests
{
    private static readonly RoundingRule Vnd = new(0, MoneyRoundingMode.AwayFromZero);

    private static readonly PlanLine[] Standard =
    [
        new(1, "Ký HĐ", "ON_SIGNING", null, null, null, "PCT_OF_PRICE_EX_VAT", 30, null, "PRINCIPAL", 0),
        new(2, "Cất nóc", "MILESTONE", null, null, "TOP_OUT", "PCT_OF_PRICE_EX_VAT", 20, null, "PRINCIPAL", 0),
        new(3, "180 ngày", "DAYS_AFTER_SIGNING", 180, null, null, "PCT_OF_PRICE_EX_VAT", 20, null, "PRINCIPAL", 0),
        new(4, "Bàn giao", "ON_HANDOVER", null, null, null, "PCT_OF_PRICE_EX_VAT", 25, null, "PRINCIPAL", 0),
        new(5, "Phí bảo trì", "ON_HANDOVER", null, null, null, "MAINTENANCE_FEE", null, null, "MAINTENANCE_FEE", 0),
        new(6, "Cấp GCN", "ON_CERTIFICATE", null, null, null, "REMAINDER", null, null, "PRINCIPAL", 0),
    ];

    private static IReadOnlyList<ScheduleItem> Example() =>
        PaymentScheduleCalculator.Generate(Standard, 3_261_750_000m, 291_175_000m, 65_235_000m, 100_000_000m, new DateOnly(2027, 3, 1), Vnd);

    [Fact]
    public void Worked_example_of_03_2_6_1_gives_the_documented_installments()
    {
        PaymentScheduleCalculator.Validate(Standard);
        var s = Example();
        Assert.Equal([965_877_500m, 710_585_000m, 710_585_000m, 888_231_250m, 65_235_000m, 177_646_250m], s.Select(i => i.AmountDue));
        Assert.Equal(163_087_500m, s[5].PrincipalExVat);
        Assert.Equal(14_558_750m, s[5].Vat);
        Assert.Equal(3_261_750_000m, s.Sum(i => i.PrincipalExVat));
        Assert.Equal(291_175_000m, s.Sum(i => i.Vat));
        Assert.Equal(new DateOnly(2027, 3, 1), s[0].DueDate);
        Assert.Equal(new DateOnly(2027, 8, 28), s[2].DueDate);
        Assert.Null(s[1].DueDate);
    }

    [Fact]
    public void Rounding_differences_go_to_the_remainder()
    {
        var lines = new PlanLine[]
        {
            new(1, "a", "ON_SIGNING", null, null, null, "PCT_OF_PRICE_INC_VAT", 33.3333m, null, "PRINCIPAL", 0),
            new(2, "b", "ON_HANDOVER", null, null, null, "FIXED_AMOUNT", null, 100_000_001m, "PRINCIPAL", 0),
            new(3, "c", "ON_CERTIFICATE", null, null, null, "REMAINDER", null, null, "PRINCIPAL", 0),
        };
        var s = PaymentScheduleCalculator.Generate(lines, 1_000_000_003m, 99_999_997m, 0m, 0m, null, Vnd);
        Assert.Equal(1_000_000_003m, s.Sum(i => i.PrincipalExVat));
        Assert.Equal(99_999_997m, s.Sum(i => i.Vat));
    }

    [Fact]
    public void Caps_are_checked_on_what_is_collected_before_each_event()
    {
        var rule = PaymentScheduleCalculator.ParseCaps(
            """{"firstPaymentMaxPct":30,"beforeHandoverMaxPct":70,"beforeCertificateMaxPct":95,"depositCountsInFirst":true,"maintenanceFeeExcluded":true,"basis":"TOTAL"}""");
        var ok = PaymentScheduleCalculator.CheckCaps(Example(), rule, 3_261_750_000m, 291_175_000m, 100_000_000m);
        Assert.True(ok.Passed);
        Assert.Equal([1_065_877_500m, 2_487_047_500m, 3_375_278_750m], ok.Limits.Select(l => l.Amount));

        var tight = PaymentScheduleCalculator.CheckCaps(Example(), rule with { BeforeHandoverMaxPct = 69 }, 3_261_750_000m, 291_175_000m, 100_000_000m);
        Assert.Equal(["BEFORE_HANDOVER"], tight.Violations);

        var ex = PaymentScheduleCalculator.CheckCaps(Example(), rule with { Basis = "PRICE_EX_VAT" }, 3_261_750_000m, 291_175_000m, 100_000_000m);
        Assert.Equal(978_525_000m, ex.Limits[0].Amount);
        Assert.True(ex.Passed);
    }

    [Fact]
    public void Template_structure_is_validated()
    {
        var noRemainder = Standard.Where(l => l.BasisType != "REMAINDER").ToList();
        Assert.Contains("lines", Assert.Throws<ValidationException>(() => PaymentScheduleCalculator.Validate(noRemainder)).Details!.Keys);
        var over = Standard.Select(l => l.SeqNo == 4 ? l with { Pct = 40 } : l).ToList();
        Assert.Throws<ValidationException>(() => PaymentScheduleCalculator.Validate(over));
        var badMilestone = Standard.Select(l => l.SeqNo == 2 ? l with { MilestoneCode = null } : l).ToList();
        Assert.Contains("lines[2]", Assert.Throws<ValidationException>(() => PaymentScheduleCalculator.Validate(badMilestone)).Details!.Keys);
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => PaymentScheduleCalculator.ParseCaps("""{"basis":"X"}""")).Code);
    }
}

/// <summary>ADR-089: due terms in words of a payment method's lines and the wording printed on documents.</summary>
public sealed class DueTermTests
{
    [Theory]
    [InlineData("ON_SIGNING", null, null, null, "Ngay khi ký Hợp đồng")]
    [InlineData("DAYS_AFTER_SIGNING", 60, null, null, "Trong vòng 60 ngày kể từ ngày ký Hợp đồng")]
    [InlineData("FIXED_DATE", null, "2027-03-31", null, "Trước ngày 31/03/2027")]
    [InlineData("MILESTONE", null, null, "Hoàn thành phần móng", "Khi hoàn thành Hoàn thành phần móng")]
    [InlineData("MILESTONE", null, null, null, "Khi hoàn thành mốc tiến độ")]
    [InlineData("ON_HANDOVER", null, null, null, "Khi Bên Mua nhận bàn giao căn hộ theo thông báo của Bên Bán")]
    [InlineData("ON_CERTIFICATE", null, null, null, "Khi Bên Bán thông báo đủ điều kiện cấp Giấy chứng nhận")]
    public void Each_trigger_has_a_suggested_due_term(string trigger, int? days, string? fixedDate, string? milestone, string expected) =>
        Assert.Equal(expected, DueTerms.Suggest(trigger, days, fixedDate is null ? null : DateOnly.Parse(fixedDate), milestone));

    /// <summary>BQ-185 (ADR-090): the tenant's phrase with placeholders; blank or unchanged from the built-in phrase = the built-in suggestion.</summary>
    [Theory]
    [InlineData(null, "DAYS_AFTER_SIGNING", 15, null, null, "Trong vòng 15 ngày kể từ ngày ký Hợp đồng")]
    [InlineData("Trong vòng {days} ngày kể từ ngày ký Hợp đồng", "DAYS_AFTER_SIGNING", 15, null, null, "Trong vòng 15 ngày kể từ ngày ký Hợp đồng")]
    [InlineData("Trước ngày {date}", "FIXED_DATE", null, null, null, "Trước ngày cố định")]
    [InlineData("Chậm nhất {days} ngày sau khi ký HĐMB", "DAYS_AFTER_SIGNING", 30, null, null, "Chậm nhất 30 ngày sau khi ký HĐMB")]
    [InlineData("Hạn chót: {date}", "FIXED_DATE", null, "2027-06-30", null, "Hạn chót: 30/06/2027")]
    [InlineData("Khi {milestone} được nghiệm thu", "MILESTONE", null, null, "Cất nóc", "Khi Cất nóc được nghiệm thu")]
    [InlineData("Khi {milestone} được nghiệm thu", "MILESTONE", null, null, null, "Khi mốc tiến độ được nghiệm thu")]
    [InlineData("Khi nhận nhà", "ON_HANDOVER", null, null, null, "Khi nhận nhà")]
    public void Due_term_follows_the_tenant_template(string? template, string trigger, int? days, string? fixedDate, string? milestone, string expected) =>
        Assert.Equal(expected, DueTerms.Render(template, trigger, days, fixedDate is null ? null : DateOnly.Parse(fixedDate), milestone));

    [Fact]
    public void Built_in_templates_render_exactly_the_built_in_suggestions()
    {
        foreach (var (trigger, template) in DueTerms.DefaultTemplates)
            Assert.Equal(DueTerms.Suggest(trigger, 7, new DateOnly(2027, 1, 2), "Móng"), DueTerms.Render(template, trigger, 7, new DateOnly(2027, 1, 2), "Móng"));
        Assert.Equal(PaymentScheduleCalculator.Triggers.OrderBy(x => x), DueTerms.DefaultTemplates.Keys.OrderBy(x => x));
    }

    [Fact]
    public void Schedule_items_carry_the_stored_wording_or_the_suggestion_for_old_lines()
    {
        var lines = new[]
        {
            new PlanLine(1, "Ký", "ON_SIGNING", null, null, null, "PCT_OF_PRICE_EX_VAT", 30, null, "PRINCIPAL", 0),
            new PlanLine(2, "Bàn giao", "ON_HANDOVER", null, null, null, "REMAINDER", null, null, "PRINCIPAL", 0, "Khi Bên Mua ký biên bản bàn giao"),
        };
        var items = PaymentScheduleCalculator.Generate(lines, 1_000_000_000m, 100_000_000m, 0m, 0m, new DateOnly(2027, 3, 1),
            new RoundingRule(0, MoneyRoundingMode.AwayFromZero));
        Assert.Equal("Ngay khi ký Hợp đồng", items[0].DueTermText);   // stored before ADR-089: the suggestion
        Assert.Equal("Khi Bên Mua ký biên bản bàn giao", items[1].DueTermText);
        Assert.Null(items[1].DueDate);
        var tooLong = lines.Select(l => l with { DueTermText = new string('x', 501) }).ToList();
        Assert.Throws<ValidationException>(() => PaymentScheduleCalculator.Validate(tooLong));
    }

    [Fact]
    public void Documents_print_the_date_when_known_otherwise_the_term_and_penalty_terms_in_words()
    {
        Assert.Equal("05/04/2027", LandBase.Modules.Contract.DueTermWording.Of(new DateOnly(2027, 4, 5), "Khi bàn giao"));
        Assert.Equal("Khi bàn giao", LandBase.Modules.Contract.DueTermWording.Of(null, "Khi bàn giao"));
        Assert.Equal("0,05%/ngày trên số tiền chậm trả", LandBase.Modules.Contract.DueTermWording.Rate("PCT_PER_DAY", 0.05m, null));
        Assert.Equal("10%/năm (365 ngày) trên số tiền chậm trả", LandBase.Modules.Contract.DueTermWording.Rate("PCT_PER_YEAR_ACT365", 10m, null));
        Assert.Equal("200.000 đồng/ngày chậm trả", LandBase.Modules.Contract.DueTermWording.Rate("FIXED_PER_DAY", null, 200_000m));
        Assert.Equal("Tối đa 8% giá trị hợp đồng", LandBase.Modules.Contract.DueTermWording.Cap("PCT_OF_CONTRACT_VALUE", 8m));
        Assert.Equal("Không giới hạn", LandBase.Modules.Contract.DueTermWording.Cap("NONE", null));
    }
}
