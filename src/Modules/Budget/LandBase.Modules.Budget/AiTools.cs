using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Budget;

/// <summary>bud.budget_comparison – the LD-020 budget measures of a project (ADR-036). Read only.</summary>
public sealed class BudgetComparisonTool(BudgetService budgets) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("bud.budget_comparison",
        "Ngân sách / Cam kết / Thực tế / Đã chi / Còn lại của một dự án theo định nghĩa LD-020: ngân sách = phiên bản đã duyệt; cam kết = đơn mua " +
        "và hợp đồng nhà thầu còn hiệu lực (đơn đã đóng chỉ tính phần đã nhận); thực tế = đã nghiệm thu / hóa đơn hợp lệ; đã chi = tiền đã chi; " +
        "còn lại = ngân sách − max(cam kết, thực tế). Theo tổng dự án và từng mã chi phí. Chỉ để xem; trợ lý không lập hay sửa ngân sách.",
        BudgetModule.Code, "QUERY", ActionLevel.L1Read, Contracts.BudgetPermissions.BudgetView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"}},"required":["projectId"],"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var projectId = AiToolInput.Long(input, "projectId") ?? throw new ArgumentException("projectId is required.");
        var c = await budgets.CompareAsync(projectId, ct);
        return new AiToolResult(new JsonObject
        {
            ["projectId"] = c.ProjectId, ["approvedVersion"] = c.VersionNo, ["budgetAmount"] = c.BudgetAmount, ["committedAmount"] = c.CommittedAmount,
            ["actualAmount"] = c.ActualAmount, ["paidAmount"] = c.PaidAmount, ["receivedAmount"] = c.ReceivedAmount, ["remainingAmount"] = c.RemainingAmount, ["committedPercent"] = c.CommittedPercent,
            ["orderCount"] = c.OrderCount, ["overBudget"] = c.OverBudget,
            ["lines"] = new JsonArray(c.Lines.Select(l => (JsonNode)new JsonObject
            {
                ["costCode"] = l.CostCode ?? "(chưa gắn mã)", ["budgetAmount"] = l.BudgetAmount, ["committedAmount"] = l.CommittedAmount,
                ["actualAmount"] = l.ActualAmount, ["paidAmount"] = l.PaidAmount, ["remainingAmount"] = l.RemainingAmount, ["inBudget"] = l.InBudget, ["overBudget"] = l.OverBudget,
            }).ToArray()), ["basis"] = "LD-020: còn lại = ngân sách − max(cam kết, thực tế); trước thuế, riêng đã chi gồm thuế",
        }, DataClass.Confidential);
    }
}
