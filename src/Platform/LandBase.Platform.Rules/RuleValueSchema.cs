using System.Text.Json.Nodes;
using Json.Schema;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules;

/// <summary>A rule value must match the JSON schema its definition declares (RULE_SCHEMA_INVALID otherwise).</summary>
public static class RuleValueSchema
{
    public static void EnsureValid(string schemaJson, string valueJson)
    {
        JsonNode? value;
        try { value = JsonNode.Parse(valueJson); }
        catch (System.Text.Json.JsonException) { throw new BusinessRuleException("RULE_SCHEMA_INVALID", "Giá trị quy tắc không phải JSON hợp lệ."); }
        var schema = JsonSchema.FromText(schemaJson);
        var result = schema.Evaluate(value, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (result.IsValid) return;
        var errors = (result.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => $"{(d.InstanceLocation.Count == 0 ? "(gốc)" : d.InstanceLocation.ToString())}: {e.Value}"))
            .Distinct().Take(20).ToArray();
        throw new BusinessRuleException("RULE_SCHEMA_INVALID", "Giá trị quy tắc không đúng lược đồ của định nghĩa.",
            new Dictionary<string, string[]> { ["valueJson"] = errors.Length > 0 ? errors : ["Không khớp lược đồ."] });
    }
}
