using System.Text.Json.Nodes;
using LandBase.SharedKernel;

namespace LandBase.Platform.AI.Abstractions;

/// <summary>
/// A screen entity the assistant can read (ADR-029 context protocol, generalised by ADR-099): the module loads the record with its own query
/// service – the same permission checks, project scope and row-level security as the detail page – and returns a pruned summary. A record the
/// user cannot see (not found, forbidden, step-up needed) resolves to null and is dropped from the question.
/// </summary>
public abstract class AiContextResolver : IAiContextEntityResolver
{
    public abstract string EntityType { get; }
    protected abstract Task<AiToolResult> LoadAsync(long id, CancellationToken ct);

    public async Task<AiToolResult?> SummaryAsync(long id, CancellationToken ct)
    {
        try { return await LoadAsync(id, ct); }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException or AccessDeniedException or StepUpRequiredException) { return null; }
    }
}

/// <summary>Turns a screen DTO into a bounded summary for the model: drops named properties (personal data, row versions, file ids), keeps at
/// most <see cref="MaxItems"/> items per list and <see cref="MaxText"/> characters per text.</summary>
public static class AiContextSummary
{
    public const int MaxItems = 10;
    public const int MaxText = 500;
    private static readonly string[] AlwaysDropped = ["rowVersion", "customFields"];

    public static JsonObject Of<T>(T dto, params string[] drop)
    {
        var node = AiToolOutput.Node(dto) as JsonObject ?? [];
        var dropped = new HashSet<string>(AlwaysDropped.Concat(drop), StringComparer.OrdinalIgnoreCase);
        Prune(node, dropped, 0);
        return node;
    }

    private static void Prune(JsonNode? node, HashSet<string> drop, int depth)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).ToList())
                {
                    if (drop.Contains(key) || depth > 4) { o.Remove(key); continue; }
                    if (o[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > MaxText) o[key] = s[..MaxText] + "…";
                    else Prune(o[key], drop, depth + 1);
                }
                break;
            case JsonArray a:
                while (a.Count > MaxItems) a.RemoveAt(a.Count - 1);
                foreach (var item in a) Prune(item, drop, depth + 1);
                break;
        }
    }
}
