using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Sales;

/// <summary>sal.transaction_list – sales transactions in the requester's scope (ADR-039). Read only: no hold, quotation, deposit or cancellation.</summary>
public sealed class TransactionListTool(TransactionService transactions) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("sal.transaction_list",
        "Danh sách giao dịch bán hàng trong phạm vi người hỏi: số giao dịch, mã căn, khách (tên), kênh, trạng thái, ngày đổi trạng thái. " +
        "Chỉ để xem; trợ lý không giữ chỗ, không lập báo giá, không nhận cọc hay hủy giao dịch.",
        SalesModule.Code, "QUERY", ActionLevel.L1Read, SalesPermissions.TransactionView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"status":{"type":"string"},"mine":{"type":"boolean"},"search":{"type":"string"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var mine = input.ValueKind == JsonValueKind.Object && input.TryGetProperty("mine", out var m) && m.ValueKind == JsonValueKind.True;
        var p = await transactions.ListAsync(new TransactionListQuery(AiToolInput.Long(input, "projectId"), null, null, AiToolInput.Str(input, "status", 30),
            null, null, mine, AiToolInput.Str(input, "search"), 1, 50), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total,
            ["items"] = new JsonArray(p.Items.Select(t => (JsonNode)new JsonObject
            {
                ["transactionId"] = t.Id, ["transactionNo"] = t.TransactionNo, ["projectId"] = t.ProjectId, ["propertyCode"] = t.PropertyCode,
                ["customer"] = t.CustomerName, ["channel"] = t.SalesChannel, ["status"] = t.Status, ["active"] = t.IsActive,
                ["statusChangedAt"] = t.StatusChangedAt.ToString("yyyy-MM-dd"),
            }).ToArray()),
        }, DataClass.Confidential);
    }
}
