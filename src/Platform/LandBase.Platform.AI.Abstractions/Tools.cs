using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LandBase.Platform.AI.Abstractions;

/// <summary>The five AI action levels of the master prompt. Slice 1 runs L1 (read) and L2 (suggest) only.</summary>
public enum ActionLevel { L1Read = 1, L2Suggest = 2, L3Draft = 3, L4ExecuteWithApproval = 4, L5Autonomous = 5 }

public enum ResultTrust { Trusted, Untrusted }

/// <summary>Sensitivity of data sent to a model (09 §2.2 ai.DataPolicy). Ordered: a higher value is more sensitive.</summary>
public enum DataClass { Public = 0, Internal = 1, Confidential = 2, Secret = 3 }

/// <summary>
/// A tool the assistant may call. Code is "{schema}.{snake_name}". Every tool runs under the identity of the person asking (AS_REQUESTER):
/// the same permission checks and row-level security as the screens; the model never chooses whose data it sees.
/// </summary>
public sealed record ToolDescriptor(string Code, string Description, string OwnerModule, string Category, ActionLevel Level,
    string? RequiredPermission, JsonElement InputSchema, ResultTrust ResultTrust, DataClass DataClass);

public sealed record AiToolContext(long TenantId, long UserId, IReadOnlyList<long> LegalEntityIds, AiEntityRef? CurrentEntity, string TraceId);

/// <summary>Result data (ids + facts, no secrets); <see cref="DataClass"/> may be higher than the descriptor's when a row is classified.</summary>
public sealed record AiToolResult(JsonNode Data, DataClass DataClass);

public interface IAiTool
{
    ToolDescriptor Descriptor { get; }
    Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct);
}

/// <summary>The entity the user is looking at (AI Context protocol 09 §5), as verified by the server under the user's permissions.</summary>
public sealed record AiEntityRef(string Type, long Id);

/// <summary>Resolves a screen entity type for the context protocol, under the caller's permissions; null = no access or does not exist.</summary>
public interface IAiContextEntityResolver
{
    string EntityType { get; }
    Task<AiToolResult?> SummaryAsync(long id, CancellationToken ct);
}

/// <summary>
/// Registration rules enforced in code (not by prompt): in slice 1 only QUERY tools at L1/L2 exist; names that suggest approving, signing,
/// posting, paying, deleting, changing status or permissions are refused whatever their category (09 §8 forbidden list, D9-10).
/// </summary>
public static partial class AiToolRules
{
    public const ActionLevel MaxLevelSlice1 = ActionLevel.L2Suggest;
    public static readonly IReadOnlySet<string> AllowedCategories = new HashSet<string>(StringComparer.Ordinal) { "QUERY" };

    [GeneratedRegex("approve|duyet|sign|post|pay|refund|transfer|delete|remove|purge|gate_confirm|set_status|change_status|confirm|eligib|complete_handover|grant|permission|role_assign",
        RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenName();

    [GeneratedRegex("^[a-z][a-z0-9]*\\.[a-z][a-z0-9_]{1,60}$")]
    private static partial Regex CodePattern();

    public static void Validate(ToolDescriptor d)
    {
        if (!CodePattern().IsMatch(d.Code)) throw new InvalidOperationException($"AI tool code '{d.Code}' must be '{{schema}}.{{snake_name}}'.");
        if (ForbiddenName().IsMatch(d.Code)) throw new InvalidOperationException($"AI tool '{d.Code}' names a forbidden action (09 §8).");
        if (!AllowedCategories.Contains(d.Category)) throw new InvalidOperationException($"AI tool '{d.Code}': category {d.Category} is not allowed (read/suggest only).");
        if (d.Level > MaxLevelSlice1) throw new InvalidOperationException($"AI tool '{d.Code}': level {d.Level} is above {MaxLevelSlice1}.");
        if (d.InputSchema.ValueKind != JsonValueKind.Object) throw new InvalidOperationException($"AI tool '{d.Code}': input schema must be an object.");
        if (string.IsNullOrWhiteSpace(d.Description)) throw new InvalidOperationException($"AI tool '{d.Code}': description is required.");
    }

    /// <summary>Provider-safe tool name (Anthropic: ^[a-zA-Z0-9_-]{1,64}$): "doc.search_documents" → "doc__search_documents".</summary>
    public static string WireName(string code) => code.Replace(".", "__");
}

/// <summary>Input helpers for tools written in business modules (strict: wrong types are refused, strings are trimmed and bounded).</summary>
public static class AiToolInput
{
    public static JsonElement Schema(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public static string? Str(JsonElement input, string name, int maxLength = 200)
    {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.String) throw new ArgumentException($"{name} must be a string.");
        var s = v.GetString()!.Trim();
        if (s.Length > maxLength) throw new ArgumentException($"{name} is too long.");
        return s.Length == 0 ? null : s;
    }

    public static long? Long(JsonElement input, string name)
    {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out var n) || n <= 0) throw new ArgumentException($"{name} must be a positive integer.");
        return n;
    }

    public static bool? Bool(JsonElement input, string name) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : null;

    public static DateOnly? Date(JsonElement input, string name) =>
        Str(input, name, 10) is { } s ? DateOnly.ParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>ADR-099: the number of rows a list tool returns – "limit" from the model, never above <see cref="AiToolOutput.MaxRows"/>.</summary>
    public static int Limit(JsonElement input, int defaultRows = 20) =>
        (int)Math.Min(Long(input, "limit") ?? defaultRows, AiToolOutput.MaxRows);

    /// <summary>The "limit" property every list tool accepts (merged into its schema by <see cref="AiToolOutput.ListSchema"/>).</summary>
    public const string LimitProperty = "\"limit\":{\"type\":\"integer\",\"description\":\"Số dòng tối đa (mặc định 20, tối đa 50)\"}";
}

/// <summary>
/// Output helpers for list tools (ADR-099): every list is cut at a row limit and says so (total, returned, truncated), so the model never
/// believes it saw everything when it did not. Results carry ids and facts only.
/// </summary>
public static class AiToolOutput
{
    /// <summary>Hard ceiling on rows a tool hands to the model in one call.</summary>
    public const int MaxRows = 50;

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static JsonObject Page(long total, IEnumerable<JsonNode?> items, int limit)
    {
        var rows = items.Take(Math.Min(limit, MaxRows)).ToArray();
        return new JsonObject
        {
            ["total"] = total, ["returned"] = rows.Length, ["limit"] = limit, ["truncated"] = total > rows.Length, ["items"] = new JsonArray(rows),
        };
    }

    public static JsonNode? Node<T>(T value) => JsonSerializer.SerializeToNode(value, Json);

    /// <summary>An object schema with the given properties plus "limit"; no other property is accepted.</summary>
    public static JsonElement ListSchema(string properties) =>
        AiToolInput.Schema("{\"type\":\"object\",\"properties\":{" + (properties.Length == 0 ? "" : properties + ",") + AiToolInput.LimitProperty +
                           "},\"additionalProperties\":false}");
}
