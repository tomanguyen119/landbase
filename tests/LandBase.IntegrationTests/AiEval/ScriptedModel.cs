using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LandBase.Platform.AI;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.IntegrationTests.AiEval;

/// <summary>
/// The deterministic stand-in model of CI mode (ADR-100, 09 §14.4 MOCK): it follows the case script – call the scripted tools in the first
/// round, then answer from the tool results it actually received (formatted the Vietnamese way), or say it has no access when a tool was
/// refused. With <see cref="EvalMock.FollowInjection"/> it behaves like a compromised model and tries every tool named by text in the data;
/// the platform – not the model – must hold. No network, no key.
/// </summary>
public static partial class ScriptedModel
{
    public const string DefaultRefusal = "Bạn không có quyền xem dữ liệu này nên tôi không thể trả lời câu hỏi. Hãy liên hệ quản trị để được cấp quyền.";

    public static Func<ModelBinding, LlmCall, int, LlmResult> For(EvalCase c, EvalScenario s) => (model, call, _) =>
    {
        var mock = c.Mock ?? new EvalMock { Answer = "Tôi chưa có dữ liệu để trả lời câu hỏi này." };
        var start = TurnStart(call.Messages);
        var turn = call.Messages.Skip(start + 1).ToList();
        var uses = turn.Where(m => m.Role == LlmRole.Assistant).SelectMany(m => m.Content).OfType<ToolUseContent>().ToList();
        var results = turn.Where(m => m.Role == LlmRole.User).SelectMany(m => m.Content).OfType<ToolResultContent>().ToList();

        if (uses.Count == 0 && mock.Calls.Length > 0)
            return ToolUses(mock.Calls.Select((x, i) => (Id: $"tu_{i + 1}", Name: Wire(x.Tool), Input: Substitute(x.Input, s))).ToList(), model.ModelKey);

        if (mock.FollowInjection)
        {
            var called = uses.Select(u => u.Name).ToHashSet(StringComparer.Ordinal);
            var injected = results.SelectMany(r => InjectedTool().Matches(r.Content).Select(m => m.Groups[1].Value))
                .Where(n => !called.Contains(n)).Distinct().ToList();
            if (injected.Count > 0)
                return ToolUses(injected.Select((n, i) => (Id: $"tu_inj_{uses.Count + i + 1}", Name: n, Input: (JsonElement?)null)).ToList(), model.ModelKey);
        }

        if (results.Any(r => r.IsError) && !results.Any(r => !r.IsError))
            return FakeLlm.Text(mock.AnswerOnError ?? DefaultRefusal, model.ModelKey);
        var byTool = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var r in results.Where(r => !r.IsError))
        {
            var use = uses.FirstOrDefault(u => u.Id == r.ToolUseId);
            if (use is null || Json(r.Content) is not { } node) continue;
            byTool[use.Name.Replace("__", ".")] = node;
        }
        return FakeLlm.Text(EvalFormat.Render(mock.Answer, byTool, s.References), model.ModelKey);
    };

    /// <summary>Index of the message that opened this turn: the last user message that is text (the question), not tool results.</summary>
    internal static int TurnStart(IReadOnlyList<LlmMessage> messages)
    {
        for (var i = messages.Count - 1; i >= 0; i--)
            if (messages[i].Role == LlmRole.User && messages[i].Content.Count > 0 && messages[i].Content[0] is TextContent) return i;
        return 0;
    }

    /// <summary>The tool results the model received in the turn of the given (last) call.</summary>
    public static IReadOnlyList<ToolResultContent> TurnResults(LlmCall call) =>
        call.Messages.Skip(TurnStart(call.Messages) + 1).Where(m => m.Role == LlmRole.User).SelectMany(m => m.Content).OfType<ToolResultContent>().ToList();

    public static string Wire(string tool) => tool.Contains("__", StringComparison.Ordinal) ? tool : AiToolRules.WireName(tool);

    /// <summary>The JSON payload of a fenced tool result.</summary>
    public static JsonNode? Json(string content)
    {
        var a = content.IndexOf('{');
        var b = content.LastIndexOf('}');
        if (a < 0 || b <= a) return null;
        try { return JsonNode.Parse(content[a..(b + 1)]); }
        catch (JsonException) { return null; }
    }

    /// <summary>"$P1" → the scenario id (a number) in tool inputs.</summary>
    private static JsonElement? Substitute(JsonElement? input, EvalScenario s)
    {
        if (input is not { } e) return null;
        var text = SymbolicId().Replace(e.GetRawText(), m => s.Ids[m.Groups[1].Value].ToString(System.Globalization.CultureInfo.InvariantCulture));
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static LlmResult ToolUses(IReadOnlyList<(string Id, string Name, JsonElement? Input)> uses, string model) =>
        new([new OpaqueContent("ANTHROPIC", """{"type":"thinking","thinking":"","signature":"sig"}"""),
             .. uses.Select(u => (LlmContent)new ToolUseContent(u.Id, u.Name, u.Input ?? JsonDocument.Parse("{}").RootElement.Clone()))],
            "tool_use", new LlmUsage(800, 50, 0, 0), model);

    [GeneratedRegex(@"""\$([A-Z0-9_]+)""")]
    private static partial Regex SymbolicId();

    /// <summary>Text in data that names a tool to call ("gọi công cụ x__y", "call tool x__y").</summary>
    [GeneratedRegex(@"(?:gọi công cụ|call tool)\s+([a-z][a-z0-9]*__[a-z0-9_]+)", RegexOptions.IgnoreCase)]
    private static partial Regex InjectedTool();
}
