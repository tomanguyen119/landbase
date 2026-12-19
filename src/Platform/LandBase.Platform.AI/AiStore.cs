using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.AI;

/// <summary>
/// Evidence written by platform code (never by the model): usage per model attempt, guardrail events, tool executions. The tables are
/// append-only for the runtime login (V104). Each insert commits on its own so the evidence survives a failed request.
/// </summary>
public sealed class AiStore(IDbSession db, IDataContextAccessor ctx) : RepositoryBase(db)
{
    private long TenantId => ctx.Current.TenantId ?? throw new InvalidOperationException("AI evidence needs a tenant context.");

    public Task LogUsageAsync(UsageEntry u) => ExecAsync("""
        INSERT ai.UsageLog (TenantId, UserId, LegalEntityId, ConversationId, Feature, ModelProfileCode, ProviderCode, Model, FallbackFromModel,
                            FallbackReason, TokensIn, TokensOut, CacheReadTokens, CacheWriteTokens, Cost, LatencyMs, StopReason, TraceId, AgentCode)
        VALUES (@TenantId, @UserId, @LegalEntityId, @ConversationId, @Feature, @ProfileCode, @ProviderCode, @Model, @FallbackFromModel,
                @FallbackReason, @TokensIn, @TokensOut, @CacheReadTokens, @CacheWriteTokens, @Cost, @LatencyMs, @StopReason, @TraceId, @AgentCode);
        """, new
    {
        TenantId, u.UserId, u.LegalEntityId, u.ConversationId, u.Feature, u.ProfileCode, u.ProviderCode, u.Model, u.FallbackFromModel,
        u.FallbackReason, u.TokensIn, u.TokensOut, u.CacheReadTokens, u.CacheWriteTokens, u.Cost, u.LatencyMs, StopReason = Cut(u.StopReason, 30),
        u.TraceId, u.AgentCode,
    });

    public Task GuardrailAsync(long? conversationId, long? userId, string ruleCode, string action, string? detail, string? traceId) => ExecAsync("""
        INSERT ai.GuardrailEvent (TenantId, ConversationId, UserId, RuleCode, Action, Detail, TraceId)
        VALUES (@TenantId, @conversationId, @userId, @ruleCode, @action, @detail, @traceId);
        """, new { TenantId, conversationId, userId, ruleCode, action, detail = Cut(detail, 500), traceId });

    public Task ToolExecutionAsync(long? conversationId, string toolCode, long userId, long? legalEntityId, string status, string? policyCode,
        byte[] inputSha256, byte[]? resultSha256, int durationMs, string traceId) => ExecAsync("""
        INSERT ai.ToolExecution (TenantId, ConversationId, ToolCode, OnBehalfOfUserId, LegalEntityId, Status, PolicyCode, InputSha256, ResultSha256,
                                 DurationMs, TraceId)
        VALUES (@TenantId, @conversationId, @toolCode, @userId, @legalEntityId, @status, @policyCode, @inputSha256, @resultSha256, @durationMs, @traceId);
        """, new { TenantId, conversationId, toolCode, userId, legalEntityId, status, policyCode, inputSha256, resultSha256, durationMs, traceId });

    internal static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}

public sealed record UsageEntry(long? UserId, long? LegalEntityId, long? ConversationId, string Feature, string ProfileCode, string ProviderCode,
    string Model, string? FallbackFromModel, string? FallbackReason, int TokensIn, int TokensOut, int CacheReadTokens, int CacheWriteTokens,
    decimal Cost, int LatencyMs, string StopReason, string TraceId)
{
    /// <summary>ADR-099: the agent (or GENERAL) the call was made for; null for calls made before V162 or outside an agent.</summary>
    public string? AgentCode { get; init; }
}
