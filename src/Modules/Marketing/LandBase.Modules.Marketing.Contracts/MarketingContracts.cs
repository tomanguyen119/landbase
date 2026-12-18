namespace LandBase.Modules.Marketing.Contracts;

/// <summary>Permissions of M07 slice 1 (05 §7 mkt.*; ADR-026).</summary>
public static class MarketingPermissions
{
    public const string CampaignView = "mkt.campaign.view";
    /// <summary>Create campaigns, run / pause / end / cancel them.</summary>
    public const string CampaignManage = "mkt.campaign.manage";
    /// <summary>Record campaign costs from invoices / vendor confirmations and void wrong entries.</summary>
    public const string CostManage = "mkt.cost.manage";
}

/// <summary>Whether a new lead of <c>legalEntityId</c> / project may be attributed to a campaign.</summary>
public sealed record CampaignLeadCheck(bool Allowed, string? Code, string? Message);

/// <summary>Read side of M07 for other modules (no permission check: the caller checks its own permission).</summary>
public interface IMarketingDirectory
{
    Task<CampaignLeadCheck> CheckLeadCampaignAsync(long campaignId, long legalEntityId, long? projectId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> campaignIds, CancellationToken ct = default);
}
