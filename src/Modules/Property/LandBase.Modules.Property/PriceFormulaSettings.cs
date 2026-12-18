using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>
/// PROP_PRICE_FORMULA_SETTINGS (ADR-094, BQ-198 / BQ-199): how the price formula of a payment method may set the price, per legal entity / project.
/// Optional – not configured = the expert's recommended defaults (awaiting the business's sign-off):
///  • allowAboveListPrice = false: the formula price may not exceed the list price (PROP_PRICE_FORMULA_OUT_OF_RANGE). When true, maxAboveListPct
///    is required (ceiling of the surcharge, % of the list price) and surchargeAccounting says in words how the surcharge is booked – information
///    for the chief accountant only: nothing is posted or taxed differently by the system;
///  • countInDiscountApprovalLimit = false: the discount of the formula (beyond the sales policies) does not raise the SAL_DISCOUNT_APPROVAL tier
///    (a published, general policy); countInTotalDiscountCap = true: the total discount incl. the formula counts against the maximum total
///    discount of PROP_PROMOTION_STACKING (REQUIRE_APPROVAL → that approval level; CAP → refused, PROP_PRICE_FORMULA_ABOVE_MAX_DISCOUNT).
/// </summary>
public sealed record PriceFormulaSettings(bool AllowAboveListPrice, decimal? MaxAboveListPct, string? SurchargeAccounting,
    bool CountInDiscountApprovalLimit, bool CountInTotalDiscountCap)
{
    public const string Code = "PROP_PRICE_FORMULA_SETTINGS";

    public const string Schema = """{"type":"object","properties":{"allowAboveListPrice":{"type":"boolean"},"maxAboveListPct":{"type":"number","exclusiveMinimum":0,"maximum":100},"surchargeAccounting":{"type":"string","maxLength":1000},"countInDiscountApprovalLimit":{"type":"boolean"},"countInTotalDiscountCap":{"type":"boolean"}}}""";

    /// <summary>Not configured: the expert's recommendation (BQ-198: no price above list; BQ-199: not in the individual limit, in the total cap).</summary>
    public static readonly PriceFormulaSettings Default = new(false, null, null, false, true);

    public static PriceFormulaSettings Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            bool Bool(string name, bool fallback) => r.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? v.GetBoolean() : fallback;
            decimal? max = r.TryGetProperty("maxAboveListPct", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetDecimal() : null;
            var allow = Bool("allowAboveListPrice", Default.AllowAboveListPrice);
            if (max is not null and not (> 0 and <= 100)) throw new FormatException();
            if (allow && max is null) throw new FormatException();
            var note = r.TryGetProperty("surchargeAccounting", out var s) && s.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(s.GetString())
                ? s.GetString()!.Trim() : null;
            return new PriceFormulaSettings(allow, max, note, Bool("countInDiscountApprovalLimit", Default.CountInDiscountApprovalLimit),
                Bool("countInTotalDiscountCap", Default.CountInTotalDiscountCap));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            throw new BusinessRuleException("RULE_VALUE_INVALID", $"Giá trị quy tắc {Code} không hợp lệ (bật giá trên niêm yết thì bắt buộc nhập trần %).");
        }
    }
}
