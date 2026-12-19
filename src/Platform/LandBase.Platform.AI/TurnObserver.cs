namespace LandBase.Platform.AI;

/// <summary>One tool call of a turn as the platform handled it: the name the model asked for, the tool it resolved to and the outcome
/// (SUCCEEDED | DENIED | FAILED | OUT_OF_SCOPE | LIMIT).</summary>
public sealed record AiTurnToolCall(string WireName, string ToolCode, string Status, bool IsError);

/// <summary>What happened in one assistant turn (ADR-100): routing, the tools offered and called, the outcome and the grounding check.
/// Metadata only – no question, answer or tool data – so an observer never widens what is logged beyond the data policy.</summary>
public sealed record AiTurnTrace(long ConversationId, long MessageId, string AgentCode, string RouteMethod, IReadOnlyList<string> OfferedTools,
    IReadOnlyList<AiTurnToolCall> ToolCalls, string Status, GroundingResult Grounding, int ModelRounds, long ElapsedMs, string TraceId);

/// <summary>
/// Seam for the AI evaluation suite (ADR-100) and for monitoring: notified after every completed turn of the assistant, in the requester's
/// scope. Observers must not throw and must not write business data; none is registered in production by default.
/// </summary>
public interface IAiTurnObserver
{
    Task OnTurnCompletedAsync(AiTurnTrace trace, CancellationToken ct);
}
