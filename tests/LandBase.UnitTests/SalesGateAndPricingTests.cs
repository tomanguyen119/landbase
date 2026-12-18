using LandBase.Modules.Legal;
using LandBase.Modules.Property;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

public sealed class SalesGateRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 1);

    private static readonly IReadOnlyList<GateRequirement> Requirements = SalesGateRules.ParseRequirements(
        """{"HOLD":[{"code":"invest","name":"Chủ trương"}],"DEPOSIT":[{"code":"BUILD","name":"GPXD"},{"code":"FOUND","name":"Nghiệm thu móng"}]}""");

    private static GateCheckState Item(string level, string code, string status = "SATISFIED", long? confirmedBy = 2, string? docStatus = "VERIFIED",
        DateOnly? expiry = null) =>
        new(1, level, code, status, status == "SATISFIED" ? 10 : null, 1, confirmedBy, status == "SATISFIED" ? docStatus : null, expiry);

    [Fact]
    public void Requirements_are_parsed_upper_cased_and_validated()
    {
        Assert.Equal(["HOLD/INVEST", "DEPOSIT/BUILD", "DEPOSIT/FOUND"], Requirements.Select(r => $"{r.GateLevel}/{r.Code}"));
        Assert.Equal("LGL_GATE_RULE_INVALID", Assert.Throws<BusinessRuleException>(() =>
            SalesGateRules.ParseRequirements("""{"SOLD":[]}""")).Code);
        Assert.Equal("LGL_GATE_RULE_INVALID", Assert.Throws<BusinessRuleException>(() =>
            SalesGateRules.ParseRequirements("""{"HOLD":[{"code":"A","name":"x"},{"code":"a","name":"y"}]}""")).Code);
    }

    [Fact]
    public void Levels_are_cumulative_and_every_item_needs_a_valid_document_and_a_second_person()
    {
        var hold = Item("HOLD", "INVEST");
        Assert.Empty(SalesGateRules.Gaps("HOLD", Requirements, [hold], Today));
        Assert.Equal(["DEPOSIT/BUILD:MISSING", "DEPOSIT/FOUND:MISSING"],
            SalesGateRules.Gaps("DEPOSIT", Requirements, [hold], Today).Select(g => $"{g.GateLevel}/{g.RequirementCode}:{g.Reason}"));
        Assert.Equal("HOLD", SalesGateRules.ReadyLevel(Requirements, [hold], Today));

        Assert.Equal("NOT_CONFIRMED", SalesGateRules.ItemProblem(Item("HOLD", "INVEST", confirmedBy: null), Today));
        Assert.Equal("PENDING", SalesGateRules.ItemProblem(Item("HOLD", "INVEST", status: "PENDING", confirmedBy: null), Today));
        Assert.Equal("REJECTED", SalesGateRules.ItemProblem(Item("HOLD", "INVEST", status: "REJECTED"), Today));
        Assert.Equal("DOCUMENT_NOT_VERIFIED", SalesGateRules.ItemProblem(Item("HOLD", "INVEST", docStatus: "REVOKED"), Today));
        Assert.Equal("DOCUMENT_EXPIRED", SalesGateRules.ItemProblem(Item("HOLD", "INVEST", expiry: Today.AddDays(-1)), Today));
        Assert.Null(SalesGateRules.ItemProblem(Item("HOLD", "INVEST", expiry: Today), Today));
        Assert.Null(SalesGateRules.ItemProblem(Item("DEPOSIT", "FOUND", status: "NOT_APPLICABLE"), Today));
        Assert.Equal("CLOSED", SalesGateRules.ReadyLevel(Requirements, [], Today));
    }

    [Fact]
    public void Snapshot_is_canonical_and_changes_with_the_evidence()
    {
        var a = SalesGateRules.Snapshot("DEPOSIT", Requirements, [Item("DEPOSIT", "FOUND"), Item("DEPOSIT", "BUILD"), Item("HOLD", "INVEST")]);
        var b = SalesGateRules.Snapshot("DEPOSIT", Requirements, [Item("HOLD", "INVEST"), Item("DEPOSIT", "BUILD"), Item("DEPOSIT", "FOUND")]);
        Assert.Equal(a, b);
        Assert.NotEqual(a, SalesGateRules.Snapshot("DEPOSIT", Requirements,
            [Item("HOLD", "INVEST", confirmedBy: 3), Item("DEPOSIT", "BUILD"), Item("DEPOSIT", "FOUND")]));
        Assert.DoesNotContain("BUILD", SalesGateRules.Snapshot("HOLD", Requirements, [Item("HOLD", "INVEST")]));
    }
}

public sealed class PriceCalculatorTests
{
    private static readonly VatRule Vat = new(10m, PriceCalculator.LandDeductionPerLine);
    private static readonly MaintenanceRule Fund = new(2m);
    private static readonly RoundingRule Vnd = new(0, MoneyRoundingMode.AwayFromZero);
    private static PricedProperty Apt(string basis = "NET", decimal? net = 75.5m) => new(1, 7, basis, net, 82m, null, null);

    [Fact]
    public void Unit_price_times_area_with_land_deduction_vat_and_maintenance()
    {
        var l = PriceCalculator.Calculate(new(1, 50_000_000m, null, 500_000_000m, null, null), Apt(), Vat, Fund, Vnd);
        Assert.Equal(3_775_000_000m, l.PriceExVat);
        Assert.Equal(3_275_000_000m, l.VatBase);
        Assert.Equal(327_500_000m, l.VatAmount);
        Assert.Equal(4_102_500_000m, l.PriceIncVat);
        Assert.Equal(75_500_000m, l.MaintenanceFee);
        Assert.Equal(4_178_000_000m, l.TotalPrice);
        // GROSS basis uses the gross area.
        Assert.Equal(4_100_000_000m, PriceCalculator.Calculate(new(1, 50_000_000m, null, null, null, null), Apt("GROSS"), Vat, Fund, Vnd).PriceExVat);
    }

    [Fact]
    public void Amounts_are_rounded_with_the_configured_rule()
    {
        var odd = new PriceLineInput(1, null, 1_234_567_891m, null, null, null);
        Assert.Equal(123_456_789m, PriceCalculator.Calculate(odd, Apt(), Vat, Fund, Vnd).VatAmount); // 123 456 789.1
        Assert.Equal(123_456_790m, PriceCalculator.Calculate(odd, Apt(), Vat, Fund, new RoundingRule(0, MoneyRoundingMode.Up)).VatAmount);
        var l = PriceCalculator.Calculate(new(1, 33_333_333m, null, null, null, null), Apt(net: 3m), Vat, Fund, Vnd);
        Assert.Equal(l.PriceExVat + l.VatAmount + l.MaintenanceFee, l.TotalPrice);
    }

    [Fact]
    public void Inputs_are_validated_against_the_rules()
    {
        Assert.Throws<ValidationException>(() => PriceCalculator.Calculate(new(1, 1m, 1m, null, null, null), Apt(), Vat, Fund, Vnd));
        Assert.Throws<ValidationException>(() => PriceCalculator.Calculate(new(1, 50m, null, null, null, null), Apt("LUMPSUM"), Vat, Fund, Vnd));
        Assert.Equal("PROP_PRICE_AREA_MISSING", Assert.Throws<BusinessRuleException>(() =>
            PriceCalculator.Calculate(new(1, 50m, null, null, null, null), Apt(net: null), Vat, Fund, Vnd)).Code);
        Assert.Throws<ValidationException>(() => PriceCalculator.Calculate(new(1, null, 100m, 1m, null, null), Apt(),
            Vat with { LandDeductionMethod = PriceCalculator.LandDeductionNone }, Fund, Vnd));
        Assert.Throws<ValidationException>(() => PriceCalculator.Calculate(new(1, null, 100m, 101m, null, null), Apt(), Vat, Fund, Vnd));
        Assert.Equal(100m, PriceCalculator.Calculate(new(1, null, 100m, null, null, null), Apt("LUMPSUM"), Vat, Fund, Vnd).PriceExVat);
    }

    [Fact]
    public void Rule_values_are_parsed_strictly()
    {
        Assert.Equal(new VatRule(8m, "NONE"), PriceCalculator.ParseVat("""{"ratePct":8,"landDeductionMethod":"NONE"}"""));
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => PriceCalculator.ParseVat("""{"ratePct":10}""")).Code);
        Assert.Equal(new MaintenanceRule(0m), PriceCalculator.ParseMaintenance("""{"pctOfPriceExVat":0}"""));
        Assert.Equal(new RoundingRule(0, MoneyRoundingMode.ToEven),
            PriceCalculator.ParseRounding("""{"currency":"VND","decimals":0,"mode":"TO_EVEN","level":"TOTAL"}"""));
        Assert.Throws<BusinessRuleException>(() => PriceCalculator.ParseRounding("""{"decimals":0,"mode":"SOMETIMES"}"""));
    }
}

public sealed class SalesGateRequirementsSchemaTests
{
    [Theory]
    [InlineData("""{"HOLD":[]}""")]
    [InlineData("""{"DEPOSIT":[{"code":"A","name":"Giấy A"}]}""")]
    [InlineData("""{}""")]
    public void A_rule_without_any_HOLD_document_is_refused_when_saved(string value) =>
        Assert.Equal("RULE_SCHEMA_INVALID", Assert.Throws<LandBase.SharedKernel.BusinessRuleException>(
            () => LandBase.Platform.Rules.RuleValueSchema.EnsureValid(LandBase.Modules.Legal.SalesGateRules.RequirementsSchemaJson, value)).Code);

    [Fact]
    public void A_rule_with_HOLD_documents_is_accepted() =>
        LandBase.Platform.Rules.RuleValueSchema.EnsureValid(LandBase.Modules.Legal.SalesGateRules.RequirementsSchemaJson,
            """{"HOLD":[{"code":"INVEST","name":"Chủ trương đầu tư"}],"DEPOSIT":[]}""");
}
