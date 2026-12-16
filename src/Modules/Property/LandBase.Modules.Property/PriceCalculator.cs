using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>Approved rule values the calculator needs (02 §2.1). Parsed from the rule versions in force at the version's effective date.</summary>
public sealed record VatRule(decimal RatePct, string LandDeductionMethod);
public sealed record MaintenanceRule(decimal PctOfPriceExVat);
public sealed record RoundingRule(int Decimals, MoneyRoundingMode Mode);

/// <summary>What the pricer enters for one property.</summary>
public sealed record PriceLineInput(long PropertyId, decimal? UnitPriceExVat, decimal? PriceExVat, decimal? LandValueDeductible, string? Note,
    JsonElement? Factors);

/// <summary>Property facts the price depends on.</summary>
public sealed record PricedProperty(long Id, long PropertyTypeId, string PriceAreaBasis, decimal? NetAreaM2, decimal? GrossAreaM2, decimal? LandAreaM2,
    decimal? FloorAreaM2);

public sealed record PriceLine(long PropertyId, decimal? UnitPriceExVat, decimal PriceExVat, decimal LandValueDeductible, decimal VatBase,
    decimal VatAmount, decimal PriceIncVat, decimal MaintenanceFee, decimal TotalPrice);

/// <summary>
/// Price of one property (02 §2.1, ADR-005 – every rate comes from an approved rule, nothing is hard-coded):
///   PriceExVat     = entered, or UnitPriceExVat × area of the property's price-area basis (LUMPSUM: entered only), rounded;
///   VatBase        = PriceExVat − LandValueDeductible (land-use value deductible from the VAT base, entered per line only when TAX_VAT says
///                    landDeductionMethod = PER_LINE_INPUT; NONE ⇒ 0);
///   VatAmount      = round(VatBase × TAX_VAT.ratePct %);
///   MaintenanceFee = round(PriceExVat × MAINTENANCE_FUND.pctOfPriceExVat %);
///   PriceIncVat    = PriceExVat + VatAmount;  TotalPrice = PriceIncVat + MaintenanceFee.
/// Every amount is rounded on the line with PRICE_ROUNDING (each property is sold on its own; level TOTAL changes nothing for one line).
/// The same identities are CHECK constraints of prop.PriceListLine.
/// </summary>
public static class PriceCalculator
{
    public const string LandDeductionNone = "NONE";
    public const string LandDeductionPerLine = "PER_LINE_INPUT";

    public static PriceLine Calculate(PriceLineInput input, PricedProperty property, VatRule vat, MaintenanceRule maintenance, RoundingRule rounding)
    {
        decimal R(decimal v) => MoneyMath.Round(v, rounding.Decimals, rounding.Mode);

        if (input.UnitPriceExVat is not null && input.PriceExVat is not null)
            throw ValidationException.For("priceExVat", "Nhập đơn giá/m² hoặc giá trước thuế, không nhập cả hai.");
        decimal priceExVat;
        if (input.UnitPriceExVat is { } unit)
        {
            if (unit <= 0) throw ValidationException.For("unitPriceExVat", "Đơn giá phải lớn hơn 0.");
            if (property.PriceAreaBasis == "LUMPSUM")
                throw ValidationException.For("unitPriceExVat", "Sản phẩm tính giá trọn gói: nhập giá trước thuế, không nhập đơn giá/m².");
            var area = AreaOf(property) ?? throw new BusinessRuleException("PROP_PRICE_AREA_MISSING",
                $"Sản phẩm chưa có diện tích theo cơ sở tính giá {property.PriceAreaBasis}.");
            priceExVat = R(unit * area);
        }
        else priceExVat = R(input.PriceExVat ?? throw ValidationException.For("priceExVat", "Bắt buộc: giá trước thuế hoặc đơn giá/m²."));
        if (priceExVat <= 0) throw ValidationException.For("priceExVat", "Giá phải lớn hơn 0.");

        var land = R(input.LandValueDeductible ?? 0m);
        if (vat.LandDeductionMethod == LandDeductionNone && land != 0)
            throw ValidationException.For("landValueDeductible", "Quy tắc thuế GTGT không cho trừ giá trị đất trên từng dòng.");
        if (land < 0 || land > priceExVat)
            throw ValidationException.For("landValueDeductible", "Giá trị đất được trừ phải từ 0 đến giá trước thuế.");

        var vatBase = priceExVat - land;
        var vatAmount = R(MoneyMath.Percent(vatBase, vat.RatePct));
        var maintenanceFee = R(MoneyMath.Percent(priceExVat, maintenance.PctOfPriceExVat));
        var incVat = priceExVat + vatAmount;
        return new PriceLine(input.PropertyId, input.UnitPriceExVat, priceExVat, land, vatBase, vatAmount, incVat, maintenanceFee, incVat + maintenanceFee);
    }

    public static decimal? AreaOf(PricedProperty p) => p.PriceAreaBasis switch
    {
        "NET" => p.NetAreaM2,
        "GROSS" => p.GrossAreaM2,
        "LAND" => p.LandAreaM2,
        "FLOOR" => p.FloorAreaM2,
        _ => null,
    } is { } a && a > 0 ? a : null;

    public static VatRule ParseVat(string json)
    {
        using var d = JsonDocument.Parse(json);
        var rate = d.RootElement.TryGetProperty("ratePct", out var r) && r.TryGetDecimal(out var v) ? v : -1;
        var method = d.RootElement.TryGetProperty("landDeductionMethod", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : "";
        if (rate is < 0 or > 100 || method is not (LandDeductionNone or LandDeductionPerLine))
            throw new BusinessRuleException("RULE_VALUE_INVALID", "Giá trị quy tắc TAX_VAT không hợp lệ.");
        return new VatRule(rate, method);
    }

    public static MaintenanceRule ParseMaintenance(string json)
    {
        using var d = JsonDocument.Parse(json);
        var pct = d.RootElement.TryGetProperty("pctOfPriceExVat", out var p) && p.TryGetDecimal(out var v) ? v : -1;
        if (pct is < 0 or > 100) throw new BusinessRuleException("RULE_VALUE_INVALID", "Giá trị quy tắc MAINTENANCE_FUND không hợp lệ.");
        return new MaintenanceRule(pct);
    }

    public static RoundingRule ParseRounding(string json)
    {
        using var d = JsonDocument.Parse(json);
        var decimals = d.RootElement.TryGetProperty("decimals", out var x) && x.TryGetInt32(out var n) ? n : -1;
        var mode = d.RootElement.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        if (decimals is < 0 or > 4) throw new BusinessRuleException("RULE_VALUE_INVALID", "Giá trị quy tắc PRICE_ROUNDING không hợp lệ.");
        return new RoundingRule(decimals, mode switch
        {
            "AWAY_FROM_ZERO" => MoneyRoundingMode.AwayFromZero,
            "TO_EVEN" => MoneyRoundingMode.ToEven,
            "DOWN" => MoneyRoundingMode.Down,
            "UP" => MoneyRoundingMode.Up,
            _ => throw new BusinessRuleException("RULE_VALUE_INVALID", "Giá trị quy tắc PRICE_ROUNDING không hợp lệ."),
        });
    }
}
