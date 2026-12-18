using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Property;

/// <summary>
/// System fields the formula engine may read from M06 (ADR-091): product data and the payment method (for "giá theo phương thức thanh toán").
/// The list is fixed here – a tenant binds a variable to one of these keys, never writes SQL. Reads go through the caller's row-level security.
/// </summary>
internal sealed class PropertyFormulaFields(IDbSession db) : RepositoryBase(db), IFormulaFieldSource
{
    public const string Property = "PROPERTY";
    public const string PaymentPlan = "PAYMENT_PLAN";
    /// <summary>The quotation being priced (ADR-092): values come with the evaluation request; nothing is read for this entity.</summary>
    public const string Quote = "QUOTE";

    public IReadOnlyList<FormulaSystemField> Fields { get; } =
    [
        new($"{Property}.NET_AREA_M2", Property, "Diện tích thông thủy", "DECIMAL", "m2", "M06"),
        new($"{Property}.GROSS_AREA_M2", Property, "Diện tích tim tường", "DECIMAL", "m2", "M06"),
        new($"{Property}.LAND_AREA_M2", Property, "Diện tích đất", "DECIMAL", "m2", "M06"),
        new($"{Property}.FLOOR_AREA_M2", Property, "Diện tích sàn", "DECIMAL", "m2", "M06"),
        new($"{Property}.PROPERTY_TYPE_CODE", Property, "Mã loại sản phẩm", "STRING", null, "M06"),
        new($"{Property}.PROPERTY_CATEGORY", Property, "Nhóm loại sản phẩm (APARTMENT, VILLA, LAND_PLOT…)", "STRING", null, "M06"),
        new($"{Property}.LAND_USE_TERM", Property, "Thời hạn sử dụng đất (LONG_TERM / FIXED_TERM)", "STRING", null, "M06"),
        new($"{Property}.LAND_USE_EXPIRY", Property, "Ngày hết hạn sử dụng đất", "DATE", null, "M06"),
        new($"{Property}.LIST_PRICE_EX_VAT", Property, "Giá chưa VAT trên bảng giá đang áp dụng", "DECIMAL", "VND", "M06"),
        new($"{Property}.LAND_VALUE_DEDUCTIBLE", Property, "Giá trị đất được trừ ghi trên bảng giá đang áp dụng", "DECIMAL", "VND", "M06"),
        new($"{PaymentPlan}.PLAN_CODE", PaymentPlan, "Mã phương thức thanh toán", "STRING", null, "M06"),
        new($"{PaymentPlan}.PLAN_TYPE", PaymentPlan, "Loại phương thức thanh toán (STANDARD, FAST, BANK_LOAN, CUSTOM)", "STRING", null, "M06"),
        // ADR-092: values of the quotation being priced, given by the quotation calculator to the payment method's price formula (not read here).
        new(QuotationPricing.QuoteListPrice, Quote, "Báo giá: giá niêm yết chưa VAT của dòng bảng giá dùng để tính", "DECIMAL", "VND", "M06"),
        new(QuotationPricing.QuotePolicyDiscount, Quote, "Báo giá: tổng chiết khấu theo chính sách bán hàng (trước công thức)", "DECIMAL", "VND", "M06"),
        new(QuotationPricing.QuotePolicyNet, Quote, "Báo giá: giá sau chiết khấu chính sách, chưa VAT (trước công thức)", "DECIMAL", "VND", "M06"),
        new(QuotationPricing.QuoteDate, Quote, "Báo giá: ngày tính giá", "DATE", null, "M06"),
        new(QuotationPricing.QuoteLandValue, Quote, "Báo giá: tiền đất (giá trị đất được trừ) của sản phẩm trên dòng bảng giá dùng để tính", "DECIMAL", "VND", "M06"),
    ];

    public async Task<IReadOnlyDictionary<string, object?>> ResolveAsync(string entityType, long entityId, IReadOnlyCollection<string> keys,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (entityType == Property)
        {
            var p = await FirstAsync<PropertyFacts>("""
                SELECT p.NetAreaM2, p.GrossAreaM2, p.LandAreaM2, p.FloorAreaM2, t.TypeCode, t.Category, p.LandUseTerm, p.LandUseExpiry,
                       (SELECT TOP (1) l.PriceExVat FROM prop.PriceListLine l JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId
                        WHERE l.PropertyId = p.Id AND v.Status = 'ACTIVE' AND v.IsDeleted = 0 ORDER BY v.ActivatedAt DESC) AS ListPriceExVat,
                       (SELECT TOP (1) l.LandValueDeductible FROM prop.PriceListLine l JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId
                        WHERE l.PropertyId = p.Id AND v.Status = 'ACTIVE' AND v.IsDeleted = 0 ORDER BY v.ActivatedAt DESC) AS LandValueDeductible
                FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId
                WHERE p.Id = @entityId AND p.IsDeleted = 0;
                """, new { entityId });
            if (p is null) return result;
            var all = new Dictionary<string, object?>
            {
                [$"{Property}.NET_AREA_M2"] = p.NetAreaM2, [$"{Property}.GROSS_AREA_M2"] = p.GrossAreaM2, [$"{Property}.LAND_AREA_M2"] = p.LandAreaM2,
                [$"{Property}.FLOOR_AREA_M2"] = p.FloorAreaM2, [$"{Property}.PROPERTY_TYPE_CODE"] = p.TypeCode, [$"{Property}.PROPERTY_CATEGORY"] = p.Category,
                [$"{Property}.LAND_USE_TERM"] = p.LandUseTerm, [$"{Property}.LAND_USE_EXPIRY"] = p.LandUseExpiry,
                [$"{Property}.LIST_PRICE_EX_VAT"] = p.ListPriceExVat, [$"{Property}.LAND_VALUE_DEDUCTIBLE"] = p.LandValueDeductible,
            };
            foreach (var k in keys) if (all.TryGetValue(k, out var v)) result[k] = v;
        }
        else if (entityType == PaymentPlan)
        {
            var m = await FirstAsync<(string PlanCode, string PlanType)?>(
                "SELECT PlanCode, PlanType FROM prop.PaymentPlanTemplate WHERE Id = @entityId AND IsDeleted = 0;", new { entityId });
            if (m is null) return result;
            foreach (var k in keys)
                if (k == $"{PaymentPlan}.PLAN_CODE") result[k] = m.Value.PlanCode;
                else if (k == $"{PaymentPlan}.PLAN_TYPE") result[k] = m.Value.PlanType;
        }
        return result;
    }

    private sealed record PropertyFacts(decimal? NetAreaM2, decimal? GrossAreaM2, decimal? LandAreaM2, decimal? FloorAreaM2, string TypeCode, string Category,
        string? LandUseTerm, DateOnly? LandUseExpiry, decimal? ListPriceExVat, decimal? LandValueDeductible);
}
