using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Platform.AI.Infrastructure;

/// <summary>
/// Anthropic adapter on the official C# SDK (09 §3.1). Data-driven: effort only when the catalogue lists it for the model, strict tool schemas
/// only when the model supports them; no forced tool choice (D9-04, the model decides); no sampling parameters. Thinking is left to the
/// model default (adaptive on current models); the blocks of the current turn are sent back unchanged (<see cref="OpaqueContent"/>).
/// The API key comes from the host's secret store through <see cref="ModelBinding"/>; it is never logged.
/// </summary>
public sealed class AnthropicProvider : ILlmProvider
{
    public const string Code = "ANTHROPIC";
    public string ProviderCode => Code;

    // One client (and HTTP connection pool) per key / endpoint / timeout; the cache key holds a hash of the key, never the key itself.
    private readonly ConcurrentDictionary<string, AnthropicClient> _clients = new(StringComparer.Ordinal);

    public async Task<LlmResult> CompleteAsync(ModelBinding model, LlmCall call, TimeSpan timeout, CancellationToken ct)
    {
        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(model.ApiKey)));
        var client = _clients.GetOrAdd($"{model.BaseUrl}|{timeout.TotalSeconds}|{keyHash}", _ => string.IsNullOrWhiteSpace(model.BaseUrl)
            ? new AnthropicClient { ApiKey = model.ApiKey, Timeout = timeout, MaxRetries = 1 }
            : new AnthropicClient { ApiKey = model.ApiKey, Timeout = timeout, MaxRetries = 1, BaseUrl = model.BaseUrl });
        var response = await client.Messages.Create(BuildParams(model, call), ct);
        return Map(response);
    }

    internal static MessageCreateParams BuildParams(ModelBinding model, LlmCall call)
    {
        var p = new MessageCreateParams
        {
            Model = model.ModelKey,
            MaxTokens = call.MaxOutputTokens,
            System = new List<TextBlockParam> { new() { Text = call.SystemPrompt, CacheControl = new CacheControlEphemeral() } },
            Messages = call.Messages.Select(ToParam).ToList(),
        };
        if (call.Tools.Count > 0)
            p = p with { Tools = call.Tools.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => (ToolUnion)ToTool(t, model.Capabilities.StrictTools)).ToList() };
        if (call.Effort is { } effort && model.Capabilities.EffortLevels.Contains(effort))
            p = p with { OutputConfig = new OutputConfig { Effort = ParseEffort(effort) } };
        return p;
    }

    private static Effort ParseEffort(string e) => e switch
    {
        "low" => Effort.Low, "medium" => Effort.Medium, "high" => Effort.High, "max" => Effort.Max,
        _ => JsonSerializer.Deserialize<Effort>($"\"{e}\""),
    };

    private static Tool ToTool(LlmToolSpec t, bool strict)
    {
        var props = t.InputSchema.TryGetProperty("properties", out var pr) && pr.ValueKind == JsonValueKind.Object
            ? pr.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone()) : new Dictionary<string, JsonElement>();
        var required = t.InputSchema.TryGetProperty("required", out var rq) && rq.ValueKind == JsonValueKind.Array
            ? rq.EnumerateArray().Select(x => x.GetString()!).ToList() : [];
        var tool = new Tool
        {
            Name = t.Name, Description = t.Description,
            InputSchema = new() { Properties = props, Required = required },
        };
        return strict ? tool with { Strict = true } : tool;
    }

    private static MessageParam ToParam(LlmMessage m)
    {
        var blocks = new List<ContentBlockParam>();
        foreach (var c in m.Content)
            switch (c)
            {
                case TextContent t: blocks.Add(new TextBlockParam { Text = t.Text }); break;
                case ToolUseContent u:
                    blocks.Add(new ToolUseBlockParam
                    {
                        ID = u.Id, Name = u.Name,
                        Input = u.Input.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone()),
                    });
                    break;
                case ToolResultContent r: blocks.Add(new ToolResultBlockParam { ToolUseID = r.ToolUseId, Content = r.Content, IsError = r.IsError }); break;
                case OpaqueContent o when o.ProviderCode == Code:
                    blocks.Add(new ContentBlockParam(JsonSerializer.Deserialize<JsonElement>(o.Json))); break;
                case OpaqueContent: break; // another provider's block (after a cross-provider fallback): it cannot be read here, leave it out
                default: throw new InvalidOperationException($"Content {c.GetType().Name} cannot be sent to {Code}.");
            }
        return m.Role == LlmRole.User ? new UserMessageParam { Content = blocks } : new AssistantMessageParam { Content = blocks };
    }

    internal static LlmResult Map(Message response)
    {
        var content = new List<LlmContent>();
        foreach (var block in response.Content)
        {
            if (block.TryPickText(out TextBlock? text)) content.Add(new TextContent(text.Text));
            else if (block.TryPickToolUse(out ToolUseBlock? use))
                content.Add(new ToolUseContent(use.ID, use.Name, JsonSerializer.SerializeToElement(use.Input)));
            else content.Add(new OpaqueContent(Code, JsonSerializer.Serialize(block.Json))); // thinking etc.: echoed back verbatim in this turn
        }
        var u = response.Usage;
        return new LlmResult(content, response.StopReason?.Raw() ?? "unknown",
            new LlmUsage((int)u.InputTokens, (int)u.OutputTokens, (int)(u.CacheReadInputTokens ?? 0), (int)(u.CacheCreationInputTokens ?? 0)),
            response.Model.Raw());
    }

    public LlmErrorClass Classify(Exception ex) => ex switch
    {
        AnthropicRateLimitException => LlmErrorClass.RateLimit,
        AnthropicOverloadedException or AnthropicServiceUnavailableException or Anthropic5xxException => LlmErrorClass.Transient,
        AnthropicUnauthorizedException or AnthropicForbiddenException => LlmErrorClass.Auth,
        AnthropicBadRequestException b when b.Message.Contains("prompt is too long", StringComparison.OrdinalIgnoreCase) => LlmErrorClass.ContextTooLong,
        AnthropicBadRequestException => LlmErrorClass.InvalidRequest,
        HttpRequestException or TaskCanceledException or TimeoutException => LlmErrorClass.Transient,
        _ => LlmErrorClass.Unknown,
    };
}

public static class AnthropicServiceCollectionExtensions
{
    /// <summary>Registers the Anthropic adapter. A host that registers another ILlmProvider with the same code later wins (tests use a fake).</summary>
    public static Microsoft.Extensions.DependencyInjection.IServiceCollection AddLandBaseAnthropic(
        this Microsoft.Extensions.DependencyInjection.IServiceCollection services) =>
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<ILlmProvider, AnthropicProvider>(services);
}
