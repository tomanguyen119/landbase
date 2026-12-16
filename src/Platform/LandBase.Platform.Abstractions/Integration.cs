namespace LandBase.Platform.Abstractions;

/// <summary>Integration event published by a module (name "Domain.PastTense", e.g. "Property.StatusChanged"). Payload must be ids + facts, no PII.</summary>
public interface IIntegrationEvent
{
    string EventType { get; }
    int EventVersion { get; }
    long TenantId { get; }
    long? LegalEntityId { get; }
}

/// <summary>
/// Transactional outbox: the event row is written in the caller's open transaction, so it is published if and only if the
/// business change commits (ADR-003).
/// </summary>
public interface IOutbox
{
    Task<Guid> EnqueueAsync(IIntegrationEvent evt, CancellationToken ct = default);
}
