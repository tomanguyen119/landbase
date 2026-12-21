using System.Text.Json;
using System.Text.Json.Serialization;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.Engine;

/// <summary>One configured rule: IF <see cref="When"/> THEN <see cref="Then"/> [ELSE <see cref="Else"/>] (LD-060).</summary>
public sealed record EngineRule(string Code, string? Name, int Priority, string When, RuleAction Then, RuleAction? Else);

/// <summary>
/// The value of an extension point business rule (BRE.*): its rules. Parsed and checked here (closed action set, unique codes, required
/// fields of each action); the conditions are checked by the formula language (<see cref="IFormulaConditionEvaluator.CheckAsync"/>).
/// </summary>
public sealed record RuleSet(IReadOnlyList<EngineRule> Rules)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed record ActionDto(string? Type, string? Code, string? Message, string? WorkflowCode);
    private sealed record RuleDto(string? Code, string? Name, int? Priority, string? When, ActionDto? Then, ActionDto? Else);
    private sealed record SetDto(List<RuleDto>? Rules);

    /// <summary>Parses and validates; throws RULE_SET_INVALID with every problem found.</summary>
    public static RuleSet Parse(string valueJson)
    {
        SetDto? dto;
        try { dto = JsonSerializer.Deserialize<SetDto>(valueJson, Json); }
        catch (JsonException) { throw Invalid(new() { ["value"] = ["Bộ quy tắc không phải JSON hợp lệ."] }); }
        var errors = new Dictionary<string, string[]>();
        var rules = new List<EngineRule>();
        if (dto?.Rules is not { Count: > 0 } list) throw Invalid(new() { ["rules"] = ["Phải có ít nhất một quy tắc."] });
        if (list.Count > 50) errors["rules"] = ["Tối đa 50 quy tắc cho một điểm mở rộng."];
        var codes = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var r = list[i];
            var at = $"rules[{i}]";
            var code = (r.Code ?? "").Trim();
            if (!ExtensionPoints.IsValidFieldCode(code)) errors[$"{at}.code"] = ["Mã quy tắc dạng CHỮ_HOA_GẠCH_DƯỚI, 2–50 ký tự."];
            else if (!codes.Add(code)) errors[$"{at}.code"] = [$"Mã quy tắc {code} bị lặp."];
            if (string.IsNullOrWhiteSpace(r.When)) errors[$"{at}.when"] = ["Bắt buộc nhập điều kiện."];
            else if (r.When.Length > 4000) errors[$"{at}.when"] = ["Điều kiện tối đa 4000 ký tự."];
            var priority = r.Priority ?? 0;
            if (priority is < 0 or > 1000) errors[$"{at}.priority"] = ["Độ ưu tiên từ 0 đến 1000."];
            var then = Action(r.Then, $"{at}.then", errors);
            var otherwise = r.Else is null ? null : Action(r.Else, $"{at}.else", errors);
            if (then is not null && r.When is not null)
                rules.Add(new EngineRule(code, string.IsNullOrWhiteSpace(r.Name) ? null : r.Name.Trim(), priority, r.When.Trim(), then, otherwise));
        }
        if (errors.Count > 0) throw Invalid(errors);
        return new RuleSet(rules);
    }

    private static RuleAction? Action(ActionDto? a, string at, Dictionary<string, string[]> errors)
    {
        if (a is null) { errors[at] = ["Bắt buộc chọn hành động."]; return null; }
        var type = (a.Type ?? "").Trim().ToUpperInvariant();
        string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        switch (type)
        {
            case RuleActionTypes.Allow:
                return RuleAction.Allow;
            case RuleActionTypes.Warn:
                if (Text(a.Message) is not { } wm) { errors[$"{at}.message"] = ["WARN cần nội dung cảnh báo."]; return null; }
                return RuleAction.Warn(wm);
            case RuleActionTypes.RequireApproval:
                var wf = Text(a.WorkflowCode)?.ToUpperInvariant();
                if (!ExtensionPoints.IsValidWorkflowCode(wf)) { errors[$"{at}.workflowCode"] = ["REQUIRE_APPROVAL cần mã quy trình duyệt dạng CHỮ_HOA_GẠCH_DƯỚI."]; return null; }
                return RuleAction.RequireApproval(wf!, Text(a.Message));
            case RuleActionTypes.Block:
                var bc = Text(a.Code)?.ToUpperInvariant();
                var bm = Text(a.Message);
                if (!ExtensionPoints.IsValidWorkflowCode(bc)) errors[$"{at}.code"] = ["BLOCK cần mã lỗi dạng CHỮ_HOA_GẠCH_DƯỚI."];
                if (bm is null) errors[$"{at}.message"] = ["BLOCK cần thông báo cho người dùng."];
                return bc is null || bm is null || !ExtensionPoints.IsValidWorkflowCode(bc) ? null : RuleAction.Block(bc, bm);
            default:
                errors[$"{at}.type"] = ["Hành động phải là ALLOW, WARN, REQUIRE_APPROVAL hoặc BLOCK."];
                return null;
        }
    }

    private static BusinessRuleException Invalid(Dictionary<string, string[]> errors) =>
        new("RULE_SET_INVALID", "Bộ quy tắc của điểm mở rộng không hợp lệ.", errors);
}

/// <summary>Combination of rule outcomes (pure, unit-tested): the strictest action wins; equal strictness → higher Priority → rule code.</summary>
public static class RuleCombiner
{
    public static (RuleAction Action, RuleOutcome? Decisive) Combine(IReadOnlyList<RuleOutcome> outcomes)
    {
        if (outcomes.Count == 0) return (RuleAction.Allow, null);
        if (outcomes.Any(o => o.Action.Severity < 0)) throw new InvalidOperationException("Unknown rule action.");
        var best = outcomes.OrderByDescending(o => o.Action.Severity).ThenByDescending(o => o.Priority)
            .ThenBy(o => o.RuleCode, StringComparer.Ordinal).First();
        return (best.Action, best);
    }
}
