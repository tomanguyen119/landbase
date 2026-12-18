using System.Globalization;
using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency.Commission;

/// <summary>
/// Commission bases offered by the rule builder (ADR-076): only components really stored on the accepted quotation of the deal (the sale contract copies
/// them unchanged, 03 §2.7). Land use value is stored as <c>LandValueDeductible</c>, the maintenance fund as <c>MaintenanceFee</c>; nothing else is
/// split out, so no other base is offered. Every amount is before VAT unless the base name says INC_VAT / TOTAL.
/// </summary>
public static class CommissionBases
{
    /// <summary>List price before VAT, before discounts (Quotation.PriceExVat).</summary>
    public const string ListPriceExVat = "LIST_PRICE_EX_VAT";
    /// <summary>Net price before VAT after discounts (NetPriceExVat = PriceExVat − DiscountTotal) – the contract value before VAT.</summary>
    public const string NetPriceExVat = "NET_PRICE_EX_VAT";
    /// <summary>Net price before VAT minus the deductible land use value (NetPriceExVat − LandValueDeductible).</summary>
    public const string NetPriceExVatExLand = "NET_PRICE_EX_VAT_EX_LAND";
    /// <summary>Net price including VAT, without the maintenance fund (NetPriceExVat + VatAmount = contract value incl. VAT).</summary>
    public const string NetPriceIncVat = "NET_PRICE_INC_VAT";
    /// <summary>Everything the customer pays: net price + VAT + maintenance fund (Quotation.TotalPrice).</summary>
    public const string TotalPrice = "TOTAL_PRICE";

    public static readonly string[] All = [ListPriceExVat, NetPriceExVat, NetPriceExVatExLand, NetPriceIncVat, TotalPrice];
}

public static class CommissionTriggers
{
    public const string DepositPaid = "DEPOSIT_PAID";
    public const string ContractSigned = "CONTRACT_SIGNED";
    public const string PaidPct = "PAID_PCT";
    public const string HandoverCompleted = "HANDOVER_COMPLETED";
    public static readonly string[] All = [DepositPaid, ContractSigned, PaidPct, HandoverCompleted];
}

public sealed record CommissionScope(long[] ProjectIds, string[] PropertyTypes, long[] PartnerIds, long[] DistributionContractIds)
{
    public const string SalesChannel = "AGENCY";
}

public sealed record TierBand(decimal From, decimal Pct);
public sealed record CommissionComponent(string Type, decimal? Pct, decimal? Amount, IReadOnlyDictionary<string, decimal>? ByPropertyType, string? Measure,
    string? Mode, IReadOnlyList<TierBand>? Tiers, decimal? Threshold);
public sealed record CommissionOverride(long? ProjectId, string? PropertyType, decimal? Pct, decimal? FixedAmount);
public sealed record CommissionPeriod(string CountOn, string Kind, DateOnly? From, DateOnly? To);
public sealed record CommissionRules(string Base, IReadOnlyList<CommissionComponent> Components, IReadOnlyList<CommissionOverride> Overrides,
    decimal? CapPerTransaction, decimal? CapPerPeriod, CommissionPeriod? Period, string RoundingMode, int RoundingUnit)
{
    public bool NeedsPeriod => Components.Any(c => c.Type is "TIERED" or "BONUS") || CapPerPeriod is not null;
}
public sealed record CommissionStage(string Trigger, decimal? PaidPct, decimal Pct)
{
    /// <summary>Stable identity of the stage across policy versions and unit swaps, e.g. DEPOSIT_PAID or PAID_PCT_30.</summary>
    public string Key => Trigger == CommissionTriggers.PaidPct ? $"PAID_PCT_{PaidPct!.Value.ToString("0.##", CultureInfo.InvariantCulture)}" : Trigger;
}

/// <summary>
/// Parses and validates the structured JSON of a commission policy (ADR-076). Same idea as the sales policy DSL: a closed set of fields and values,
/// every number bounded, no free-text formula; anything else is a VALIDATION_ERROR on the field path.
/// </summary>
public static class CommissionConfig
{
    public static readonly string[] ComponentTypes = ["PERCENT", "FIXED", "TIERED", "BONUS"];
    public static readonly string[] Measures = ["UNITS", "REVENUE"];
    public static readonly string[] TierModes = ["WHOLE", "MARGINAL"];
    public static readonly string[] PeriodKinds = ["MONTH", "QUARTER", "CUSTOM"];
    public static readonly string[] CountOn = [CommissionTriggers.DepositPaid, CommissionTriggers.ContractSigned];
    public static readonly string[] RoundingModes = ["DOWN", "HALF_UP"];
    public static readonly int[] RoundingUnits = [1, 10, 100, 1000];
    public static readonly string[] ClawbackModes = ["NONE", "REVERSE_UNEARNED", "REVERSE_ALL"];
    private const decimal MaxMoney = 1_000_000_000_000m;

    public static CommissionScope ParseScope(string json, string field = "scope") => Read(json, field, e => ParseScope(e, field));

    public static CommissionScope ParseScope(JsonElement e, string field)
    {
        Obj(e, field, "projectIds", "propertyTypes", "partnerIds", "distributionContractIds", "salesChannel");
        if (e.TryGetProperty("salesChannel", out var ch) && ch.ValueKind != JsonValueKind.Null
            && (ch.ValueKind != JsonValueKind.String || ch.GetString() != CommissionScope.SalesChannel))
            throw V($"{field}.salesChannel", "Hoa hồng đại lý chỉ áp dụng cho kênh AGENCY.");
        return new CommissionScope(Ids(e, field, "projectIds"), Codes(e, field, "propertyTypes"), Ids(e, field, "partnerIds"),
            Ids(e, field, "distributionContractIds"));
    }

    public static CommissionRules ParseRules(string json, string field = "rules") => Read(json, field, e => ParseRules(e, field));

    public static CommissionRules ParseRules(JsonElement e, string field)
    {
        Obj(e, field, "base", "components", "overrides", "caps", "period", "rounding");
        var @base = Enum(e, field, "base", CommissionBases.All, required: true)!;
        if (!e.TryGetProperty("components", out var comps) || comps.ValueKind != JsonValueKind.Array || comps.GetArrayLength() is 0 or > 10)
            throw V($"{field}.components", "Từ 1 đến 10 hình thức tính.");
        var components = new List<CommissionComponent>();
        var i = 0;
        foreach (var c in comps.EnumerateArray())
        {
            var f = $"{field}.components[{i++}]";
            if (c.ValueKind != JsonValueKind.Object) throw V(f, "Phải là đối tượng.");
            var type = Enum(c, f, "type", ComponentTypes, required: true)!;
            switch (type)
            {
                case "PERCENT":
                    Obj(c, f, "type", "pct");
                    components.Add(new(type, Num(c, f, "pct", 0, 100, true), null, null, null, null, null, null));
                    break;
                case "FIXED":
                {
                    Obj(c, f, "type", "amount", "byPropertyType");
                    Dictionary<string, decimal>? byType = null;
                    if (c.TryGetProperty("byPropertyType", out var bt) && bt.ValueKind != JsonValueKind.Null)
                    {
                        if (bt.ValueKind != JsonValueKind.Object) throw V($"{f}.byPropertyType", "Phải là đối tượng {mã loại sản phẩm: số tiền}.");
                        byType = new Dictionary<string, decimal>(StringComparer.Ordinal);
                        foreach (var p in bt.EnumerateObject())
                        {
                            var code = Code(p.Name, $"{f}.byPropertyType");
                            if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetDecimal(out var a) || a < 0 || a > MaxMoney || a != decimal.Round(a))
                                throw V($"{f}.byPropertyType.{p.Name}", "Số tiền (đồng) từ 0.");
                            byType[code] = a;
                        }
                    }
                    components.Add(new(type, null, Money(c, f, "amount", true), byType, null, null, null, null));
                    break;
                }
                case "TIERED":
                {
                    Obj(c, f, "type", "measure", "mode", "tiers");
                    var measure = Enum(c, f, "measure", Measures, true)!;
                    var mode = Enum(c, f, "mode", TierModes, true)!;
                    if (!c.TryGetProperty("tiers", out var ts) || ts.ValueKind != JsonValueKind.Array || ts.GetArrayLength() is 0 or > 20)
                        throw V($"{f}.tiers", "Từ 1 đến 20 bậc.");
                    var tiers = new List<TierBand>();
                    var k = 0;
                    foreach (var t in ts.EnumerateArray())
                    {
                        var tf = $"{f}.tiers[{k++}]";
                        if (t.ValueKind != JsonValueKind.Object) throw V(tf, "Phải là đối tượng.");
                        Obj(t, tf, "from", "pct");
                        var from = Num(t, tf, "from", 0, MaxMoney, true)!.Value;
                        if (measure == "UNITS" && from != decimal.Round(from)) throw V($"{tf}.from", "Số căn là số nguyên.");
                        tiers.Add(new TierBand(from, Num(t, tf, "pct", 0, 100, true)!.Value));
                    }
                    if (tiers[0].From != 0) throw V($"{f}.tiers[0].from", "Bậc đầu tiên bắt đầu từ 0.");
                    for (var j = 1; j < tiers.Count; j++)
                        if (tiers[j].From <= tiers[j - 1].From) throw V($"{f}.tiers[{j}].from", "Các bậc tăng dần.");
                    components.Add(new(type, null, null, null, measure, mode, tiers, null));
                    break;
                }
                case "BONUS":
                {
                    Obj(c, f, "type", "measure", "threshold", "amount", "pct");
                    var measure = Enum(c, f, "measure", Measures, true)!;
                    var threshold = Num(c, f, "threshold", 0, MaxMoney, true)!.Value;
                    if (threshold <= 0) throw V($"{f}.threshold", "Chỉ tiêu phải lớn hơn 0.");
                    var amount = Money(c, f, "amount", false);
                    var pct = Num(c, f, "pct", 0, 100, false);
                    if ((amount is null) == (pct is null)) throw V($"{f}.amount", "Chọn đúng một: số tiền thưởng hoặc % cộng thêm.");
                    components.Add(new(type, pct, amount, null, measure, null, null, threshold));
                    break;
                }
            }
        }
        foreach (var t in new[] { "PERCENT", "FIXED", "TIERED" })
            if (components.Count(c => c.Type == t) > 1) throw V($"{field}.components", $"Mỗi chính sách chỉ một hình thức {t}.");

        var overrides = new List<CommissionOverride>();
        if (e.TryGetProperty("overrides", out var ovs) && ovs.ValueKind != JsonValueKind.Null)
        {
            if (ovs.ValueKind != JsonValueKind.Array || ovs.GetArrayLength() > 50) throw V($"{field}.overrides", "Tối đa 50 điều chỉnh.");
            var k = 0;
            foreach (var o in ovs.EnumerateArray())
            {
                var f = $"{field}.overrides[{k++}]";
                if (o.ValueKind != JsonValueKind.Object) throw V(f, "Phải là đối tượng.");
                Obj(o, f, "projectId", "propertyType", "pct", "fixedAmount");
                long? projectId = o.TryGetProperty("projectId", out var pi) && pi.ValueKind != JsonValueKind.Null
                    ? pi.ValueKind == JsonValueKind.Number && pi.TryGetInt64(out var pid) && pid > 0 ? pid : throw V($"{f}.projectId", "Mã dự án không hợp lệ.")
                    : null;
                var type = o.TryGetProperty("propertyType", out var pt) && pt.ValueKind != JsonValueKind.Null
                    ? pt.ValueKind == JsonValueKind.String ? Code(pt.GetString(), $"{f}.propertyType") : throw V($"{f}.propertyType", "Mã loại sản phẩm.")
                    : null;
                if (projectId is null && type is null) throw V(f, "Chọn dự án và/hoặc loại sản phẩm.");
                var pct = Num(o, f, "pct", 0, 100, false);
                var fixedAmount = Money(o, f, "fixedAmount", false);
                if (pct is null && fixedAmount is null) throw V(f, "Ghi % hoặc số tiền cố định thay thế.");
                if (pct is not null && components.All(c => c.Type != "PERCENT")) throw V($"{f}.pct", "Chính sách không có hình thức PERCENT để thay thế.");
                if (fixedAmount is not null && components.All(c => c.Type != "FIXED")) throw V($"{f}.fixedAmount", "Chính sách không có hình thức FIXED để thay thế.");
                if (overrides.Any(x => x.ProjectId == projectId && x.PropertyType == type)) throw V(f, "Trùng điều chỉnh cho cùng dự án / loại sản phẩm.");
                overrides.Add(new(projectId, type, pct, fixedAmount));
            }
        }

        decimal? capTx = null, capPeriod = null;
        if (e.TryGetProperty("caps", out var caps) && caps.ValueKind != JsonValueKind.Null)
        {
            if (caps.ValueKind != JsonValueKind.Object) throw V($"{field}.caps", "Phải là đối tượng.");
            Obj(caps, $"{field}.caps", "perTransaction", "perPeriod");
            capTx = Money(caps, $"{field}.caps", "perTransaction", false);
            capPeriod = Money(caps, $"{field}.caps", "perPeriod", false);
        }

        CommissionPeriod? period = null;
        if (e.TryGetProperty("period", out var pe) && pe.ValueKind != JsonValueKind.Null)
        {
            var f = $"{field}.period";
            if (pe.ValueKind != JsonValueKind.Object) throw V(f, "Phải là đối tượng.");
            Obj(pe, f, "countOn", "kind", "from", "to");
            var countOn = Enum(pe, f, "countOn", CountOn, true)!;
            var kind = Enum(pe, f, "kind", PeriodKinds, true)!;
            DateOnly? from = Date(pe, f, "from"), to = Date(pe, f, "to");
            if (kind == "CUSTOM" && (from is null || to is null || to < from)) throw V($"{f}.from", "Kỳ tùy chọn cần từ ngày ≤ đến ngày.");
            if (kind != "CUSTOM" && (from is not null || to is not null)) throw V($"{f}.from", "Chỉ kỳ CUSTOM mới ghi từ ngày / đến ngày.");
            period = new CommissionPeriod(countOn, kind, from, to);
        }

        if (!e.TryGetProperty("rounding", out var r) || r.ValueKind != JsonValueKind.Object) throw V($"{field}.rounding", "Bắt buộc: cách làm tròn.");
        Obj(r, $"{field}.rounding", "mode", "unit");
        var roundingMode = Enum(r, $"{field}.rounding", "mode", RoundingModes, true)!;
        if (!r.TryGetProperty("unit", out var u) || u.ValueKind != JsonValueKind.Number || !u.TryGetInt32(out var unit) || !RoundingUnits.Contains(unit))
            throw V($"{field}.rounding.unit", "Một trong: 1, 10, 100, 1000 (đồng).");
        var rules = new CommissionRules(@base, components, overrides, capTx, capPeriod, period, roundingMode, unit);
        if (rules.NeedsPeriod && period is null) throw V($"{field}.period", "Bậc thang, thưởng chỉ tiêu và trần theo kỳ cần khai báo kỳ tính (tháng / quý / tùy chọn).");
        return rules;
    }

    public static IReadOnlyList<CommissionStage> ParseStages(string json, string field = "stages") => Read(json, field, e => ParseStages(e, field));

    public static IReadOnlyList<CommissionStage> ParseStages(JsonElement e, string field)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() is 0 or > 6) throw V(field, "Từ 1 đến 6 giai đoạn ghi nhận.");
        var list = new List<CommissionStage>();
        var i = 0;
        foreach (var s in e.EnumerateArray())
        {
            var f = $"{field}[{i++}]";
            if (s.ValueKind != JsonValueKind.Object) throw V(f, "Phải là đối tượng.");
            Obj(s, f, "trigger", "paidPct", "pct");
            var trigger = Enum(s, f, "trigger", CommissionTriggers.All, true)!;
            var paid = Num(s, f, "paidPct", 0, 100, trigger == CommissionTriggers.PaidPct);
            if (trigger == CommissionTriggers.PaidPct && paid is <= 0) throw V($"{f}.paidPct", "Tỷ lệ đã thanh toán phải lớn hơn 0.");
            if (trigger != CommissionTriggers.PaidPct && paid is not null) throw V($"{f}.paidPct", "Chỉ giai đoạn PAID_PCT có tỷ lệ đã thanh toán.");
            var pct = Num(s, f, "pct", 0, 100, true)!.Value;
            if (pct <= 0) throw V($"{f}.pct", "Phải lớn hơn 0.");
            var stage = new CommissionStage(trigger, paid, pct);
            if (list.Any(x => x.Key == stage.Key)) throw V(f, "Trùng giai đoạn.");
            list.Add(stage);
        }
        if (list.Sum(s => s.Pct) != 100m) throw V(field, "Tổng tỷ lệ các giai đoạn phải bằng 100%.");
        return list;
    }

    public static string ParseClawback(string? value) =>
        ClawbackModes.Contains((value ?? "").Trim().ToUpperInvariant()) ? value!.Trim().ToUpperInvariant() : throw V("clawbackMode", $"Một trong: {string.Join(", ", ClawbackModes)}.");

    // ------------------------------------------------------------------ helpers

    private static T Read<T>(string json, string field, Func<JsonElement, T> read)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return read(doc.RootElement.Clone());
        }
        catch (JsonException) { throw V(field, "JSON không hợp lệ."); }
    }

    private static ValidationException V(string field, string message) => ValidationException.For(field, message);

    private static void Obj(JsonElement e, string field, params string[] allowed)
    {
        if (e.ValueKind != JsonValueKind.Object) throw V(field, "Phải là đối tượng.");
        foreach (var p in e.EnumerateObject())
            if (!allowed.Contains(p.Name)) throw V($"{field}.{p.Name}", "Trường không được hỗ trợ.");
    }

    private static string? Enum(JsonElement e, string field, string name, string[] allowed, bool required)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
            return required ? throw V($"{field}.{name}", $"Bắt buộc: một trong {string.Join(", ", allowed)}.") : null;
        var s = v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim().ToUpperInvariant() : "";
        return allowed.Contains(s) ? s : throw V($"{field}.{name}", $"Một trong: {string.Join(", ", allowed)}.");
    }

    private static decimal? Num(JsonElement e, string field, string name, decimal min, decimal max, bool required)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
            return required ? throw V($"{field}.{name}", "Bắt buộc.") : null;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDecimal(out var d) || d < min || d > max)
            throw V($"{field}.{name}", $"Số từ {min.ToString(CultureInfo.InvariantCulture)} đến {max.ToString(CultureInfo.InvariantCulture)}.");
        return d;
    }

    private static decimal? Money(JsonElement e, string field, string name, bool required)
    {
        var d = Num(e, field, name, 0, MaxMoney, required);
        if (d is { } x && x != decimal.Round(x)) throw V($"{field}.{name}", "Số tiền là số đồng nguyên.");
        return d;
    }

    private static DateOnly? Date(JsonElement e, string field, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        return v.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw V($"{field}.{name}", "Ngày dạng yyyy-MM-dd.");
    }

    private static long[] Ids(JsonElement e, string field, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return [];
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > 500) throw V($"{field}.{name}", "Danh sách mã (tối đa 500).");
        var list = new List<long>();
        foreach (var x in v.EnumerateArray())
            list.Add(x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out var id) && id > 0 ? id : throw V($"{field}.{name}", "Mã không hợp lệ."));
        return list.Distinct().Order().ToArray();
    }

    private static string[] Codes(JsonElement e, string field, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return [];
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > 100) throw V($"{field}.{name}", "Danh sách mã (tối đa 100).");
        return v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? Code(x.GetString(), $"{field}.{name}") : throw V($"{field}.{name}", "Mã."))
            .Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    private static string Code(string? value, string field)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        return v.Length is >= 1 and <= 50 && v.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '.') ? v : throw V(field, "Mã không hợp lệ.");
    }
}
