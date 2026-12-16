using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Platform.AI;

/// <summary>
/// The tools the assistant may call, validated at start-up by <see cref="AiToolRules"/> (slice 1: QUERY tools at L1/L2 only, no
/// forbidden verbs). The list sent to the model is fixed and ordered by name, so the prompt prefix stays cacheable.
/// </summary>
public sealed class AiToolRegistry
{
    private readonly Dictionary<string, IAiTool> _byWireName;

    public AiToolRegistry(IEnumerable<IAiTool> tools)
    {
        _byWireName = new Dictionary<string, IAiTool>(StringComparer.Ordinal);
        foreach (var t in tools)
        {
            AiToolRules.Validate(t.Descriptor);
            if (!_byWireName.TryAdd(AiToolRules.WireName(t.Descriptor.Code), t))
                throw new InvalidOperationException($"AI tool {t.Descriptor.Code} is registered twice.");
        }
        Specs = _byWireName.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new LlmToolSpec(kv.Key, kv.Value.Descriptor.Description, kv.Value.Descriptor.InputSchema)).ToList();
    }

    public IReadOnlyList<LlmToolSpec> Specs { get; }
    public IReadOnlyCollection<ToolDescriptor> Descriptors => _byWireName.Values.Select(t => t.Descriptor).ToList();
    public IAiTool? Find(string wireName) => _byWireName.GetValueOrDefault(wireName);
}

/// <summary>Outcome of one tool call as handed back to the model.</summary>
public sealed record ToolOutcome(string ToolCode, string Content, bool IsError, DataClass DataClass, string Status);

/// <summary>
/// Runs a tool for the model AS_REQUESTER (09 §4): in the requester's own DI scope, so the same permission checks and row-level security
/// apply as on the screens. A missing permission is reported to the model as a refusal (not an exception) so it can tell the user; every
/// call is written to ai.ToolExecution with SHA-256 of input and result (not the data itself).
/// </summary>
public sealed class AiToolExecutor(AiToolRegistry registry, IPermissionChecker permissions, ICurrentUser me, AiStore store)
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // Vietnamese stays readable; '<' '>' are escaped by the fence
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public async Task<ToolOutcome> ExecuteAsync(string wireName, JsonElement input, AiToolContext context, long? conversationId, CancellationToken ct)
    {
        var inputHash = SHA256.HashData(Encoding.UTF8.GetBytes(input.GetRawText()));
        var legalEntityId = me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : (long?)null;
        var tool = registry.Find(wireName);
        if (tool is null)
        {
            await store.ToolExecutionAsync(conversationId, AiStore.Cut(wireName, 100)!, me.UserId, legalEntityId, "DENIED", "UNKNOWN_TOOL", inputHash, null, 0,
                context.TraceId);
            return new ToolOutcome(wireName, "Công cụ không tồn tại.", true, DataClass.Public, "DENIED");
        }

        var d = tool.Descriptor;
        if (d.RequiredPermission is { } perm && !permissions.Has(perm))
        {
            await store.ToolExecutionAsync(conversationId, d.Code, me.UserId, legalEntityId, "DENIED", "NO_PERMISSION", inputHash, null, 0, context.TraceId);
            return new ToolOutcome(d.Code,
                $"Người dùng không có quyền '{perm}' nên không xem được dữ liệu này. Hãy nói rõ cho người dùng; không suy đoán nội dung.", true,
                DataClass.Public, "DENIED");
        }

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await tool.ExecuteAsync(input, context, ct);
            var json = result.Data.ToJsonString(Json);
            await store.ToolExecutionAsync(conversationId, d.Code, me.UserId, legalEntityId, "SUCCEEDED", null, inputHash,
                SHA256.HashData(Encoding.UTF8.GetBytes(json)), (int)sw.ElapsedMilliseconds, context.TraceId);
            var cls = result.DataClass > d.DataClass ? result.DataClass : d.DataClass;
            return new ToolOutcome(d.Code, AiGuardrails.Fence(d.Code, d.ResultTrust == ResultTrust.Trusted, json), false, cls, "SUCCEEDED");
        }
        catch (Exception ex) when (ex is AppException or JsonException or ArgumentException or FormatException or InvalidOperationException)
        {
            // Business errors (no access, not found, step-up needed, invalid input) go back to the model with a safe message only.
            var (status, code, message) = ex switch
            {
                StepUpRequiredException => ("DENIED", "STEP_UP_REQUIRED", "Dữ liệu này cần người dùng xác thực lại trên màn hình nghiệp vụ."),
                ForbiddenException or AccessDeniedException => ("DENIED", "FORBIDDEN", "Người dùng không có quyền xem dữ liệu này."),
                NotFoundException => ("FAILED", "NOT_FOUND", "Không tìm thấy dữ liệu (hoặc người dùng không có quyền xem)."),
                AppException a => ("FAILED", a.Code, a.Message),
                _ => ("FAILED", "INVALID_INPUT", "Tham số gọi công cụ không hợp lệ."),
            };
            await store.ToolExecutionAsync(conversationId, d.Code, me.UserId, legalEntityId, status, AiStore.Cut(code, 50), inputHash, null,
                (int)sw.ElapsedMilliseconds, context.TraceId);
            return new ToolOutcome(d.Code, message, true, DataClass.Public, status);
        }
    }
}

/// <summary>Small helpers for tool input and schemas.</summary>
internal static class ToolInput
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

    public static bool? Bool(JsonElement input, string name) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : null;

    public static DateOnly? Date(JsonElement input, string name) =>
        Str(input, name, 10) is { } s ? DateOnly.ParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null;

    public static JsonNode? Node<T>(T value) => JsonSerializer.SerializeToNode(value, AiToolExecutor.Json);
}
