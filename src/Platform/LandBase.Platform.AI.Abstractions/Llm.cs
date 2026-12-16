using System.Text.Json;

namespace LandBase.Platform.AI.Abstractions;

public enum LlmRole { User, Assistant }

/// <summary>Provider-neutral content. <see cref="OpaqueContent"/> carries provider blocks (e.g. thinking with its signature) that must be
/// sent back unchanged within the same turn; it is never persisted.</summary>
public abstract record LlmContent;
public sealed record TextContent(string Text) : LlmContent;
public sealed record ToolUseContent(string Id, string Name, JsonElement Input) : LlmContent;
public sealed record ToolResultContent(string ToolUseId, string Content, bool IsError) : LlmContent;
public sealed record OpaqueContent(string ProviderCode, string Json) : LlmContent;

public sealed record LlmMessage(LlmRole Role, IReadOnlyList<LlmContent> Content);
public sealed record LlmToolSpec(string Name, string Description, JsonElement InputSchema);

/// <summary>
/// One model request. Order matters for prompt caching and for preserved thinking: <see cref="SystemPrompt"/> and <see cref="Tools"/> are fixed
/// for a conversation (no dates, names or ids in them), history is append-only within a turn; volatile data goes in the last user message.
/// There is no forced tool choice (D9-04): the model decides (auto).
/// </summary>
public sealed record LlmCall(string SystemPrompt, IReadOnlyList<LlmToolSpec> Tools, IReadOnlyList<LlmMessage> Messages, int MaxOutputTokens,
    string? Effort, string Feature, string TraceId);

public sealed record LlmUsage(int InputTokens, int OutputTokens, int CacheReadTokens, int CacheWriteTokens);

/// <summary>StopReason: end_turn | tool_use | max_tokens | refusal | pause_turn | … (provider value, lower case).</summary>
public sealed record LlmResult(IReadOnlyList<LlmContent> Content, string StopReason, LlmUsage Usage, string ModelServed);

public enum LlmErrorClass { Transient, RateLimit, Auth, InvalidRequest, ContextTooLong, Unknown }

/// <summary>Model as configured in ai.ModelCatalog. Capabilities are data (effortLevels, strictTools…), never guessed from the model name.</summary>
public sealed record ModelBinding(long ModelId, string ModelKey, string ProviderCode, string? BaseUrl, string ApiKey, ModelCapabilities Capabilities);

public sealed record ModelCapabilities(IReadOnlyList<string> EffortLevels, bool StrictTools, bool AdaptiveThinking)
{
    public static ModelCapabilities Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var effort = r.TryGetProperty("effortLevels", out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : [];
        return new ModelCapabilities(effort, r.TryGetProperty("strictTools", out var s) && s.ValueKind == JsonValueKind.True,
            r.TryGetProperty("adaptiveThinking", out var a) && a.ValueKind == JsonValueKind.True);
    }
}

/// <summary>One adapter per provider, built on the provider's official SDK (09 §3.1).</summary>
public interface ILlmProvider
{
    string ProviderCode { get; }
    Task<LlmResult> CompleteAsync(ModelBinding model, LlmCall call, TimeSpan timeout, CancellationToken ct);
    LlmErrorClass Classify(Exception ex);
}
