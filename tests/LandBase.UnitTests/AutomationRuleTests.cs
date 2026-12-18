using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Notifications;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>ADR-081: structured conditions (typed operators, AND/OR, depth 2), the closed action catalogue, templates, quiet hours, loop depth.</summary>
public sealed class AutomationRuleTests
{
    private static readonly AutomationTrigger Lead = new("LEAD_STATUS_CHANGED", "x", "CRM", AutomationTrigger.KindEvent, "Lead.StatusChanged", "crm.Lead",
    [
        new("lead_code", "Mã", AutomationFieldTypes.String),
        new("to_status", "Mới", AutomationFieldTypes.Enum, ["NEW", "CONTACTING", "QUALIFIED", "LOST"]),
        new("project_id", "Dự án", AutomationFieldTypes.Id),
        new("amount", "Tiền", AutomationFieldTypes.Number),
        new("due_date", "Hạn", AutomationFieldTypes.Date),
        new("has_phone", "Có SĐT", AutomationFieldTypes.Bool),
    ], HasCustomer: false, HasOwner: true, CanCreateTask: true);

    private static readonly AutomationTrigger WithCustomer = Lead with { HasCustomer = true };

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static readonly Dictionary<string, object?> Fields = new()
    {
        ["lead_code"] = "LD00000001", ["to_status"] = "QUALIFIED", ["project_id"] = 7L, ["amount"] = 1_500_000m, ["due_date"] = new DateOnly(2026, 12, 20),
        ["has_phone"] = true,
    };

    private static bool Eval(string json) => AutomationConditions.Evaluate(AutomationConditions.Parse(J(json), Lead), Fields, Lead);

    [Fact]
    public void And_or_groups_evaluate_typed_fields()
    {
        Assert.True(Eval("""{"op":"AND","items":[{"field":"to_status","operator":"EQ","value":"QUALIFIED"},{"field":"amount","operator":"GTE","value":1000000}]}"""));
        Assert.False(Eval("""{"op":"AND","items":[{"field":"to_status","operator":"EQ","value":"QUALIFIED"},{"field":"amount","operator":"GT","value":2000000}]}"""));
        Assert.True(Eval("""{"op":"OR","items":[{"field":"to_status","operator":"EQ","value":"LOST"},{"field":"project_id","operator":"IN","value":[3,7]}]}"""));
        Assert.True(Eval("""{"op":"AND","items":[{"field":"has_phone","operator":"EQ","value":true},{"op":"OR","items":[{"field":"due_date","operator":"LT","value":"2026-12-01"},{"field":"lead_code","operator":"CONTAINS","value":"ld0000"}]}]}"""));
        Assert.True(Eval("""{"op":"AND","items":[{"field":"to_status","operator":"NOT_IN","value":["NEW","LOST"]},{"field":"lead_code","operator":"IS_NOT_EMPTY"}]}"""));
        Assert.True(Eval("{}"));
        Assert.True(AutomationConditions.Evaluate(AutomationConditions.Parse(null, Lead), Fields, Lead));
    }

    [Fact]
    public void Conditions_are_validated_against_the_trigger()
    {
        void Bad(string json) => Assert.Throws<ValidationException>(() => AutomationConditions.Parse(J(json), Lead));
        Bad("""{"op":"AND","items":[{"field":"customer_phone","operator":"EQ","value":"x"}]}""");          // not a field of the trigger
        Bad("""{"op":"AND","items":[{"field":"to_status","operator":"GT","value":"NEW"}]}""");             // operator not allowed for ENUM
        Bad("""{"op":"AND","items":[{"field":"to_status","operator":"EQ","value":"WON"}]}""");             // not an enum value
        Bad("""{"op":"AND","items":[{"field":"amount","operator":"EQ","value":"abc"}]}""");                // not a number
        Bad("""{"op":"XOR","items":[]}""");
        Bad("""{"op":"AND","items":[{"op":"OR","items":[{"op":"AND","items":[]}]}]}""");                   // depth 3
        Bad("""{"op":"AND","items":[{"field":"lead_code","operator":"EXEC","value":"DROP TABLE"}]}""");
    }

    [Fact]
    public void Conditions_survive_the_json_round_trip_of_delayed_actions()
    {
        var parsed = AutomationConditions.Parse(J("""{"op":"AND","items":[{"field":"due_date","operator":"EQ","value":"2026-12-20"}]}"""), Lead);
        var stored = J(JsonSerializer.Serialize(AutomationValues.ForJson(Lead, Fields)));
        var roundTrip = stored.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
        Assert.True(AutomationConditions.Evaluate(parsed, roundTrip, Lead));
        Assert.True(AutomationConditions.Evaluate(AutomationConditions.Parse(J(AutomationConditions.ToJson(parsed)), Lead), roundTrip, Lead));
    }

    [Theory]
    [InlineData("APPROVE")]
    [InlineData("CHANGE_PRICE")]
    [InlineData("POST_LEDGER")]
    [InlineData("TRANSFER_MONEY")]
    [InlineData("SET_PROPERTY_STATUS")]
    [InlineData("DELETE")]
    [InlineData("SET_STATUS")]
    public void Only_safe_actions_exist(string type)
    {
        var e = Assert.Throws<BusinessRuleException>(() => AutomationActions.Parse(J($$"""[{"type":"{{type}}"}]"""), WithCustomer));
        Assert.Equal("AUTOMATION_ACTION_NOT_ALLOWED", e.Code);
        Assert.Equal(["SEND_MESSAGE", "NOTIFY", "CREATE_TASK", "SET_FIELD"], AutomationActionTypes.All);   // SET_FIELD: whitelist only (ADR-096)
    }

    [Fact]
    public void Actions_are_checked_against_the_trigger()
    {
        // No customer on the record ⇒ no message; personal fields cannot be inserted into internal texts.
        Assert.Throws<ValidationException>(() => AutomationActions.Parse(J("""[{"type":"SEND_MESSAGE","channel":"SMS","smsText":"x"}]"""), Lead));
        Assert.Throws<ValidationException>(() => AutomationActions.Parse(J("""[{"type":"NOTIFY","recipient":"OWNER","title":"{customer_name}"}]"""), Lead));
        Assert.Throws<ValidationException>(() => AutomationActions.Parse(J("""[{"type":"NOTIFY","recipient":"OWNER","title":"{phone}"}]"""), Lead));
        Assert.Throws<ValidationException>(() => AutomationActions.Parse(J("""[{"type":"NOTIFY","recipient":"OWNER","title":"x","delayMinutes":50000}]"""), Lead));
        Assert.Throws<ValidationException>(() => AutomationActions.Parse(J("""[{"type":"NOTIFY","recipient":"EVERYONE","title":"x"}]"""), Lead));
        Assert.Throws<ValidationException>(() => AutomationActions.Parse(J("[]"), Lead));
        var ok = AutomationActions.Parse(J("""
            [{"type":"SEND_MESSAGE","channel":"SMS","smsText":"Chao {customer_name}, ma {lead_code}","purpose":"marketing"},
             {"type":"NOTIFY","recipient":"OWNER_MANAGER","title":"Lead {lead_code} sang {to_status}","delayMinutes":60},
             {"type":"CREATE_TASK","subject":"Gọi lại {lead_code}","dueInHours":4}]
            """), WithCustomer);
        Assert.Equal(("MARKETING", 60, "OWNER"), (ok[0].Purpose, ok[1].DelayMinutes, ok[2].Recipient));
        Assert.Equal("Chao Lan, ma LD00000001", AutomationActions.Render(ok[0].SmsText!, WithCustomer, Fields, "Lan"));
        Assert.Equal("Lead LD00000001 sang QUALIFIED", AutomationActions.Render(ok[1].Title!, Lead, Fields));
        Assert.Equal(ok, AutomationActions.FromJson(AutomationActions.ToJson(ok)));
    }

    [Fact]
    public void Customer_messages_wait_for_daytime_and_loops_are_detected()
    {
        var at10 = new DateTime(2026, 12, 18, 3, 0, 0, DateTimeKind.Utc);            // 10:00 VN
        Assert.Equal(at10, AutomationEngine.OutsideQuietHours(at10));
        var at22 = new DateTime(2026, 12, 18, 15, 0, 0, DateTimeKind.Utc);           // 22:00 VN → 07:00 VN next day
        Assert.Equal(new DateTime(2026, 12, 19, 0, 0, 0), AutomationEngine.OutsideQuietHours(at22));
        var at5 = new DateTime(2026, 12, 17, 22, 0, 0, DateTimeKind.Utc);            // 05:00 VN → 07:00 VN same day
        Assert.Equal(new DateTime(2026, 12, 18, 0, 0, 0), AutomationEngine.OutsideQuietHours(at5));
        Assert.Equal((0, (long?)null), AutomationEngine.ChainOf("req-123"));
        Assert.Equal((1, (long?)42), AutomationEngine.ChainOf("aut:42:1"));
    }
}
