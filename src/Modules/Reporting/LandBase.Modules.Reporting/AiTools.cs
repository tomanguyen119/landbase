using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Reporting;

/// <summary>
/// rpt.dashboard_kpis – the M01 KPIs the requester may see (ADR-028). Same service as the dashboard screen: permission, project scope and KPI
/// hiding apply; values come with their definition so the assistant explains, never invents, a number.
/// </summary>
public sealed class DashboardKpisTool(DashboardService dashboard) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("rpt.dashboard_kpis",
        "Các chỉ số điều hành (tồn kho, bán hàng, CRM, thu tiền, bàn giao) theo từ điển KPI, trong phạm vi dự án người dùng được xem. " +
        "Mỗi chỉ số kèm định nghĩa, đơn vị và loại thời gian (tại ngày / trong kỳ). Chỉ để xem.",
        ReportingModule.Code, "QUERY", ActionLevel.L1Read, ReportingPermissions.DashboardView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"from":{"type":"string","description":"yyyy-MM-dd"},"to":{"type":"string","description":"yyyy-MM-dd"},"group":{"type":"string","enum":["INVENTORY","SALES","CRM","COLLECTION","HANDOVER"]}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var d = await dashboard.GetAsync(AiToolInput.Long(input, "projectId"), AiToolInput.Date(input, "from"), AiToolInput.Date(input, "to"), ct);
        var group = AiToolInput.Str(input, "group", 20);
        return new AiToolResult(new JsonObject
        {
            ["from"] = d.From.ToString("yyyy-MM-dd"), ["to"] = d.To.ToString("yyyy-MM-dd"), ["asOf"] = d.AsOf.ToString("yyyy-MM-dd"),
            ["projectId"] = d.ProjectId, ["hiddenCount"] = d.HiddenCount,
            ["kpis"] = new JsonArray(d.Kpis.Where(k => group is null || string.Equals(k.Group, group, StringComparison.OrdinalIgnoreCase))
                .Select(k => (JsonNode)new JsonObject
                {
                    ["code"] = k.Code, ["group"] = k.Group, ["name"] = k.Name, ["definition"] = k.Definition, ["unit"] = k.Unit,
                    ["timeKind"] = k.TimeKind, ["value"] = k.Value,
                }).ToArray()),
        }, DataClass.Internal);
    }
}
