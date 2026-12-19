using System.Text.Encodings.Web;
using System.Text.Json;

namespace LandBase.Platform.AI.Abstractions;

/// <summary>
/// One block of data the draft is based on. <paramref name="Trusted"/> = produced by the system (amounts, dates, numbers); text written by
/// customers or staff (ticket subject, description, replies) is NOT trusted: it is fenced and labelled as data, never as instructions.
/// </summary>
public sealed record AiDraftSource(string Name, string Json, bool Trusted)
{
    // Vietnamese stays readable (guardrail checks see the real text); '<' and '>' are escaped by the fence.
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static AiDraftSource Of(string name, object data, bool trusted) => new(name, JsonSerializer.Serialize(data, Options), trusted);
}

/// <summary>
/// A request for a text draft (ADR-072). The business module has already checked the caller's permission on the record and loaded only data
/// the caller may see; <see cref="Task"/> is fixed text written in code (never user input). <see cref="SubjectEntity"/> / <see cref="SubjectId"/>
/// name the record the draft is for (written to the audit log as a suggestion).
/// </summary>
public sealed record AiDraftRequest(string Feature, string SubjectEntity, long SubjectId, long? LegalEntityId, string Task,
    IReadOnlyList<AiDraftSource> Sources, DataClass DataClass, int MaxChars = 2000)
{
    /// <summary>ADR-099: the agent the usage is attributed to (cost by agent), e.g. CUSTOMER_SERVICE for a ticket reply draft.</summary>
    public string? AgentCode { get; init; }
}

/// <param name="Status">DRAFTED | MODEL_REFUSED | INCOMPLETE (cut at the output limit).</param>
public sealed record AiDraft(string Text, string Status, string? Model, bool FallbackUsed, IReadOnlyList<string> Notices, string TraceId);

/// <summary>
/// AI level DRAFT: the model writes text, a person edits and sends it with the normal screen. The drafter goes through the same gateway as
/// the assistant (kill switch, profile, approved data policy, PII handling, budget, usage log, fallback), with NO tools; it saves nothing
/// except evidence (usage, guardrail events, an audit entry marked as a suggestion) and sends nothing.
/// </summary>
public interface IAiDrafter
{
    Task<AiDraft> DraftAsync(AiDraftRequest request, CancellationToken ct = default);

    /// <summary>Whether drafting can run for the caller now (assistant permission, AI on, a draft profile with a model allowed for
    /// <paramref name="dataClass"/>). Used by screens to hide the button; budget is checked only when a draft is asked for.</summary>
    Task<bool> IsAvailableAsync(DataClass dataClass, CancellationToken ct = default);
}
