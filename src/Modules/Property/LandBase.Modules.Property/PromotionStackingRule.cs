using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>
/// PROP_PROMOTION_STACKING (ADR-083): an approved business rule (versioned, maker ≠ approver) per legal entity / project. Optional – without it
/// promotions stack as before ADR-083 (one policy per stack group, Stackable decides, SAL_DISCOUNT_APPROVAL limits the total).
/// </summary>
public static class PromotionStackingRule
{
    public const string Code = "PROP_PROMOTION_STACKING";

    /// <summary>Approval levels as in SAL_DISCOUNT_APPROVAL (variants of workflow QUOTATION_DISCOUNT).</summary>
    public static readonly string[] ApproverRoles = ["SALES_MANAGER", "SALES_DIRECTOR", "DEPUTY_GENERAL_DIRECTOR", "GENERAL_DIRECTOR", "BOARD"];

    public const string Schema = """{"type":"object","required":["onExceed"],"properties":{"maxTotalDiscountPct":{"type":"number","exclusiveMinimum":0,"maximum":100},"onExceed":{"enum":["CAP","REQUIRE_APPROVAL"]},"exceedApproverRole":{"enum":["SALES_MANAGER","SALES_DIRECTOR","DEPUTY_GENERAL_DIRECTOR","GENERAL_DIRECTOR","BOARD"]},"combinations":{"type":"array","maxItems":50,"items":{"type":"array","minItems":2,"maxItems":20,"items":{"type":"string","minLength":1,"maxLength":50}}}}}""";

    public static PromotionStacking Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            decimal? max = r.TryGetProperty("maxTotalDiscountPct", out var m) && m.ValueKind != JsonValueKind.Null ? m.GetDecimal() : null;
            if (max is not null and not (> 0 and <= 100)) throw new FormatException();
            var onExceed = r.GetProperty("onExceed").GetString();
            if (onExceed is not (PromotionStacking.Cap or PromotionStacking.RequireApproval)) throw new FormatException();
            string? role = r.TryGetProperty("exceedApproverRole", out var ro) && ro.ValueKind == JsonValueKind.String ? ro.GetString() : null;
            if (role is not null && !ApproverRoles.Contains(role)) throw new FormatException();
            if (onExceed == PromotionStacking.RequireApproval && max is not null && role is null) throw new FormatException();
            List<IReadOnlyList<string>>? combos = null;
            if (r.TryGetProperty("combinations", out var c) && c.ValueKind == JsonValueKind.Array)
                combos = c.EnumerateArray().Select(a => (IReadOnlyList<string>)a.EnumerateArray().Select(x => x.GetString()!.Trim().ToUpperInvariant()).ToList()).ToList();
            return new PromotionStacking(max, onExceed!, role, combos);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new BusinessRuleException("RULE_VALUE_INVALID", $"Giá trị quy tắc {Code} không hợp lệ.");
        }
    }
}
