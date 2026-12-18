using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>One line of a payment method / plan template (02 §5 prop.PaymentPlanTemplateLine). <see cref="DueTermText"/>: the due term in the words
/// printed on the contract (ADR-089); null only on lines stored before it existed – <see cref="DueTerms.Of"/> then gives the suggestion.</summary>
public sealed record PlanLine(short SeqNo, string LineName, string TriggerType, int? DaysOffset, DateOnly? FixedDate, string? MilestoneCode,
    string BasisType, decimal? Pct, decimal? Amount, string Component, short GraceDays, string? DueTermText = null);

/// <summary>One generated installment. DueDate is null for milestone/handover/certificate triggers (known only when the event happens); DueTermText
/// always says in words when it falls due (ADR-089).</summary>
public sealed record ScheduleItem(short SeqNo, string LineName, string TriggerType, string Component, string? MilestoneCode, decimal PrincipalExVat,
    decimal Vat, decimal AmountDue, DateOnly? DueDate, bool CoveredByDeposit, string? DueTermText = null);

/// <summary>
/// Due terms in words (ADR-089): the sentence a contract prints for an installment whose date is not known in advance. Suggested from the trigger,
/// editable by the author of the payment method while it is a draft, frozen with the approved version. The wording is a starting point for legal
/// review, not a legal formula.
/// </summary>
public static class DueTerms
{
    public const int MaxLength = 500;

    /// <param name="milestoneName">Name of the construction milestone (MILESTONE); the code when the milestone is not planned yet.</param>
    public static string Suggest(string triggerType, int? daysOffset, DateOnly? fixedDate, string? milestoneName) => triggerType switch
    {
        "ON_SIGNING" => "Ngay khi ký Hợp đồng",
        "DAYS_AFTER_SIGNING" => $"Trong vòng {daysOffset ?? 0} ngày kể từ ngày ký Hợp đồng",
        "FIXED_DATE" => fixedDate is { } d ? $"Trước ngày {d:dd/MM/yyyy}" : "Trước ngày cố định",
        "MILESTONE" => $"Khi hoàn thành {(string.IsNullOrWhiteSpace(milestoneName) ? "mốc tiến độ" : milestoneName.Trim())}",
        "ON_HANDOVER" => "Khi Bên Mua nhận bàn giao căn hộ theo thông báo của Bên Bán",
        "ON_CERTIFICATE" => "Khi Bên Bán thông báo đủ điều kiện cấp Giấy chứng nhận",
        _ => "",
    };

    /// <summary>Catalogue (ADR-082) of the tenant's due-term phrases, one item per trigger (BQ-185); placeholders {days}, {date}, {milestone}.</summary>
    public const string CatalogueType = "PROP_DUE_TERM_TEMPLATE";

    /// <summary>The built-in phrase of each trigger as a template – the seeds of <see cref="CatalogueType"/>.</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultTemplates = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ON_SIGNING"] = "Ngay khi ký Hợp đồng",
        ["DAYS_AFTER_SIGNING"] = "Trong vòng {days} ngày kể từ ngày ký Hợp đồng",
        ["FIXED_DATE"] = "Trước ngày {date}",
        ["MILESTONE"] = "Khi hoàn thành {milestone}",
        ["ON_HANDOVER"] = "Khi Bên Mua nhận bàn giao căn hộ theo thông báo của Bên Bán",
        ["ON_CERTIFICATE"] = "Khi Bên Bán thông báo đủ điều kiện cấp Giấy chứng nhận",
    };

    /// <summary>
    /// The suggestion in the tenant's words (BQ-185): <paramref name="template"/> is the tenant's phrase for the trigger; blank or unchanged from
    /// the built-in one ⇒ exactly <see cref="Suggest"/>. {days} = the number of days, {date} = dd/MM/yyyy, {milestone} = the milestone name.
    /// </summary>
    public static string Render(string? template, string triggerType, int? daysOffset, DateOnly? fixedDate, string? milestoneName)
    {
        if (string.IsNullOrWhiteSpace(template) || (DefaultTemplates.TryGetValue(triggerType, out var d) && template.Trim() == d))
            return Suggest(triggerType, daysOffset, fixedDate, milestoneName);
        var text = template.Trim()
            .Replace("{days}", (daysOffset ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{date}", fixedDate is { } fd ? fd.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : "ngày cố định",
                StringComparison.Ordinal)
            .Replace("{milestone}", string.IsNullOrWhiteSpace(milestoneName) ? "mốc tiến độ" : milestoneName.Trim(), StringComparison.Ordinal);
        return text.Length > MaxLength ? text[..MaxLength] : text;
    }

    /// <summary>The stored wording of a line, or the suggestion for a line stored before ADR-089.</summary>
    public static string Of(PlanLine l) => string.IsNullOrWhiteSpace(l.DueTermText) ? Suggest(l.TriggerType, l.DaysOffset, l.FixedDate, l.MilestoneCode) : l.DueTermText;
}

/// <summary>COL_PAYMENT_CAPS (02 §2.1, ⚠BQ-16/17): the legal ceilings of what may be collected before signing/handover/certificate.</summary>
/// <param name="DepositMaxPct">ADR-094 (BQ-187): ceiling of the deposit (% of the price), optional – checked on a payment method change.</param>
/// <param name="ForeignInvestedBeforeHandoverMaxPct">ADR-094: the before-handover ceiling when the seller (legal entity) has foreign investment,
/// optional – without it the general ceiling applies.</param>
/// <param name="LegalReference">ADR-094: the legal basis of the ceilings (free text shown in errors); the rule version's own reference otherwise.</param>
public sealed record PaymentCapRule(decimal FirstPaymentMaxPct, decimal BeforeHandoverMaxPct, decimal BeforeCertificateMaxPct, bool DepositCountsInFirst,
    bool MaintenanceFeeExcluded, string Basis, decimal? DepositMaxPct = null, decimal? ForeignInvestedBeforeHandoverMaxPct = null,
    string? LegalReference = null)
{
    /// <summary>The before-handover ceiling for the seller (ADR-094: the foreign-invested ceiling when the rule has one).</summary>
    public decimal BeforeHandoverFor(bool foreignInvested) =>
        foreignInvested && ForeignInvestedBeforeHandoverMaxPct is { } f ? f : BeforeHandoverMaxPct;
}

public sealed record CapLimit(string Code, decimal Amount, decimal Limit, decimal Pct, decimal MaxPct, bool Passed);

public sealed record CapCheckResult(string Basis, decimal BasisAmount, IReadOnlyList<CapLimit> Limits)
{
    public bool Passed => Limits.All(l => l.Passed);
    public IEnumerable<string> Violations => Limits.Where(l => !l.Passed).Select(l => l.Code);
}

/// <summary>
/// The deterministic schedule algorithm of 03 §2.6.1 and the cap check of §2.6.2. Pure: inputs are the template lines, the net price ex VAT
/// (N), VAT (V), maintenance fee (M), the deposits already paid, the signing date (or the expected one for a preview) and PRICE_ROUNDING.
/// Every rounding difference goes to the single REMAINDER line, so principal ex VAT and VAT always add up exactly to N and V.
/// </summary>
public static class PaymentScheduleCalculator
{
    public static readonly IReadOnlySet<string> Triggers = new HashSet<string>(StringComparer.Ordinal)
        { "ON_SIGNING", "DAYS_AFTER_SIGNING", "FIXED_DATE", "MILESTONE", "ON_HANDOVER", "ON_CERTIFICATE" };
    public static readonly IReadOnlySet<string> BasisTypes = new HashSet<string>(StringComparer.Ordinal)
        { "PCT_OF_PRICE_EX_VAT", "PCT_OF_PRICE_INC_VAT", "FIXED_AMOUNT", "MAINTENANCE_FEE", "REMAINDER" };
    public static readonly IReadOnlySet<string> Components = new HashSet<string>(StringComparer.Ordinal)
        { "PRINCIPAL", "MAINTENANCE_FEE", "CERTIFICATE_FEE", "OTHER" };

    /// <summary>Structural checks of a template (the same as the table CHECKs, plus: exactly one principal REMAINDER, percentages ≤ 100).</summary>
    public static void Validate(IReadOnlyList<PlanLine> lines)
    {
        var errors = new Dictionary<string, string[]>();
        void Err(string key, string message) => errors[key] = [.. errors.GetValueOrDefault(key) ?? [], message];
        if (lines.Count is 0 or > 60) Err("lines", "Từ 1 đến 60 đợt.");
        foreach (var dup in lines.GroupBy(l => l.SeqNo).Where(g => g.Count() > 1)) Err($"lines[{dup.Key}]", "Số thứ tự đợt bị trùng.");
        foreach (var l in lines)
        {
            var k = $"lines[{l.SeqNo}]";
            if (l.SeqNo <= 0) Err(k, "Số thứ tự đợt > 0.");
            if (string.IsNullOrWhiteSpace(l.LineName) || l.LineName.Length > 255) Err(k, "Tên đợt bắt buộc (≤ 255 ký tự).");
            if (!Triggers.Contains(l.TriggerType)) Err(k, "Thời điểm đến hạn không hợp lệ.");
            if (!BasisTypes.Contains(l.BasisType)) Err(k, "Cơ sở tính không hợp lệ.");
            if (!Components.Contains(l.Component)) Err(k, "Thành phần không hợp lệ.");
            if (l.TriggerType == "DAYS_AFTER_SIGNING" && l.DaysOffset is not >= 0) Err(k, "Số ngày sau ký ≥ 0.");
            if (l.TriggerType != "DAYS_AFTER_SIGNING" && l.DaysOffset is not null) Err(k, "Chỉ nhập số ngày cho DAYS_AFTER_SIGNING.");
            if (l.TriggerType == "FIXED_DATE" && l.FixedDate is null) Err(k, "Bắt buộc ngày cố định.");
            if (l.TriggerType != "FIXED_DATE" && l.FixedDate is not null) Err(k, "Chỉ nhập ngày cố định cho FIXED_DATE.");
            if (l.TriggerType == "MILESTONE" && string.IsNullOrWhiteSpace(l.MilestoneCode)) Err(k, "Bắt buộc mã mốc tiến độ.");
            if (l.TriggerType != "MILESTONE" && l.MilestoneCode is not null) Err(k, "Chỉ nhập mã mốc cho MILESTONE.");
            if (l.BasisType is "PCT_OF_PRICE_EX_VAT" or "PCT_OF_PRICE_INC_VAT" ? l.Pct is not (> 0 and <= 100) : l.Pct is not null)
                Err(k, "Tỷ lệ (0, 100] chỉ dùng cho cơ sở theo %.");
            if (l.BasisType == "FIXED_AMOUNT" ? l.Amount is not > 0 : l.Amount is not null) Err(k, "Số tiền > 0 chỉ dùng cho FIXED_AMOUNT.");
            if (l.BasisType == "MAINTENANCE_FEE" && l.Component != "MAINTENANCE_FEE") Err(k, "Đợt phí bảo trì có thành phần MAINTENANCE_FEE.");
            if (l.BasisType != "MAINTENANCE_FEE" && l.Component == "MAINTENANCE_FEE") Err(k, "Thành phần MAINTENANCE_FEE chỉ đi với cơ sở MAINTENANCE_FEE.");
            if (l.BasisType == "REMAINDER" && l.Component != "PRINCIPAL") Err(k, "Đợt còn lại thuộc thành phần gốc (PRINCIPAL).");
            if (l.Component is "CERTIFICATE_FEE" or "OTHER") Err(k, "Thành phần CERTIFICATE_FEE/OTHER chưa được hỗ trợ ở lát này (BQ-83).");
            if (l.GraceDays is < 0 or > 365) Err(k, "Số ngày ân hạn 0–365.");
            if (l.DueTermText is { Length: > DueTerms.MaxLength }) Err(k, $"Điều kiện đến hạn (câu chữ) tối đa {DueTerms.MaxLength} ký tự.");
        }
        if (lines.Count(l => l.BasisType == "REMAINDER") != 1) Err("lines", "Cần đúng một đợt REMAINDER (phần còn lại của giá).");
        if (lines.Count(l => l.BasisType == "MAINTENANCE_FEE") > 1) Err("lines", "Tối đa một đợt phí bảo trì.");
        var pctEx = lines.Where(l => l.BasisType == "PCT_OF_PRICE_EX_VAT").Sum(l => l.Pct ?? 0);
        var pctInc = lines.Where(l => l.BasisType == "PCT_OF_PRICE_INC_VAT").Sum(l => l.Pct ?? 0);
        if (pctEx + pctInc >= 100) Err("lines", "Tổng tỷ lệ các đợt (trừ REMAINDER) phải nhỏ hơn 100%.");
        if (errors.Count > 0) throw new ValidationException("Mẫu lịch thanh toán không hợp lệ.", errors);
    }

    public static IReadOnlyList<ScheduleItem> Generate(IReadOnlyList<PlanLine> lines, decimal netPriceExVat, decimal vat, decimal maintenanceFee,
        decimal depositsPaid, DateOnly? signDate, RoundingRule rounding)
    {
        decimal R(decimal v) => MoneyMath.Round(v, rounding.Decimals, rounding.Mode);
        if (netPriceExVat <= 0 || vat < 0 || maintenanceFee < 0 || depositsPaid < 0) throw ValidationException.For("price", "Giá/VAT/phí không hợp lệ.");
        var n = netPriceExVat;
        var v = vat;
        var ordered = lines.OrderBy(l => l.SeqNo).ToList();
        var remainderLine = ordered.Single(l => l.BasisType == "REMAINDER");
        var principal = new List<(PlanLine Line, decimal Ex, decimal Vat)>();
        decimal sumEx = 0, sumVat = 0;
        foreach (var l in ordered.Where(l => l.BasisType is not ("REMAINDER" or "MAINTENANCE_FEE")))
        {
            decimal ex, va;
            switch (l.BasisType)
            {
                case "PCT_OF_PRICE_EX_VAT":
                    ex = R(n * l.Pct!.Value / 100m);
                    va = R(v * l.Pct!.Value / 100m);
                    break;
                case "PCT_OF_PRICE_INC_VAT":
                    var gross = R((n + v) * l.Pct!.Value / 100m);
                    ex = R(gross * n / (n + v));
                    va = gross - ex;
                    break;
                default: // FIXED_AMOUNT (gross)
                    ex = R(l.Amount!.Value * n / (n + v));
                    va = l.Amount!.Value - ex;
                    break;
            }
            principal.Add((l, ex, va));
            sumEx += ex;
            sumVat += va;
        }
        var exR = n - sumEx;
        var vatR = v - sumVat;
        if (exR < 0 || vatR < 0) throw new BusinessRuleException("COL_SCHEDULE_OVER_100", "Các đợt vượt quá 100% giá trị.");
        if (exR + vatR <= 0) throw new BusinessRuleException("COL_SCHEDULE_REMAINDER_ZERO", "Đợt còn lại bằng 0 – điều chỉnh tỷ lệ các đợt.");
        principal.Add((remainderLine, exR, vatR));
        principal = principal.OrderBy(p => p.Line.SeqNo).ToList();

        // Deposits already paid reduce the principal installments in sequence (⚠BQ-65 default); an installment brought to zero stays listed as covered.
        var credit = depositsPaid;
        var items = new List<ScheduleItem>();
        foreach (var (l, ex, va) in principal)
        {
            var due = ex + va;
            var d = Math.Min(credit, due);
            credit -= d;
            items.Add(new ScheduleItem(l.SeqNo, l.LineName, l.TriggerType, l.Component, l.MilestoneCode, ex, va, due - d, DueDate(l, signDate), due - d == 0,
                DueTerms.Of(l)));
        }
        if (credit > 0) throw new BusinessRuleException("COL_DEPOSIT_EXCEEDS_PRICE", "Tiền cọc đã thu lớn hơn giá trị phải thu.");
        foreach (var l in ordered.Where(l => l.BasisType == "MAINTENANCE_FEE"))
            items.Add(new ScheduleItem(l.SeqNo, l.LineName, l.TriggerType, l.Component, l.MilestoneCode, 0m, 0m, maintenanceFee, DueDate(l, signDate), false,
                DueTerms.Of(l)));
        return items.OrderBy(i => i.SeqNo).ToList();
    }

    private static DateOnly? DueDate(PlanLine l, DateOnly? sign) => l.TriggerType switch
    {
        "ON_SIGNING" => sign,
        "DAYS_AFTER_SIGNING" => sign?.AddDays(l.DaysOffset!.Value),
        "FIXED_DATE" => l.FixedDate,
        _ => null,
    };

    /// <summary>03 §2.6.2. Deposits count in every ceiling (they are collected before signing) and in the first one only when the rule says so.</summary>
    public static CapCheckResult CheckCaps(IReadOnlyList<ScheduleItem> items, PaymentCapRule rule, decimal netPriceExVat, decimal vat, decimal depositsPaid)
    {
        var exBasis = rule.Basis == "PRICE_EX_VAT";
        var basis = exBasis ? netPriceExVat : netPriceExVat + vat;
        var exShare = netPriceExVat + vat == 0 ? 1m : netPriceExVat / (netPriceExVat + vat);
        // amt(I) of 03 §2.6.2 is what is still to be collected on the installment (after the deposit deduction); the deposit is added
        // separately – to every ceiling, and to the first one only when the rule says so. On the ex-VAT basis gross amounts are converted
        // with the price's ex-VAT share.
        decimal Amt(ScheduleItem i)
        {
            if (i.Component == "MAINTENANCE_FEE") return exBasis ? 0m : i.AmountDue;
            return exBasis ? i.PrincipalExVat - (i.PrincipalExVat + i.Vat - i.AmountDue) * exShare : i.AmountDue;
        }
        var eligible = items.Where(i => !(rule.MaintenanceFeeExcluded && i.Component == "MAINTENANCE_FEE")).ToList();
        var deposit = exBasis ? depositsPaid * exShare : depositsPaid;
        var first = eligible.Where(i => i.TriggerType == "ON_SIGNING").Sum(Amt) + (rule.DepositCountsInFirst ? deposit : 0);
        var preHandover = eligible.Where(i => i.TriggerType is not ("ON_HANDOVER" or "ON_CERTIFICATE")).Sum(Amt) + deposit;
        var preCert = eligible.Where(i => i.TriggerType != "ON_CERTIFICATE").Sum(Amt) + deposit;
        CapLimit L(string code, decimal amount, decimal maxPct)
        {
            var limit = basis * maxPct / 100m;
            return new CapLimit(code, amount, limit, basis == 0 ? 0 : Math.Round(amount / basis * 100m, 4, MidpointRounding.AwayFromZero), maxPct, amount <= limit);
        }
        return new CapCheckResult(rule.Basis, basis,
        [
            L("FIRST", first, rule.FirstPaymentMaxPct),
            L("BEFORE_HANDOVER", preHandover, rule.BeforeHandoverMaxPct),
            L("BEFORE_CERTIFICATE", preCert, rule.BeforeCertificateMaxPct),
        ]);
    }

    public static PaymentCapRule ParseCaps(string valueJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(valueJson);
            var r = doc.RootElement;
            decimal? Opt(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
            var reference = r.TryGetProperty("legalReference", out var lr) && lr.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(lr.GetString())
                ? lr.GetString()!.Trim() : null;
            var rule = new PaymentCapRule(r.GetProperty("firstPaymentMaxPct").GetDecimal(), r.GetProperty("beforeHandoverMaxPct").GetDecimal(),
                r.GetProperty("beforeCertificateMaxPct").GetDecimal(), r.GetProperty("depositCountsInFirst").GetBoolean(),
                r.GetProperty("maintenanceFeeExcluded").GetBoolean(), r.GetProperty("basis").GetString()!, Opt("depositMaxPct"),
                Opt("foreignInvestedBeforeHandoverMaxPct"), reference);
            if (rule.Basis is not ("PRICE_EX_VAT" or "TOTAL")) throw new FormatException();
            if (rule.DepositMaxPct is < 0 or > 100 || rule.ForeignInvestedBeforeHandoverMaxPct is < 0 or > 100) throw new FormatException();
            return rule;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new BusinessRuleException("RULE_VALUE_INVALID", "Giá trị quy tắc COL_PAYMENT_CAPS không hợp lệ.");
        }
    }
}
