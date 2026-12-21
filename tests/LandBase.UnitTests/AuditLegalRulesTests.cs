using LandBase.Modules.Legal;
using LandBase.Modules.Legal.Contracts;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>ADR-115: requirement kinds, project-type filter, effective level and expiry milestones (pure rules).</summary>
public sealed class AuditLegalRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 1);

    private static GateCheckState Item(string level, string code, string status = "SATISFIED", long? confirmedBy = 2) =>
        new(1, level, code, status, status == "SATISFIED" ? 10 : null, 1, confirmedBy, status == "SATISFIED" ? "VERIFIED" : null, null);

    [Fact]
    public void Kind_defaults_to_legal_mandatory_and_unknown_kinds_are_refused()
    {
        var r = SalesGateRules.ParseRequirements("""
            {"HOLD":[{"code":"invest","name":"Chủ trương"},{"code":"POLICY","name":"Chính sách","kind":"internal"},
                     {"code":"GUAR","name":"Bảo lãnh","allowNotApplicable":true,"projectTypes":["residential_apartment"]}]}
            """);
        Assert.Equal(["LEGAL_MANDATORY", "INTERNAL", "LEGAL_MANDATORY"], r.Select(x => x.Kind));
        Assert.Equal([false, true, true], r.Select(x => x.NotApplicableAllowed));
        Assert.Equal(["RESIDENTIAL_APARTMENT"], r[2].ProjectTypes!);
        Assert.Equal("LGL_GATE_RULE_INVALID", Assert.Throws<BusinessRuleException>(() =>
            SalesGateRules.ParseRequirements("""{"HOLD":[{"code":"A","name":"x","kind":"OPTIONAL"}]}""")).Code);
    }

    [Fact]
    public void A_mandatory_condition_marked_not_applicable_never_opens_the_gate()
    {
        var r = SalesGateRules.ParseRequirements("""{"HOLD":[{"code":"INVEST","name":"x"},{"code":"POLICY","name":"y","kind":"INTERNAL"}]}""");
        var gaps = SalesGateRules.Gaps("HOLD", r, [Item("HOLD", "INVEST", "NOT_APPLICABLE"), Item("HOLD", "POLICY", "NOT_APPLICABLE")], Today);
        Assert.Equal(["HOLD/INVEST:MANDATORY_NOT_APPLICABLE"], gaps.Select(g => $"{g.GateLevel}/{g.RequirementCode}:{g.Reason}"));
        Assert.Equal("CLOSED", SalesGateRules.ReadyLevel(r, [Item("HOLD", "INVEST", "NOT_APPLICABLE"), Item("HOLD", "POLICY")], Today));
        Assert.Empty(SalesGateRules.Gaps("HOLD", r, [Item("HOLD", "INVEST"), Item("HOLD", "POLICY", "NOT_APPLICABLE")], Today));
        // Even a ready dossier needs the second person's confirmation.
        Assert.Equal("CLOSED", SalesGateRules.ReadyLevel(r, [Item("HOLD", "INVEST", confirmedBy: null), Item("HOLD", "POLICY")], Today));
    }

    [Fact]
    public void A_level_the_rule_does_not_declare_is_never_ready()
    {
        var holdOnly = SalesGateRules.ParseRequirements("""{"HOLD":[{"code":"A","name":"x"}]}""");
        Assert.Equal("HOLD", SalesGateRules.ReadyLevel(holdOnly, [Item("HOLD", "A")], Today));
        Assert.Equal(["DEPOSIT/*:LEVEL_NOT_CONFIGURED", "CONTRACT/*:LEVEL_NOT_CONFIGURED"],
            SalesGateRules.Gaps("CONTRACT", holdOnly, [Item("HOLD", "A")], Today).Select(g => $"{g.GateLevel}/{g.RequirementCode}:{g.Reason}"));
        // An explicitly empty level is a conscious decision of the approved rule; the project-type filter keeps the declared levels.
        var explicitEmpty = SalesGateRules.ParseRequirements("""{"HOLD":[{"code":"A","name":"x"}],"DEPOSIT":[],"CONTRACT":[{"code":"B","name":"y","projectTypes":["LAND_PLOT"]}]}""");
        Assert.Equal("CONTRACT", SalesGateRules.ReadyLevel(SalesGateRules.Applicable(explicitEmpty, "APARTMENT"), [Item("HOLD", "A")], Today));
    }

    [Fact]
    public void Project_type_filter_and_effective_level()
    {
        var r = SalesGateRules.ParseRequirements("""{"HOLD":[{"code":"A","name":"x"},{"code":"B","name":"y","projectTypes":["LAND_PLOT"]}]}""");
        Assert.Equal(["A"], SalesGateRules.Applicable(r, "RESIDENTIAL_APARTMENT").Select(x => x.Code));
        Assert.Equal(["A", "B"], SalesGateRules.Applicable(r, "LAND_PLOT").Select(x => x.Code));
        Assert.Equal(["A"], SalesGateRules.Applicable(r, null).Select(x => x.Code));
        Assert.Equal("HOLD", SalesGateRules.EffectiveLevel("DEPOSIT", "HOLD"));
        Assert.Equal("HOLD", SalesGateRules.EffectiveLevel("HOLD", "CONTRACT"));   // never above the approved decision
        Assert.Equal("CLOSED", SalesGateRules.EffectiveLevel("CLOSED", "CONTRACT"));
        var e = new SalesEligibility(1, 1, "DEPOSIT", "HOLD", "HOLD", true, []);
        Assert.True(e.Allows("HOLD"));
        Assert.False(e.Allows("DEPOSIT"));
        Assert.False(e.Allows("CLOSED"));
    }

    [Fact]
    public void Expiry_milestones()
    {
        var days = LegalExpiryAlerter.ParseDays("""{"daysBefore":[7,90,30]}""");
        Assert.Equal([90, 30, 7], days);
        Assert.Equal([30], LegalExpiryAlerter.ParseDays(null));
        Assert.Equal("RESTRICT", LegalExpiryAlerter.ParseOnLapse(null));
        Assert.Equal("RESTRICT", LegalExpiryAlerter.ParseOnLapse("""{"daysBefore":[30]}"""));
        Assert.Equal("WARN", LegalExpiryAlerter.ParseOnLapse("""{"daysBefore":[30],"onLapse":"WARN"}"""));
        Assert.Null(LegalExpiryAlerter.AlertKey(Today.AddDays(91), Today, days));
        Assert.Equal("D90", LegalExpiryAlerter.AlertKey(Today.AddDays(90), Today, days));
        Assert.Equal("D30", LegalExpiryAlerter.AlertKey(Today.AddDays(12), Today, days));
        Assert.Equal("D7", LegalExpiryAlerter.AlertKey(Today, Today, days));
        Assert.Equal("EXPIRED", LegalExpiryAlerter.AlertKey(Today.AddDays(-1), Today, days));
    }
}
