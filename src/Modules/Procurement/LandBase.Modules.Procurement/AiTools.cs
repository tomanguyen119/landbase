using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Procurement;

/// <summary>pur.order_list – purchase orders of the projects in scope (ADR-036). Read only: the assistant never issues, receives or cancels an order.</summary>
public sealed class OrderListTool(PurchaseService purchases) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("pur.order_list",
        "Danh sách đơn mua hàng trong phạm vi dự án người dùng được xem: số đơn, nhà cung cấp, đề nghị, ngày, tổng tiền, trạng thái " +
        "(DRAFT, ISSUED, PARTIALLY_RECEIVED, RECEIVED, CLOSED, CANCELLED). Chỉ để xem; trợ lý không phát hành, nhận hàng hay hủy đơn.",
        ProcurementModule.Code, "QUERY", ActionLevel.L1Read, Contracts.ProcurementPermissions.RequestView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"status":{"type":"string","enum":["DRAFT","ISSUED","PARTIALLY_RECEIVED","RECEIVED","CLOSED","CANCELLED"]},"search":{"type":"string"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var p = await purchases.ListOrdersAsync(AiToolInput.Long(input, "projectId"), null, AiToolInput.Str(input, "status", 30), AiToolInput.Str(input, "search"), 1, 50, ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total,
            ["items"] = new JsonArray(p.Items.Select(o => (JsonNode)new JsonObject
            {
                ["orderId"] = o.Id, ["orderNo"] = o.OrderNo, ["supplier"] = o.SupplierName, ["projectId"] = o.ProjectId, ["requestNo"] = o.RequestNo,
                ["orderDate"] = o.OrderDate.ToString("yyyy-MM-dd"), ["totalAmount"] = o.TotalAmount, ["status"] = o.Status,
            }).ToArray()),
        }, DataClass.Confidential);
    }
}
