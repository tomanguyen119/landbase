using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Handover.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Handover;

/// <summary>
/// hdo.item_list – handover items (units) and their status (ADR-038). Read only: the assistant never schedules, signs minutes, marks a unit as
/// handed over or decides whether conditions are met; the status shown is what people recorded.
/// </summary>
public sealed class HandoverItemListTool(HandoverService items) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("hdo.item_list",
        "Danh sách căn trong kế hoạch bàn giao: mã căn, số HĐ, ngày dự kiến, lịch hẹn, trạng thái do người ghi nhận, ngày bàn giao thực tế. " +
        "Chỉ để xem; trợ lý không đặt lịch, không ký biên bản, không đánh dấu đã bàn giao và không kết luận căn đủ điều kiện bàn giao.",
        HandoverModule.Code, "QUERY", ActionLevel.L1Read, HandoverPermissions.PlanView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"planId":{"type":"integer"},"status":{"type":"string"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var p = await items.ListAsync(new ItemListQuery(AiToolInput.Long(input, "planId"), AiToolInput.Long(input, "projectId"),
            AiToolInput.Str(input, "status", 30), null, 1, 50), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total,
            ["note"] = "Trạng thái là dữ liệu do người ghi nhận; trợ lý không kết luận điều kiện bàn giao.",
            ["items"] = new JsonArray(p.Items.Select(i => (JsonNode)new JsonObject
            {
                ["itemId"] = i.Id, ["planNo"] = i.PlanNo, ["projectId"] = i.ProjectId, ["propertyCode"] = i.PropertyCode, ["contractNo"] = i.ContractNo,
                ["plannedDate"] = i.PlannedDate?.ToString("yyyy-MM-dd"), ["appointmentAt"] = i.AppointmentAt?.ToString("yyyy-MM-dd HH:mm"),
                ["status"] = i.Status, ["actualHandoverAt"] = i.ActualHandoverAt?.ToString("yyyy-MM-dd"), ["attemptNo"] = i.AttemptNo,
            }).ToArray()),
        }, DataClass.Confidential);
    }
}

/// <summary>hdo.defect_list – open / overdue defects (ADR-038). Defect descriptions are written by people (possibly customers): untrusted.</summary>
public sealed class DefectListTool(DefectService defects) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("hdo.defect_list",
        "Danh sách lỗi tồn tại của căn: số lỗi, mã căn, hạng mục, mức độ, có chặn bàn giao không, hạn xử lý, quá hạn, trạng thái. " +
        "Chỉ để xem; trợ lý không đóng hay xác nhận lỗi.",
        HandoverModule.Code, "QUERY", ActionLevel.L1Read, HandoverPermissions.DefectView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"openOnly":{"type":"boolean"},"overdueOnly":{"type":"boolean"},"blocksHandover":{"type":"boolean"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        static bool? B(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
        var p = await defects.ListAsync(new DefectListQuery(null, null, AiToolInput.Long(input, "projectId"), null, B(input, "openOnly") ?? true,
            B(input, "blocksHandover"), null, B(input, "overdueOnly"), 1, 50), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total,
            ["items"] = new JsonArray(p.Items.Select(d => (JsonNode)new JsonObject
            {
                ["defectNo"] = d.DefectNo, ["propertyCode"] = d.PropertyCode, ["category"] = d.CategoryCode, ["severity"] = d.Severity,
                ["description"] = d.Description.Length > 200 ? d.Description[..200] : d.Description, ["blocksHandover"] = d.BlocksHandover,
                ["dueDate"] = d.DueDate?.ToString("yyyy-MM-dd"), ["overdue"] = d.IsOverdue, ["status"] = d.Status,
            }).ToArray()),
        }, DataClass.Internal);
    }
}
