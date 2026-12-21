using System.Text.Json;
using LandBase.Modules.Sales.Contracts;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>
/// Approved values of the M09 rules, parsed and checked (pure – unit-tested). Every value comes from an approved rule version; nothing here has
/// a default. A value that does not parse is RULE_VALUE_INVALID (the JSON schema already refused it at approval, so this is a safety net).
/// </summary>
internal static class SalesPolicies
{
    public const string HoldPolicySchema = """{"type":"object","required":["durationHours","maxActivePerSale","allowMoney","queueEnabled"],"properties":{"durationHours":{"type":"integer","minimum":1,"maximum":720},"maxActivePerSale":{"type":"integer","minimum":1,"maximum":1000},"maxActivePerAgency":{"type":"integer","minimum":1,"maximum":100000},"allowMoney":{"type":"boolean"},"queueEnabled":{"type":"boolean"},"extensionHours":{"type":"integer","minimum":1,"maximum":720},"maxExtensions":{"type":"integer","minimum":0,"maximum":10},"requireApproval":{"type":"boolean"}}}""";
    public const string QuotationPolicySchema = """{"type":"object","required":["validityHours"],"properties":{"validityHours":{"type":"integer","minimum":1,"maximum":2160}}}""";
    public const string DiscountApprovalSchema = """{"type":"object","required":["tiers"],"properties":{"tiers":{"type":"array","minItems":1,"maxItems":10,"items":{"type":"object","required":["maxPct","approverRole"],"properties":{"maxPct":{"type":"number","minimum":0,"maximum":100},"approverRole":{"enum":["NONE","SALES_MANAGER","SALES_DIRECTOR","DEPUTY_GENERAL_DIRECTOR","GENERAL_DIRECTOR","BOARD"]}}}}}}""";
    public const string DepositPolicySchema = """{"type":"object","required":["basis","maxPctOfPrice","daysToPay","daysToSignContract","requireVerifiedIdentity"],"properties":{"basis":{"enum":["NET_PRICE_EX_VAT","PRICE_INC_VAT","TOTAL_PRICE"]},"maxPctOfPrice":{"type":"number","exclusiveMinimum":0,"maximum":100},"daysToPay":{"type":"integer","minimum":0,"maximum":365},"daysToSignContract":{"type":"integer","minimum":0,"maximum":730},"requireVerifiedIdentity":{"type":"boolean"},"forfeitRule":{"type":"string","maxLength":2000},"minAmount":{"type":"integer","minimum":0},"paymentGraceHours":{"type":"integer","minimum":0,"maximum":720},"autoExpireUnpaid":{"type":"boolean"}}}""";
    /// <summary>SAL_SALES_FLOW (LD-060 gap G-C): skipHold = a deposit offer may be made directly on an AVAILABLE unit (no row = false).</summary>
    public const string SalesFlowSchema = """{"type":"object","required":["skipHold"],"properties":{"skipHold":{"type":"boolean"}}}""";

    public const string NoApproval = "NONE";

    /// <summary>Approval levels of SAL_DISCOUNT_APPROVAL = variants of workflow QUOTATION_DISCOUNT; each tenant decides who approves at each level.</summary>
    public static readonly string[] ApprovalLevels = ["SALES_MANAGER", "SALES_DIRECTOR", "DEPUTY_GENERAL_DIRECTOR", "GENERAL_DIRECTOR", "BOARD"];

    /// <summary>
    /// A total promotion discount above PROP_PROMOTION_STACKING's maximum (REQUIRE_APPROVAL, ADR-083) needs at least the configured level, on top of
    /// the SAL_DISCOUNT_APPROVAL tier – the same workflow QUOTATION_DISCOUNT, never a parallel approval.
    /// </summary>
    public static DiscountDecision RequireAtLeast(DiscountDecision d, string? role)
    {
        if (d.ExceedsLimit || role is null) return d;
        var current = d.ApproverRole is null ? -1 : Array.IndexOf(ApprovalLevels, d.ApproverRole);
        var needed = Array.IndexOf(ApprovalLevels, role);
        if (needed < 0) return d with { ExceedsLimit = true };
        return new DiscountDecision(true, ApprovalLevels[Math.Max(current, needed)], false);
    }

    public static HoldPolicy ParseHold(string json) => Parse(SalesRules.HoldPolicy, json, r => new HoldPolicy(
        Int(r, "durationHours", 1, 720), Int(r, "maxActivePerSale", 1, 1000), OptInt(r, "maxActivePerAgency"), r.GetProperty("allowMoney").GetBoolean(),
        r.GetProperty("queueEnabled").GetBoolean(), OptInt(r, "extensionHours"), OptInt(r, "maxExtensions") ?? 0, OptBool(r, "requireApproval") ?? false));

    public static int ParseQuotationValidityHours(string json) => Parse(SalesRules.QuotationPolicy, json, r => Int(r, "validityHours", 1, 2160));

    public static DiscountApproval ParseDiscount(string json) => Parse(SalesRules.DiscountApproval, json, r =>
    {
        var tiers = r.GetProperty("tiers").EnumerateArray()
            .Select(t => new DiscountTier(t.GetProperty("maxPct").GetDecimal(), t.GetProperty("approverRole").GetString()!.Trim().ToUpperInvariant())).ToList();
        if (tiers.Count == 0 || tiers.Any(t => t.MaxPct is < 0 or > 100 || (t.ApproverRole != NoApproval && !ApprovalLevels.Contains(t.ApproverRole))))
            throw new FormatException();
        for (var i = 1; i < tiers.Count; i++)
            if (tiers[i].MaxPct <= tiers[i - 1].MaxPct) throw new FormatException();
        return new DiscountApproval(tiers);
    });

    public static DepositPolicy ParseDeposit(string json) => Parse(SalesRules.DepositPolicy, json, r =>
    {
        var basis = r.GetProperty("basis").GetString();
        if (basis is not ("NET_PRICE_EX_VAT" or "PRICE_INC_VAT" or "TOTAL_PRICE")) throw new FormatException();
        var pct = r.GetProperty("maxPctOfPrice").GetDecimal();
        if (pct is <= 0 or > 100) throw new FormatException();
        var min = r.TryGetProperty("minAmount", out var m) && m.ValueKind != JsonValueKind.Null ? m.GetDecimal() : (decimal?)null;
        if (min is < 0 || (min is { } mv && mv != decimal.Truncate(mv))) throw new FormatException();
        var grace = OptInt(r, "paymentGraceHours") ?? 0;
        if (grace is < 0 or > 720) throw new FormatException();
        var autoExpire = !r.TryGetProperty("autoExpireUnpaid", out var a) || a.ValueKind == JsonValueKind.Null || a.GetBoolean();
        return new DepositPolicy(basis, pct, Int(r, "daysToPay", 0, 365), Int(r, "daysToSignContract", 0, 730),
            r.GetProperty("requireVerifiedIdentity").GetBoolean())
            { MinAmount = min, PaymentGraceHours = grace, AutoExpireUnpaid = autoExpire };
    });

    /// <summary>SAL_SALES_FLOW: null (no approved row) = the standard flow, a hold before the deposit.</summary>
    public static bool ParseSkipHold(string? json) => json is not null && Parse(SalesRules.SalesFlow, json, r => r.GetProperty("skipHold").GetBoolean());

    private static T Parse<T>(string code, string json, Func<JsonElement, T> read)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return read(doc.RootElement);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new BusinessRuleException("RULE_VALUE_INVALID", $"Giá trị quy tắc {code} không hợp lệ.");
        }
    }

    private static int Int(JsonElement r, string name, int min, int max)
    {
        var v = r.GetProperty(name).GetInt32();
        return v < min || v > max ? throw new FormatException() : v;
    }

    private static int? OptInt(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetInt32() : null;

    private static bool? OptBool(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetBoolean() : null;
}

/// <summary>
/// SAL_HOLD_POLICY (⚠BQ-12, BQ-36). Money on hold and the hold queue are not offered by this slice (no collection yet).
/// <paramref name="RequireApproval"/> (LD-001, optional – absent in older versions = false): the hold still locks the unit at once, but waits
/// for workflow SAL_HOLD; its expiry still runs from creation.
/// </summary>
internal sealed record HoldPolicy(int DurationHours, int MaxActivePerSale, int? MaxActivePerAgency, bool AllowMoney, bool QueueEnabled,
    int? ExtensionHours, int MaxExtensions, bool RequireApproval = false)
{
    public bool CanExtend(int extendedCount) => ExtensionHours is > 0 && extendedCount < MaxExtensions;
}

internal sealed record DiscountTier(decimal MaxPct, string ApproverRole);

/// <summary>
/// SAL_DISCOUNT_APPROVAL (03 §2.4 step 10, ⚠BQ-15/56): the first tier whose maxPct ≥ discount % decides; approverRole "NONE" = no approval;
/// above the last tier = refused. A manual (MANUAL_BOUNDED) discount always needs approval at the second tier or higher.
/// </summary>
internal sealed record DiscountApproval(IReadOnlyList<DiscountTier> Tiers)
{
    public DiscountDecision Decide(decimal discountPct, bool hasManualDiscount)
    {
        var index = -1;
        for (var i = 0; i < Tiers.Count; i++)
            if (Tiers[i].MaxPct >= discountPct) { index = i; break; }
        if (index < 0) return new DiscountDecision(false, null, true);
        if (hasManualDiscount && index < 1)
        {
            index = Math.Min(1, Tiers.Count - 1);
            // A manual discount is never issued without a person approving it, even with a single "NONE" tier.
            if (Tiers[index].ApproverRole == SalesPolicies.NoApproval)
                index = Enumerable.Range(0, Tiers.Count).FirstOrDefault(i => Tiers[i].ApproverRole != SalesPolicies.NoApproval, -1);
            if (index < 0) return new DiscountDecision(false, null, true);
        }
        var role = Tiers[index].ApproverRole;
        return role == SalesPolicies.NoApproval ? new DiscountDecision(false, null, false) : new DiscountDecision(true, role, false);
    }
}

/// <param name="ExceedsLimit">Above the last tier: the quotation cannot be saved or issued (SAL_DISCOUNT_EXCEEDS_LIMIT).</param>
public sealed record DiscountDecision(bool RequiresApproval, string? ApproverRole, bool ExceedsLimit);

/// <summary>SAL_DEPOSIT_POLICY (⚠BQ-12, BQ-17): the basis of the cap is part of the approved value – the system does not decide it.</summary>
/// LD-060 gap G-A: <see cref="MinAmount"/> (VND, optional) – below it the deposit is refused (SAL_DEPOSIT_BELOW_MIN); absent = no minimum.
/// LD-003: an unpaid deposit (no money, no receipt waiting) is expired by the job sal-deposit-expiry <see cref="PaymentGraceHours"/> after the end
/// of its due date when <see cref="AutoExpireUnpaid"/> (absent = true).
internal sealed record DepositPolicy(string Basis, decimal MaxPctOfPrice, int DaysToPay, int DaysToSignContract, bool RequireVerifiedIdentity)
{
    public decimal? MinAmount { get; init; }
    public int PaymentGraceHours { get; init; }
    public bool AutoExpireUnpaid { get; init; } = true;

    /// <summary>The moment an unpaid deposit expires: the end of its due date (business day, Vietnam time) plus the grace hours.</summary>
    public DateTime ExpiresAtUtc(DateOnly dueDate) =>
        TimeZoneInfo.ConvertTimeToUtc(dueDate.AddDays(1).ToDateTime(TimeOnly.MinValue), SystemClock.VietnamTimeZone).AddHours(PaymentGraceHours);

    public decimal BasisAmount(decimal netPriceExVat, decimal vatAmount, decimal totalPrice) => Basis switch
    {
        "NET_PRICE_EX_VAT" => netPriceExVat,
        "PRICE_INC_VAT" => netPriceExVat + vatAmount,
        _ => totalPrice,
    };

    public decimal MaxAmount(decimal netPriceExVat, decimal vatAmount, decimal totalPrice) =>
        Math.Floor(BasisAmount(netPriceExVat, vatAmount, totalPrice) * MaxPctOfPrice / 100m);

    /// <summary>Amount, due date and contract-signing deadline against the policy (business dates).</summary>
    public void Check(decimal amount, DateOnly dueDate, DateOnly signBy, DateOnly today, decimal netPriceExVat, decimal vatAmount, decimal totalPrice)
    {
        if (amount <= 0) throw ValidationException.For("amount", "Số tiền cọc phải lớn hơn 0.");
        if (MinAmount is { } min && amount < min)
            throw new BusinessRuleException("SAL_DEPOSIT_BELOW_MIN", $"Tiền cọc thấp hơn mức tối thiểu {min:N0} của chính sách đặt cọc.",
                new Dictionary<string, string[]> { ["minAmount"] = [min.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)] });
        var max = MaxAmount(netPriceExVat, vatAmount, totalPrice);
        if (amount > max)
            throw new BusinessRuleException("SAL_DEPOSIT_EXCEEDS_POLICY", $"Tiền cọc vượt {MaxPctOfPrice}% của {Basis} (tối đa {max:N0}).",
                new Dictionary<string, string[]> { ["maxAmount"] = [max.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)] });
        if (dueDate < today || dueDate > today.AddDays(DaysToPay))
            throw new BusinessRuleException("SAL_DEPOSIT_EXCEEDS_POLICY", $"Hạn nộp cọc phải trong {DaysToPay} ngày kể từ hôm nay.");
        if (signBy < dueDate || signBy > today.AddDays(DaysToSignContract))
            throw new BusinessRuleException("SAL_DEPOSIT_EXCEEDS_POLICY",
                $"Hạn ký hợp đồng phải sau hạn nộp cọc và trong {DaysToSignContract} ngày kể từ hôm nay.");
    }
}
