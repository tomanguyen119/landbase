using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Marketing.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Marketing;

/// <summary>
/// mkt.campaign_performance – campaigns the requester may see with the funnel figures the campaign screen computes (ADR-026): cost recorded,
/// leads, conversions, cost per lead (CPL), cost per conversion, budget used. Management figures; no money is moved.
/// </summary>
public sealed class CampaignPerformanceTool(CampaignService campaigns) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("mkt.campaign_performance",
        "Hiệu quả chiến dịch marketing: kênh, thời gian, trạng thái, ngân sách kế hoạch, chi phí đã ghi nhận, số lead, lead đang mở, đã chuyển đổi, " +
        "chi phí / lead (CPL), chi phí / chuyển đổi, tỷ lệ chuyển đổi, % ngân sách đã dùng. Số liệu quản trị; chỉ để xem.",
        MarketingModule.Code, "QUERY", ActionLevel.L1Read, MarketingPermissions.CampaignView,
        AiToolOutput.ListSchema("""
            "projectId":{"type":"integer"},"status":{"type":"string","enum":["DRAFT","ACTIVE","PAUSED","ENDED","CANCELLED"]},
            "channel":{"type":"string"},"search":{"type":"string"}
            """),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var p = await campaigns.ListAsync(AiToolInput.Long(input, "projectId"), AiToolInput.Str(input, "status", 20), AiToolInput.Str(input, "channel", 50),
            AiToolInput.Str(input, "search", 100), 1, limit, ct);
        return new AiToolResult(AiToolOutput.Page(p.Total, p.Items.Select(Summary), limit), DataClass.Internal);
    }

    internal static JsonObject Summary(CampaignDto c) => new()
    {
        ["campaignId"] = c.Id, ["code"] = c.CampaignCode, ["name"] = c.CampaignName, ["projectId"] = c.ProjectId, ["channel"] = c.Channel,
        ["startDate"] = c.StartDate.ToString("yyyy-MM-dd"), ["endDate"] = c.EndDate?.ToString("yyyy-MM-dd"), ["status"] = c.Status,
        ["plannedBudget"] = c.PlannedBudget, ["costTotal"] = c.Stats.CostTotal, ["leads"] = c.Stats.Leads, ["openLeads"] = c.Stats.OpenLeads,
        ["converted"] = c.Stats.Converted, ["costPerLead"] = c.Stats.CostPerLead, ["costPerConversion"] = c.Stats.CostPerConversion,
        ["conversionRatePct"] = c.Stats.ConversionRatePct, ["budgetUsedPct"] = c.Stats.BudgetUsedPct,
    };
}

/// <summary>AI context protocol: the campaign on screen.</summary>
public sealed class CampaignContextResolver(CampaignService campaigns) : AiContextResolver
{
    public override string EntityType => "mkt.Campaign";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(CampaignPerformanceTool.Summary(await campaigns.GetAsync(id, ct)), DataClass.Internal);
}
