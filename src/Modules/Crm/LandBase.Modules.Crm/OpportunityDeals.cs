using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary><see cref="IOpportunityDeals"/> (ADR-116): read the opportunity of a deal; move it forward with the deal, in the caller's transaction.</summary>
internal sealed class OpportunityDeals(IDbSession db, ICurrentUser me, IAuditLog audit, IOutbox outbox) : RepositoryBase(db), IOpportunityDeals
{
    private static readonly string[] Order = ["NEW", "NEEDS_IDENTIFIED", "SITE_VISIT", "NEGOTIATION", "HOLD", "DEPOSIT"];

    public Task<OpportunityDealInfo?> GetAsync(long opportunityId, CancellationToken ct = default) =>
        FirstAsync<OpportunityDealInfo>("""
            SELECT Id, OpportunityCode, LegalEntityId, CustomerId, ProjectId, OwnerUserId, AgencyPartnerId, Stage, TransactionId
            FROM crm.Opportunity WHERE Id = @opportunityId AND IsDeleted = 0;
            """, new { opportunityId });

    public async Task AdvanceForDealAsync(long opportunityId, long transactionId, string stage, CancellationToken ct = default)
    {
        if (stage is not ("HOLD" or "DEPOSIT")) throw new ArgumentOutOfRangeException(nameof(stage));
        var o = await FirstAsync<(long Id, long LegalEntityId, long CustomerId, long ProjectId, string Stage, long? TransactionId)>("""
            SELECT Id, LegalEntityId, CustomerId, ProjectId, Stage, TransactionId FROM crm.Opportunity WITH (UPDLOCK, ROWLOCK)
            WHERE Id = @opportunityId AND IsDeleted = 0;
            """, new { opportunityId });
        if (o == default || Array.IndexOf(Order, o.Stage) < 0) return;   // closed (WON / LOST): a person decides, the deal does not reopen it
        var raise = Array.IndexOf(Order, o.Stage) < Array.IndexOf(Order, stage);
        if (!raise && o.TransactionId == transactionId) return;
        var to = raise ? stage : o.Stage;
        long? userId = me.IsAuthenticated ? me.UserId : null;
        await ExecAsync("""
            UPDATE crm.Opportunity SET Stage = @to, TransactionId = @transactionId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @opportunityId;
            """, new { to, transactionId, userId, opportunityId });
        await audit.WriteAsync("DEAL_LINK", OpportunityService.Entity, opportunityId, before: new { o.Stage, o.TransactionId },
            after: new { stage = to, transactionId }, legalEntityId: o.LegalEntityId, ct: ct);
        if (raise)
            await outbox.EnqueueAsync(new OpportunityStageChanged(me.TenantId, o.LegalEntityId, opportunityId, o.CustomerId, o.ProjectId, o.Stage, to, null), ct);
    }
}

/// <summary><see cref="ICrmFunnelSource"/> (ADR-116): CRM counts of the sales funnel, in the caller's legal entities (row-level security).</summary>
internal sealed class CrmFunnelSource(IDbSession db) : RepositoryBase(db), ICrmFunnelSource
{
    public async Task<CrmFunnelCounts> CountsAsync(IReadOnlyCollection<long>? projectIds, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = BusinessPeriod.Utc(from, to);
        var p = new { all = projectIds is null, ids = (projectIds ?? []).DefaultIfEmpty(-1).ToArray(), start, end };
        return (await FirstAsync<CrmFunnelCounts>("""
            SELECT
              (SELECT COUNT(*) FROM crm.Lead l WHERE l.IsDeleted = 0 AND l.Status <> 'DUPLICATE' AND l.CreatedAt >= @start AND l.CreatedAt < @end
                 AND (@all = 1 OR l.ProjectId IN @ids)) AS Leads,
              (SELECT COUNT(*) FROM crm.Lead l WHERE l.IsDeleted = 0 AND l.Status IN ('QUALIFIED','CONVERTED') AND l.CreatedAt >= @start AND l.CreatedAt < @end
                 AND (@all = 1 OR l.ProjectId IN @ids)) AS LeadsQualified,
              (SELECT COUNT(*) FROM crm.Lead l WHERE l.IsDeleted = 0 AND l.Status = 'CONVERTED' AND l.CreatedAt >= @start AND l.CreatedAt < @end
                 AND (@all = 1 OR l.ProjectId IN @ids)) AS LeadsConverted,
              (SELECT COUNT(*) FROM crm.Lead l WHERE l.IsDeleted = 0 AND l.Status IN ('LOST','UNQUALIFIED') AND l.CreatedAt >= @start AND l.CreatedAt < @end
                 AND (@all = 1 OR l.ProjectId IN @ids)) AS LeadsLost,
              (SELECT COUNT(*) FROM crm.Opportunity o WHERE o.IsDeleted = 0 AND o.CreatedAt >= @start AND o.CreatedAt < @end
                 AND (@all = 1 OR o.ProjectId IN @ids)) AS Opportunities,
              (SELECT COUNT(*) FROM crm.Opportunity o WHERE o.IsDeleted = 0 AND o.Stage = 'WON' AND o.CreatedAt >= @start AND o.CreatedAt < @end
                 AND (@all = 1 OR o.ProjectId IN @ids)) AS OpportunitiesWon,
              (SELECT COUNT(*) FROM crm.Opportunity o WHERE o.IsDeleted = 0 AND o.Stage = 'LOST' AND o.CreatedAt >= @start AND o.CreatedAt < @end
                 AND (@all = 1 OR o.ProjectId IN @ids)) AS OpportunitiesLost,
              (SELECT COUNT(*) FROM crm.Activity a LEFT JOIN crm.Opportunity o ON o.Id = a.OpportunityId LEFT JOIN crm.Lead l ON l.Id = a.LeadId
                 WHERE a.IsDeleted = 0 AND a.ActivityType = 'SITE_VISIT' AND a.DoneAt >= @start AND a.DoneAt < @end
                   AND (@all = 1 OR o.ProjectId IN @ids OR l.ProjectId IN @ids)) AS SiteVisits;
            """, p))!;
    }
}

/// <summary>A period of business dates (Vietnam) as UTC bounds [start, end) for created-at columns.</summary>
internal static class BusinessPeriod
{
    public static (DateTime Start, DateTime End) Utc(DateOnly from, DateOnly to) =>
        (TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), SystemClock.VietnamTimeZone),
         TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), SystemClock.VietnamTimeZone));
}
