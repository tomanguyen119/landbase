using System.Data;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Integration;

public sealed class OutboxOptions
{
    public const string Section = "Outbox";
    public int BatchSize { get; set; } = 100;
    /// <summary>After this many failed attempts the message is FAILED and needs an operator (it is never dropped silently).</summary>
    public int MaxAttempts { get; set; } = 10;
    /// <summary>A claimed message is invisible to other dispatchers for this long (crash safety: it is retried afterwards).</summary>
    public int LeaseSeconds { get; set; } = 300;
}

public sealed record OutboxDispatchResult(int Claimed, int Published, int Retrying, int Failed);

/// <summary>
/// Delivers core.OutboxMessage rows to in-process <see cref="IIntegrationEventHandler"/>s (ADR-003), at least once:
/// 1. claim a batch (UPDLOCK + READPAST: several Workers never take the same row) and lease it by moving NextAttemptAt forward;
/// 2. for each handler, in a scope fixed to the event's tenant, run the handler and write core.InboxMessage in one transaction
///    (a handler already recorded in the inbox is skipped, so a retry never applies an event twice);
/// 3. all handlers done ⇒ PUBLISHED; otherwise exponential back-off, and FAILED after MaxAttempts (kept for an operator).
/// An event with no subscriber yet is PUBLISHED (delivered to zero handlers). Error text stored is the exception type and message only.
/// </summary>
public sealed class OutboxDispatcher(IDbSession db, IServiceScopeFactory scopes, IClock clock, OutboxOptions options,
    ILogger<OutboxDispatcher> logger) : IScheduledJob
{
    private sealed record Row(long Id, Guid EventId, string EventType, int EventVersion, long TenantId, long? LegalEntityId, string PayloadJson,
        string? CorrelationId, DateTime OccurredAt, int Attempts);

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var r = await DispatchAsync(ct);
        return $"claimed={r.Claimed} published={r.Published} retrying={r.Retrying} failed={r.Failed}";
    }

    public async Task<OutboxDispatchResult> DispatchAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var rows = await db.InTransactionAsync(async () => (await db.Connection.QueryAsync<Row>("""
            WITH c AS (
                SELECT TOP (@BatchSize) * FROM core.OutboxMessage WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE Status = 'PENDING' AND (NextAttemptAt IS NULL OR NextAttemptAt <= @now)
                ORDER BY Id)
            UPDATE c SET Attempts = Attempts + 1, NextAttemptAt = @lease, UpdatedAt = @now
            OUTPUT inserted.Id, inserted.EventId, inserted.EventType, inserted.EventVersion, inserted.TenantId, inserted.LegalEntityId,
                   inserted.PayloadJson, inserted.CorrelationId, inserted.OccurredAt, inserted.Attempts;
            """, new { options.BatchSize, now, lease = now.AddSeconds(options.LeaseSeconds) }, db.Transaction)).ToList(), ct: ct);

        int published = 0, retrying = 0, failed = 0;
        foreach (var row in rows.OrderBy(x => x.Id))
        {
            ct.ThrowIfCancellationRequested();
            var error = await DeliverAsync(row, ct);
            if (error is null)
            {
                await db.Connection.ExecuteAsync("""
                    UPDATE core.OutboxMessage SET Status = 'PUBLISHED', PublishedAt = @at, NextAttemptAt = NULL, LastError = NULL, UpdatedAt = @at
                    WHERE Id = @Id;
                    """, new { row.Id, at = clock.UtcNow });
                published++;
                continue;
            }
            var giveUp = row.Attempts >= options.MaxAttempts;
            var next = clock.UtcNow.AddSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Min(row.Attempts - 1, 10))));
            await db.Connection.ExecuteAsync("""
                UPDATE core.OutboxMessage SET Status = @status, NextAttemptAt = @next, LastError = @error, UpdatedAt = @at WHERE Id = @Id;
                """, new { row.Id, status = giveUp ? "FAILED" : "PENDING", next = giveUp ? (DateTime?)null : next,
                           error = error.Length > 2000 ? error[..2000] : error, at = clock.UtcNow });
            if (giveUp) { failed++; logger.LogError("Outbox event {EventId} ({EventType}) FAILED after {Attempts} attempts", row.EventId, row.EventType, row.Attempts); }
            else retrying++;
        }
        return new OutboxDispatchResult(rows.Count, published, retrying, failed);
    }

    /// <summary>Returns null when every interested handler has processed the event (now or earlier), otherwise the first error.</summary>
    private async Task<string?> DeliverAsync(Row row, CancellationToken ct)
    {
        var envelope = new OutboxEnvelope(row.EventId, row.EventType, row.EventVersion, row.TenantId, row.LegalEntityId, row.PayloadJson,
            row.CorrelationId, row.OccurredAt);
        using var probe = scopes.CreateScope();
        var handlerNames = probe.ServiceProvider.GetServices<IIntegrationEventHandler>()
            .Where(h => h.CanHandle(row.EventType, row.EventVersion)).Select(h => h.Name).ToList();
        foreach (var name in handlerNames)
        {
            try
            {
                await SystemScopes.ForTenantAsync(scopes, row.TenantId, row.CorrelationId ?? $"outbox:{row.EventId:N}", async sp =>
                {
                    var handler = sp.GetServices<IIntegrationEventHandler>().Single(h => h.Name == name);
                    var session = sp.GetRequiredService<IDbSession>();
                    await session.InTransactionAsync(async () =>
                    {
                        var inserted = await session.Connection.ExecuteAsync("""
                            INSERT core.InboxMessage (TenantId, EventId, Handler, ProcessedAt)
                            SELECT @TenantId, @EventId, @name, SYSUTCDATETIME()
                            WHERE NOT EXISTS (SELECT 1 FROM core.InboxMessage WITH (UPDLOCK, HOLDLOCK) WHERE Handler = @name AND EventId = @EventId);
                            """, new { row.TenantId, row.EventId, name }, session.Transaction);
                        if (inserted == 0) return; // already processed by this handler
                        await handler.HandleAsync(envelope, ct);
                    }, IsolationLevel.ReadCommitted, ct);
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Outbox event {EventId} ({EventType}) failed in handler {Handler}", row.EventId, row.EventType, name);
                return $"{name}: {ex.GetType().Name}: {(ex is SqlException ? "database error" : ex.Message)}";
            }
        }
        return null;
    }
}
