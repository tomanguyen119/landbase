using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.CustomerService.Contracts;
using LandBase.Platform.AI.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.CustomerService;

/// <summary>
/// cs.ticket_list – customer tickets the requester may see, with SLA state (ADR-028). Ticket text is written by customers and staff, so the
/// result is UNTRUSTED data for the model. The assistant never closes, resolves or reassigns a ticket.
/// </summary>
public sealed class TicketListTool(TicketService tickets) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("cs.ticket_list",
        "Danh sách ticket chăm sóc khách hàng người dùng được xem (trạng thái, loại, mức ưu tiên, hạn phản hồi / xử lý, quá hạn). " +
        "Chỉ để xem; trợ lý không phân công, không giải quyết, không đóng ticket.",
        CustomerServiceModule.Code, "QUERY", ActionLevel.L1Read, CustomerServicePermissions.TicketView,
        AiToolInput.Schema("""{"type":"object","properties":{"status":{"type":"string","enum":["NEW","ASSIGNED","IN_PROGRESS","WAITING_CUSTOMER","RESOLVED","CLOSED","CANCELLED"]},"category":{"type":"string"},"projectId":{"type":"integer"},"overdue":{"type":"boolean"},"search":{"type":"string"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var p = await tickets.ListAsync(new TicketListQuery(AiToolInput.Str(input, "status", 20), AiToolInput.Str(input, "category", 20), null, null,
            AiToolInput.Long(input, "projectId"), null, AiToolInput.Bool(input, "overdue"), AiToolInput.Str(input, "search", 100), 1, 30), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total,
            ["items"] = new JsonArray(p.Items.Select(t => (JsonNode)Summary(t, false)).ToArray()),
        }, DataClass.Confidential);
    }

    internal static JsonObject Summary(TicketDto t, bool detail)
    {
        var o = new JsonObject
        {
            ["ticketId"] = t.Id, ["ticketNo"] = t.TicketNo, ["customer"] = t.CustomerName, ["propertyCode"] = t.PropertyCode,
            ["category"] = t.Category, ["priority"] = t.Priority, ["status"] = t.Status, ["subject"] = t.Subject,
            ["firstResponseDueAt"] = t.FirstResponseDueAt, ["resolutionDueAt"] = t.ResolutionDueAt, ["responseOverdue"] = t.ResponseOverdue,
            ["resolutionOverdue"] = t.ResolutionOverdue, ["reopenCount"] = t.ReopenCount, ["createdAt"] = t.CreatedAt,
        };
        if (detail)
        {
            o["description"] = t.Description;
            o["resolution"] = t.Resolution;
            o["activities"] = new JsonArray(t.Activities.Where(a => !a.IsInternal).TakeLast(10).Select(a => (JsonNode)new JsonObject
            {
                ["action"] = a.ActionType, ["toStatus"] = a.ToStatus, ["content"] = a.Content, ["at"] = a.CreatedAt,
            }).ToArray());
        }
        return o;
    }
}

/// <summary>AI context protocol: the ticket on screen, under the requester's permissions (null when not visible).</summary>
public sealed class TicketContextResolver(TicketService tickets) : IAiContextEntityResolver
{
    public string EntityType => "cs.Ticket";

    public async Task<AiToolResult?> SummaryAsync(long id, CancellationToken ct)
    {
        try { return new AiToolResult(TicketListTool.Summary(await tickets.GetAsync(id, ct), true), DataClass.Confidential); }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException or AccessDeniedException) { return null; }
    }
}
