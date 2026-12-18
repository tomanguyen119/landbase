using System.Text.Json;
using System.Text.Json.Serialization;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Integration;

/// <summary>
/// Writes integration events into core.OutboxMessage inside the caller's open transaction (ADR-003). Refuses to write outside a
/// transaction: an event written separately from the business change could be published for a change that rolled back.
/// The tenant of the event must be the tenant of the data context (RLS block predicate enforces it too).
/// </summary>
public sealed class OutboxWriter(IDbSession db, IDataContextAccessor ctx, IClock clock) : RepositoryBase(db), IOutbox
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<Guid> EnqueueAsync(IIntegrationEvent evt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (Db.Transaction is null)
            throw new InvalidOperationException("Outbox events must be written inside the business transaction (IDbSession.InTransactionAsync).");
        var c = ctx.Current;
        if (!c.IsSystem && c.TenantId != evt.TenantId)
            throw new InvalidOperationException($"Event tenant {evt.TenantId} differs from the data context tenant {c.TenantId}.");

        var id = Guid.NewGuid();
        await ExecAsync("""
            INSERT INTO core.OutboxMessage (TenantId, EventId, EventType, EventVersion, LegalEntityId, PayloadJson, CorrelationId, OccurredAt,
                                            Status, CreatedBy)
            VALUES (@TenantId, @EventId, @EventType, @EventVersion, @LegalEntityId, @PayloadJson, @CorrelationId, @OccurredAt, 'PENDING', @UserId);
            """, new
        {
            evt.TenantId, EventId = id, evt.EventType, evt.EventVersion, evt.LegalEntityId,
            PayloadJson = JsonSerializer.Serialize(evt, evt.GetType(), Json), c.CorrelationId, OccurredAt = clock.UtcNow, c.UserId,
        });
        return id;
    }
}

public static class IntegrationServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseOutbox(this IServiceCollection services)
    {
        services.AddScoped<IOutbox, OutboxWriter>();
        return services;
    }

    /// <summary>Worker only: the dispatcher job (every minute) that delivers outbox rows to in-process handlers.</summary>
    public static IServiceCollection AddLandBaseOutboxDispatcher(this IServiceCollection services, OutboxOptions? options = null)
    {
        services.AddSingleton(options ?? new OutboxOptions());
        services.AddScheduledJob<OutboxDispatcher>("outbox-dispatch", "* * * * *", "Phát sự kiện tích hợp từ hộp thư đi (ADR-003)");
        services.AddScheduledJob<IdempotencyCleanupJob>("idempotency-cleanup", "17 * * * *", "Xóa khóa chống gửi trùng đã hết hạn (ADR-053)");
        return services;
    }
}
