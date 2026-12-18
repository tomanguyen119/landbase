using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Integration;

/// <summary>
/// Removes expired Idempotency-Key records (ADR-053) across tenants, in batches. Only infrastructure rows: no business data is touched.
/// A record still "in progress" is removed too once expired – the key can then be used again, which is the documented trade-off.
/// </summary>
public sealed class IdempotencyCleanupJob(IDbSession db, IClock clock) : IScheduledJob
{
    public async Task<string> RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        int total = 0, n;
        do
        {
            ct.ThrowIfCancellationRequested();
            n = await db.Connection.ExecuteAsync("DELETE TOP (5000) FROM core.IdempotencyRecord WHERE ExpiresAt < @now;", new { now });
            total += n;
        } while (n == 5000);
        return $"deleted={total}";
    }
}
