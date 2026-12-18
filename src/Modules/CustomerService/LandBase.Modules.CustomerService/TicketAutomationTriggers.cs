using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.CustomerService;

/// <summary>
/// Customer-service triggers for automation rules (ADR-081): a ticket was recorded, and an open ticket's resolution deadline (CS_TICKET_SLA) is less
/// than N hours away (schedule). Owner = assignee, customer = the ticket's customer. Subject / description are never fields (free text may hold
/// personal data).
/// </summary>
internal sealed class TicketAutomationTriggers(IDbSession db) : RepositoryBase(db), IAutomationTriggerSource
{
    private static List<AutomationField> Fields() =>
    [
        new("ticket_no", "Số yêu cầu", AutomationFieldTypes.String),
        new("category", "Loại yêu cầu", AutomationFieldTypes.Enum, TicketService.Categories),
        new("priority", "Mức ưu tiên", AutomationFieldTypes.Enum, TicketService.Priorities),
        new("channel", "Kênh tiếp nhận", AutomationFieldTypes.Enum, TicketService.Channels),
        new("status", "Trạng thái", AutomationFieldTypes.Enum, TicketService.Statuses),
        new("is_assigned", "Đã giao người xử lý", AutomationFieldTypes.Bool),
        new("assigned_user_id", "Người xử lý", AutomationFieldTypes.Id),
        new("project_id", "Dự án", AutomationFieldTypes.Id),
        new("resolution_due_date", "Hạn giải quyết", AutomationFieldTypes.Date),
        new("resolution_due_time", "Giờ hạn giải quyết (giờ VN)", AutomationFieldTypes.String),
    ];

    public IReadOnlyList<AutomationTrigger> Triggers { get; } =
    [
        new("TICKET_CREATED", "Có yêu cầu / khiếu nại mới", "CUSTOMER_SERVICE", AutomationTrigger.KindEvent, "Ticket.Created", TicketService.Entity, Fields(),
            HasCustomer: true, HasOwner: true, CanCreateTask: true),
        new("TICKET_SLA_NEAR_BREACH", "Yêu cầu sắp quá hạn giải quyết (trong N giờ)", "CUSTOMER_SERVICE", AutomationTrigger.KindSchedule, null, TicketService.Entity,
            Fields(), HasCustomer: true, HasOwner: true, CanCreateTask: true, OffsetUnit: "HOURS", OffsetMin: 1, OffsetMax: 72),
    ];

    private sealed record Row(long Id, string TicketNo, long LegalEntityId, long CustomerId, long? ProjectId, string Category, string Priority, string Channel,
        string Status, long? AssignedUserId, DateTime? ResolutionDueAt);

    private const string Select = """
        SELECT Id, TicketNo, LegalEntityId, CustomerId, ProjectId, Category, Priority, Channel, Status, AssignedUserId, ResolutionDueAt FROM cs.Ticket
        """;

    private static readonly string[] Closed = ["RESOLVED", "CLOSED", "CANCELLED"];

    private static AutomationFact Fact(string trigger, string key, Row t, DateTime at) => new(trigger, key, TicketService.Entity, t.Id, t.LegalEntityId,
        t.ProjectId, t.CustomerId, t.AssignedUserId, null, new Dictionary<string, object?>
        {
            ["ticket_no"] = t.TicketNo, ["category"] = t.Category, ["priority"] = t.Priority, ["channel"] = t.Channel, ["status"] = t.Status,
            ["is_assigned"] = t.AssignedUserId is not null, ["assigned_user_id"] = t.AssignedUserId, ["project_id"] = t.ProjectId,
            ["resolution_due_date"] = t.ResolutionDueAt is { } d ? DateOnly.FromDateTime(d.AddHours(7)) : null,
            ["resolution_due_time"] = t.ResolutionDueAt is { } x ? x.AddHours(7).ToString("HH:mm dd/MM/yyyy") : null,
        }, at);

    public async Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope e, CancellationToken ct = default) =>
        AutomationPayload.Root(e).Long("ticketId") is { } id && await FirstAsync<Row>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id }) is { } t
            ? Fact(triggerCode, $"evt:{e.EventId:N}", t, e.OccurredAt) : null;

    public async Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default)
    {
        if (triggerCode != "TICKET_SLA_NEAR_BREACH") return [];
        var rows = await QueryAsync<Row>($"""
            {Select}
            WHERE IsDeleted = 0 AND Status NOT IN @Closed AND ResolutionDueAt > @utcNow AND ResolutionDueAt <= DATEADD(HOUR, @offset, @utcNow)
            ORDER BY ResolutionDueAt OFFSET 0 ROWS FETCH NEXT 500 ROWS ONLY;
            """, new { Closed, utcNow, offset });
        return rows.Select(t => Fact(triggerCode, $"ticket:{t.Id}:sla:{t.ResolutionDueAt:yyyyMMddHHmm}", t, utcNow)).ToList();
    }

    public async Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default)
    {
        var t = await FirstAsync<Row>($"{Select} WHERE Id = @Id AND IsDeleted = 0;", new { Id = original.EntityId });
        if (t is null || original.TriggerCode == "TICKET_SLA_NEAR_BREACH" && Closed.Contains(t.Status)) return null;
        return Fact(original.TriggerCode, original.EventKey, t, original.OccurredAt);
    }
}
