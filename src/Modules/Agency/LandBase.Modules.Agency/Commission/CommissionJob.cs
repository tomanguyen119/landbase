using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Agency.Commission;

/// <summary>
/// Hourly (ADR-076): recalculates the agency commission of every tenant that has an ACTIVE commission policy. The recalculation reads the deals as they are
/// now, so it is idempotent and catches up anything a missed run or an out-of-order event would have lost – safer than reacting to each event. One tenant
/// failing does not stop the others. It never moves money, never approves, never posts.
/// </summary>
public sealed class CommissionRecalcJob(IDbSession db, IServiceScopeFactory scopes, IClock clock) : IScheduledJob
{
    public const string JobId = "agy-commission-recalc";

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var tenants = (await db.Connection.QueryAsync<long>(
            "SELECT DISTINCT TenantId FROM agy.CommissionPolicy WHERE Status = 'ACTIVE' AND IsDeleted = 0;")).ToList();
        int created = 0, updated = 0, reversed = 0, recognised = 0, failed = 0;
        foreach (var t in tenants)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var r = await SystemScopes.ForTenantAsync(scopes, t, $"job:{JobId}:{clock.UtcNow:yyyyMMddHH}",
                    sp => sp.GetRequiredService<CommissionEngine>().RecalculateAsync(null, null, null, ct));
                // ADR-080: deferred commission of units handed over / deals ended → recognition events (sources of journal drafts; nothing posted)
                recognised += await SystemScopes.ForTenantAsync(scopes, t, $"job:{JobId}:rec:{clock.UtcNow:yyyyMMddHH}",
                    sp => sp.GetRequiredService<CommissionRecognition>().RunAsync(ct));
                created += r.Created;
                updated += r.Updated;
                reversed += r.Reversed;
            }
            catch (AppException) { failed++; }
        }
        return $"tenants={tenants.Count} created={created} updated={updated} reversed={reversed} recognised={recognised} failed={failed}";
    }
}
