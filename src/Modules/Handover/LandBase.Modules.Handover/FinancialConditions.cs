using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

/// <summary>
/// Value of the approved HDO_FINANCIAL_CONDITIONS rule (BQ-53, ADR-022). There is no default: the developer decides which money must be in
/// before a handover – never "100 % paid" by assumption.
/// <list type="bullet">
/// <item><c>requireDueInstallmentsPaid</c>: every installment of the contract schedule due on or before the reference date is paid.</item>
/// <item><c>requiredComponents</c> / <c>requiredTriggerTypes</c>: installments of these components (e.g. MAINTENANCE_FEE) or triggers (e.g.
/// ON_HANDOVER) are paid in full, whatever their due date.</item>
/// <item><c>asOf</c>: the reference date of a check – the planned handover date (appointment, else plan date) or the check date. Completion
/// always re-evaluates on the handover date of the signed minutes.</item>
/// <item><c>toleranceAmount</c>: a shortfall up to this amount still passes.</item>
/// </list>
/// </summary>
public sealed record FinancialConditions(string Basis, bool RequireDueInstallmentsPaid, string AsOf, IReadOnlyList<string> RequiredComponents,
    IReadOnlyList<string> RequiredTriggerTypes, decimal ToleranceAmount)
{
    public const string ContractSchedule = "CONTRACT_SCHEDULE";
    public const string PlannedHandoverDate = "PLANNED_HANDOVER_DATE";
    public const string CheckDate = "CHECK_DATE";

    public static readonly string[] Components = ["DEPOSIT", "PRINCIPAL", "MAINTENANCE_FEE", "CERTIFICATE_FEE", "LATE_INTEREST", "OTHER"];
    public static readonly string[] TriggerTypes =
        ["ON_SIGNING", "DAYS_AFTER_SIGNING", "FIXED_DATE", "MILESTONE", "ON_HANDOVER", "ON_CERTIFICATE", "ON_DEPOSIT", "MANUAL"];

    public const string Schema = """
        {"type":"object","required":["basis","requireDueInstallmentsPaid","asOf"],"additionalProperties":false,"properties":{
          "basis":{"enum":["CONTRACT_SCHEDULE"]},
          "requireDueInstallmentsPaid":{"type":"boolean"},
          "asOf":{"enum":["PLANNED_HANDOVER_DATE","CHECK_DATE"]},
          "requiredComponents":{"type":"array","items":{"enum":["DEPOSIT","PRINCIPAL","MAINTENANCE_FEE","CERTIFICATE_FEE","LATE_INTEREST","OTHER"]}},
          "requiredTriggerTypes":{"type":"array","items":{"enum":["ON_SIGNING","DAYS_AFTER_SIGNING","FIXED_DATE","MILESTONE","ON_HANDOVER","ON_CERTIFICATE","ON_DEPOSIT","MANUAL"]}},
          "toleranceAmount":{"type":"number","minimum":0},
          "note":{"type":"string","maxLength":1000}}}
        """;

    public static FinancialConditions Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var basis = r.GetProperty("basis").GetString();
            var asOf = r.GetProperty("asOf").GetString();
            var due = r.GetProperty("requireDueInstallmentsPaid").GetBoolean();
            var comps = List(r, "requiredComponents");
            var triggers = List(r, "requiredTriggerTypes");
            var tolerance = r.TryGetProperty("toleranceAmount", out var t) ? t.GetDecimal() : 0m;
            if (basis != ContractSchedule || asOf is not (PlannedHandoverDate or CheckDate) || tolerance < 0
                || comps.Any(c => !Components.Contains(c)) || triggers.Any(c => !TriggerTypes.Contains(c)))
                throw Unsupported();
            return new FinancialConditions(basis, due, asOf, comps, triggers, tolerance);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw Unsupported();
        }
    }

    private static List<string> List(JsonElement r, string name) =>
        r.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.GetString() ?? "").Distinct().ToList() : [];

    private static BusinessRuleException Unsupported() =>
        new("HDO_FINANCIAL_CONDITIONS_UNSUPPORTED", "Giá trị quy tắc điều kiện tài chính bàn giao không đúng định dạng hỗ trợ.");
}

/// <summary>Result of one financial requirement: pass, the money missing and the installments behind it (evidence).</summary>
public sealed record FinancialRequirementResult(bool Pass, bool Applicable, decimal Shortfall, IReadOnlyList<FinancialEvidenceLine> Lines, string Message);

public sealed record FinancialEvidenceLine(long InstallmentId, short SeqNo, string Name, string Component, string TriggerType, DateOnly? DueDate,
    decimal AmountDue, decimal AmountPaid, decimal AmountWaived, decimal Outstanding);

public sealed record FinancialEvaluation(FinancialRequirementResult DuePaid, FinancialRequirementResult RequiredComponents, decimal TotalShortfall);

/// <summary>Pure evaluation of the financial conditions against the installments of the contract schedule (unit-tested).</summary>
public static class FinancialEvaluator
{
    public static FinancialEvaluation Evaluate(FinancialConditions rule, IReadOnlyList<CollectionInstallmentInfo> installments, DateOnly asOf)
    {
        var live = installments.Where(i => i.Status is not ("CANCELLED" or "WAIVED")).ToList();
        var dueLines = rule.RequireDueInstallmentsPaid ? live.Where(i => i.DueDate is { } d && d <= asOf).ToList() : [];
        var requiredLines = live.Where(i => rule.RequiredComponents.Contains(i.Component) || rule.RequiredTriggerTypes.Contains(i.TriggerType)).ToList();
        var due = Result(rule.RequireDueInstallmentsPaid, dueLines, rule.ToleranceAmount, asOf, "các đợt đến hạn");
        var required = Result(rule.RequiredComponents.Count + rule.RequiredTriggerTypes.Count > 0, requiredLines, rule.ToleranceAmount, asOf,
            "các khoản bắt buộc trước bàn giao");
        var total = dueLines.Concat(requiredLines).DistinctBy(i => i.Id).Sum(i => i.Outstanding);
        return new FinancialEvaluation(due, required, total);
    }

    private static FinancialRequirementResult Result(bool applicable, List<CollectionInstallmentInfo> lines, decimal tolerance, DateOnly asOf, string what)
    {
        if (!applicable) return new FinancialRequirementResult(true, false, 0m, [], "Quy tắc không yêu cầu.");
        var open = lines.Where(i => i.Outstanding > 0).OrderBy(i => i.SeqNo).ToList();
        var shortfall = open.Sum(i => i.Outstanding);
        var pass = shortfall <= tolerance;
        var evidence = lines.OrderBy(i => i.SeqNo).Select(i => new FinancialEvidenceLine(i.Id, i.SeqNo, i.Name, i.Component, i.TriggerType, i.DueDate,
            i.AmountDue, i.AmountPaid, i.AmountWaived, i.Outstanding)).ToList();
        var message = pass
            ? shortfall == 0 ? $"Đã thu đủ {what} (tính đến {asOf:dd/MM/yyyy})." : $"Còn thiếu {shortfall:N0} – trong mức dung sai {tolerance:N0}."
            : $"Còn thiếu {shortfall:N0} của {what} ({open.Count} đợt, tính đến {asOf:dd/MM/yyyy}).";
        return new FinancialRequirementResult(pass, true, shortfall, evidence, message);
    }
}
