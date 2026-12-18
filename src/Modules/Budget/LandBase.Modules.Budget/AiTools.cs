using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Budget;

/// <summary>bud.budget_comparison – approved budget of a project versus issued purchase orders (ADR-036). Read only.</summary>
public sealed class BudgetComparisonTool(BudgetService budgets) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("bud.budget_comparison",
        "So sánh ngân sách đã duyệt của một dự án với giá trị đơn mua đã phát hành (trước thuế) và đã nhận hàng: còn lại, % đã cam kết, có vượt " +
        "ngân sách hay không. So sánh cả tổng dự án và theo từng mã chi phí. Chỉ để xem; trợ lý không lập hay sửa ngân sách.",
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
            ["receivedAmount"] = c.ReceivedAmount, ["remainingAmount"] = c.RemainingAmount, ["committedPercent"] = c.CommittedPercent,
            ["orderCount"] = c.OrderCount, ["overBudget"] = c.OverBudget,
            ["lines"] = new JsonArray(c.Lines.Select(l => (JsonNode)new JsonObject
            {
                ["costCode"] = l.CostCode ?? "(chưa gắn mã)", ["budgetAmount"] = l.BudgetAmount, ["committedAmount"] = l.CommittedAmount,
                ["receivedAmount"] = l.ReceivedAmount, ["inBudget"] = l.InBudget, ["overBudget"] = l.OverBudget,
            }).ToArray()), ["basis"] = "Đơn mua đã phát hành, tiền hàng trước thuế",
        }, DataClass.Confidential);
    }
}
