using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Construction;

/// <summary>ops.milestone_list – construction milestones of the projects in scope (ADR-036). Read only: the assistant never reports or confirms progress.</summary>
public sealed class MilestoneListTool(MilestoneService milestones) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("ops.milestone_list",
        "Mốc tiến độ thi công trong phạm vi dự án người dùng được xem: mã, tên, ngày kế hoạch, ngày đạt, trạng thái (PLANNED, REPORTED, CONFIRMED, " +
        "CANCELLED) và số đợt thu đã đến hạn theo mốc. Chỉ để xem; trợ lý không báo cáo hay xác nhận tiến độ.",
        ConstructionModule.Code, "QUERY", ActionLevel.L1Read, Contracts.ConstructionPermissions.MilestoneView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"status":{"type":"string","enum":["PLANNED","REPORTED","CONFIRMED","CANCELLED"]}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var list = await milestones.ListAsync(AiToolInput.Long(input, "projectId"), AiToolInput.Str(input, "status", 20), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = list.Count,
            ["items"] = new JsonArray(list.Take(100).Select(m => (JsonNode)new JsonObject
            {
                ["milestoneId"] = m.Id, ["projectId"] = m.ProjectId, ["subdivisionId"] = m.SubdivisionId, ["code"] = m.MilestoneCode, ["name"] = m.MilestoneName,
                ["plannedDate"] = m.PlannedDate?.ToString("yyyy-MM-dd"), ["reachedDate"] = m.ReachedDate?.ToString("yyyy-MM-dd"), ["status"] = m.Status,
                ["installmentsDated"] = m.InstallmentsDated,
            }).ToArray()),
        }, DataClass.Internal);
    }
}
