using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Collection;

/// <summary>
/// col.installment_aging – open installments in the requester's project scope, oldest due first (ADR-028). Read only: the assistant may point
/// out what is overdue; it never records a receipt, allocates money or charges late interest (BQ-18).
/// </summary>
public sealed class InstallmentAgingTool(InstallmentQueries queries) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("col.installment_aging",
        "Công nợ theo đợt thanh toán còn mở (chưa đến hạn, đến hạn, thu một phần, quá hạn) trong phạm vi dự án người dùng được xem: số tiền " +
        "phải thu, đã thu, còn lại, số ngày quá hạn và tổng. Chỉ để xem; trợ lý không ghi nhận thu tiền, không tính lãi phạt.",
        CollectionModule.Code, "QUERY", ActionLevel.L1Read, Contracts.CollectionPermissions.ScheduleView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"overdueOnly":{"type":"boolean"},"dueTo":{"type":"string","description":"yyyy-MM-dd"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var p = await queries.ListAsync(new InstallmentListQuery(AiToolInput.Long(input, "projectId"), null,
            AiToolInput.Bool(input, "overdueOnly") ?? false, AiToolInput.Date(input, "dueTo"), 1, 50), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total, ["outstanding"] = p.Totals.Outstanding, ["overdueOutstanding"] = p.Totals.OverdueOutstanding,
            ["items"] = new JsonArray(p.Items.Select(i => (JsonNode)new JsonObject
            {
                ["installmentId"] = i.Id, ["transactionId"] = i.TransactionId, ["transactionNo"] = i.TransactionNo, ["projectId"] = i.ProjectId,
                ["installment"] = i.InstallmentName, ["dueDate"] = i.DueDate?.ToString("yyyy-MM-dd"), ["amountDue"] = i.AmountDue,
                ["amountPaid"] = i.AmountPaid, ["outstanding"] = i.Outstanding, ["status"] = i.Status, ["daysPastDue"] = i.DaysPastDue,
            }).ToArray()),
        }, DataClass.Confidential);
    }
}
