namespace LandBase.Platform.Abstractions;

/// <summary>
/// A recurring background job (ADR-009). It runs in LandBase.Worker only, in its own DI scope whose data context is
/// <see cref="DataContext.System"/> without a tenant (cross-tenant infrastructure work: the Worker login is in landbase_system).
/// Work for one tenant is done in a nested scope fixed to that tenant (<c>SystemScopes.ForTenantAsync</c>). Jobs must be idempotent and safe
/// to run on several Worker instances (the scheduler also takes a distributed lock per job). Jobs never approve, post or delete business data.
/// </summary>
public interface IScheduledJob
{
    /// <summary>Runs one pass; returns a short, PII-free summary for the job log.</summary>
    Task<string> RunAsync(CancellationToken ct);
}

/// <summary>Registration of a recurring job: stable id (kebab-case), CRON expression (UTC) and the job type resolved from DI.</summary>
public sealed record ScheduledJobRegistration(string JobId, string Cron, Type JobType, string Description)
{
    public static bool IsValidId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z][a-z0-9]*(-[a-z0-9]+)*$");
}

/// <summary>In-process subscriber to integration events delivered by the outbox dispatcher (at-least-once, de-duplicated per handler).</summary>
public interface IIntegrationEventHandler
{
    /// <summary>Stable handler name (stored in core.InboxMessage): renaming it re-delivers old events.</summary>
    string Name { get; }
    bool CanHandle(string eventType, int eventVersion);
    /// <summary>Runs inside a transaction of a scope fixed to the event's tenant; the inbox row is written in the same transaction.</summary>
    Task HandleAsync(OutboxEnvelope envelope, CancellationToken ct);
}

public sealed record OutboxEnvelope(Guid EventId, string EventType, int EventVersion, long TenantId, long? LegalEntityId, string PayloadJson,
    string? CorrelationId, DateTime OccurredAt);
