using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Crm;

/// <summary><see cref="ILeadStatistics"/>: counts only, per campaign, within the caller's legal entities (row-level security).</summary>
internal sealed class LeadStatistics(IDbSession db) : RepositoryBase(db), ILeadStatistics
{
    public async Task<IReadOnlyDictionary<long, CampaignLeadStats>> ByCampaignAsync(IReadOnlyCollection<long> campaignIds, CancellationToken ct = default)
    {
        if (campaignIds.Count == 0) return new Dictionary<long, CampaignLeadStats>();
        var rows = await QueryAsync<CampaignLeadStats>("""
            SELECT l.CampaignId, COUNT(*) AS Leads,
                   SUM(CASE WHEN l.Status IN ('NEW', 'CONTACTING', 'QUALIFIED') THEN 1 ELSE 0 END) AS [Open],
                   SUM(CASE WHEN l.Status = 'CONVERTED' THEN 1 ELSE 0 END) AS Converted,
                   SUM(CASE WHEN l.Status IN ('UNQUALIFIED', 'LOST', 'DUPLICATE') THEN 1 ELSE 0 END) AS Closed
            FROM crm.Lead l
            WHERE l.IsDeleted = 0 AND l.CampaignId IN @ids
            GROUP BY l.CampaignId;
            """, new { ids = campaignIds.ToArray() });
        return rows.ToDictionary(r => r.CampaignId);
    }
}
