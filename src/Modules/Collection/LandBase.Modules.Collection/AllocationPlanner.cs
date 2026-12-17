using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

/// <summary>The approved COL_ALLOCATION_ORDER value (BQ-63): order, the components that take money automatically, and whether money may go to
/// installments not yet due.</summary>
public sealed record AllocationOrder(string Order, IReadOnlyList<string> Components, bool AllowPrepayment)
{
    /// <summary>Oldest due date first, then installment number (03 §2.6.4). The only order implemented.</summary>
    public const string DueDateThenSeq = "DUE_DATE_THEN_SEQ";

    /// <summary>Components the rule may name. MAINTENANCE_FEE (separate account, BQ-21) and LATE_INTEREST are never allocated automatically.</summary>
    public static readonly string[] AutoComponents = ["PRINCIPAL", "CERTIFICATE_FEE", "OTHER"];

    public const string Schema =
        """{"type":"object","required":["order","components","allowPrepayment"],"properties":{"order":{"enum":["DUE_DATE_THEN_SEQ"]},"components":{"type":"array","minItems":1,"uniqueItems":true,"items":{"enum":["PRINCIPAL","CERTIFICATE_FEE","OTHER"]}},"allowPrepayment":{"type":"boolean"},"note":{"type":"string","maxLength":1000}}}""";

    /// <summary>Reads a rule value; anything this slice does not implement throws COL_ALLOCATION_ORDER_UNSUPPORTED (no silent fallback).</summary>
    public static AllocationOrder Parse(string valueJson)
    {
        using var doc = JsonDocument.Parse(valueJson);
        var root = doc.RootElement;
        var order = root.TryGetProperty("order", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "";
        if (order != DueDateThenSeq)
            throw new BusinessRuleException("COL_ALLOCATION_ORDER_UNSUPPORTED", $"Thứ tự phân bổ '{order}' chưa được hỗ trợ (chỉ {DueDateThenSeq}).");
        var components = root.TryGetProperty("components", out var c) && c.ValueKind == JsonValueKind.Array
            ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [];
        if (components.Count == 0 || components.Any(x => !AutoComponents.Contains(x)))
            throw new BusinessRuleException("COL_ALLOCATION_ORDER_UNSUPPORTED", "Quy tắc phân bổ phải nêu thành phần được tự phân bổ (PRINCIPAL, CERTIFICATE_FEE, OTHER).");
        var prepay = root.TryGetProperty("allowPrepayment", out var p) && p.ValueKind == JsonValueKind.True;
        return new AllocationOrder(order, components, prepay);
    }
}

/// <summary>An open installment as the planner sees it.</summary>
public sealed record OpenInstallment(long Id, short SeqNo, string Component, DateOnly? DueDate, string Status, decimal Outstanding);

/// <summary>
/// Deterministic allocation plan (03 §2.6.4): installments DUE / PARTIALLY_PAID / OVERDUE – and, only when the rule allows prepayment, NOT_DUE ones
/// that have a due date (a NOT_DUE one whose date has come, before the nightly job, counts as due) – of the components the rule names, oldest due date first then SeqNo, each filled before the next. An installment
/// without a due date (milestone not reached) never takes money automatically. What is left stays unallocated on the receipt (BQ-103).
/// </summary>
public static class AllocationPlanner
{
    public static IReadOnlyList<(long InstallmentId, decimal Amount)> Plan(decimal amount, IEnumerable<OpenInstallment> open, AllocationOrder rule,
        DateOnly today)
    {
        if (amount <= 0) return [];
        var eligible = open
            .Where(i => i.Outstanding > 0 && rule.Components.Contains(i.Component) && i.DueDate is not null)
            .Where(i => i.Status is "DUE" or "PARTIALLY_PAID" or "OVERDUE" || (i.Status == "NOT_DUE" && (i.DueDate <= today || rule.AllowPrepayment)))
            .OrderBy(i => i.DueDate).ThenBy(i => i.SeqNo).ThenBy(i => i.Id);
        var plan = new List<(long, decimal)>();
        var left = amount;
        foreach (var i in eligible)
        {
            if (left <= 0) break;
            var take = Math.Min(left, i.Outstanding);
            plan.Add((i.Id, take));
            left -= take;
        }
        return plan;
    }
}
