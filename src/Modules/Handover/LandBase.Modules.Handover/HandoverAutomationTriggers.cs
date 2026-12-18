using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Handover;

/// <summary>
/// Handover trigger for automation rules (ADR-081): a handover appointment (SCHEDULED / NOTIFIED) is N days away. A reminder is not the formal
/// handover notice and changes no status. Owner = salesperson of the deal, customer = the handover's customer.
/// </summary>
internal sealed class HandoverAutomationTriggers(IDbSession db, ISalesTransactionDirectory deals) : RepositoryBase(db), IAutomationTriggerSource
{
    public IReadOnlyList<AutomationTrigger> Triggers { get; } =
    [
        new("HANDOVER_APPOINTMENT_UPCOMING", "Lịch hẹn bàn giao sau N ngày", "HANDOVER", AutomationTrigger.KindSchedule, null, "hdo.HandoverItem",
        [
            new("appointment_date", "Ngày hẹn", AutomationFieldTypes.Date),
            new("appointment_time", "Giờ hẹn (giờ VN)", AutomationFieldTypes.String),
            new("location", "Địa điểm", AutomationFieldTypes.String),
            new("handover_status", "Trạng thái bàn giao", AutomationFieldTypes.Enum, ["SCHEDULED", "NOTIFIED"]),
            new("attempt_no", "Lần bàn giao", AutomationFieldTypes.Number),
            new("project_id", "Dự án", AutomationFieldTypes.Id),
            new("property_id", "Sản phẩm", AutomationFieldTypes.Id),
        ], HasCustomer: true, HasOwner: true, CanCreateTask: true, OffsetUnit: "DAYS", OffsetMin: 0, OffsetMax: 30),
    ];

    private sealed record Row(long Id, long LegalEntityId, long ProjectId, long PropertyId, long TransactionId, long CustomerId, string Status, short AttemptNo,
        DateTime? AppointmentAt, string? AppointmentLocation);

    private const string Select = """
        SELECT Id, LegalEntityId, ProjectId, PropertyId, TransactionId, CustomerId, Status, AttemptNo, AppointmentAt, AppointmentLocation FROM hdo.HandoverItem
        """;

    private async Task<AutomationFact> FactAsync(string trigger, string key, Row r, DateTime at, CancellationToken ct)
    {
        var deal = await deals.GetAsync(r.TransactionId, ct);
        var local = r.AppointmentAt?.AddHours(7);
        return new AutomationFact(trigger, key, "hdo.HandoverItem", r.Id, r.LegalEntityId, r.ProjectId, r.CustomerId, deal?.SalesUserId, null,
            new Dictionary<string, object?>
            {
                ["appointment_date"] = local is { } d ? DateOnly.FromDateTime(d) : null, ["appointment_time"] = local?.ToString("HH:mm"),
                ["location"] = r.AppointmentLocation, ["handover_status"] = r.Status, ["attempt_no"] = (decimal)r.AttemptNo, ["project_id"] = r.ProjectId,
                ["property_id"] = r.PropertyId,
            }, at);
    }

    public Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope e, CancellationToken ct = default) => Task.FromResult<AutomationFact?>(null);

    public async Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default)
    {
        if (triggerCode != "HANDOVER_APPOINTMENT_UPCOMING") return [];
        // AppointmentAt is UTC; the target is a Vietnam business date.
        var from = DateOnly.FromDateTime(utcNow.AddHours(7)).AddDays(offset).ToDateTime(TimeOnly.MinValue).AddHours(-7);
        var rows = await QueryAsync<Row>($"""
            {Select}
            WHERE IsDeleted = 0 AND IsActive = 1 AND Status IN ('SCHEDULED','NOTIFIED') AND AppointmentAt >= @from AND AppointmentAt < DATEADD(DAY, 1, @from)
            ORDER BY Id OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY;
            """, new { from });
        var list = new List<AutomationFact>();
        foreach (var r in rows)
            list.Add(await FactAsync(triggerCode, $"hdo:{r.Id}:{r.AppointmentAt!.Value.AddHours(7):yyyyMMddHHmm}:{offset}", r, utcNow, ct));
        return list;
    }

    public async Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default)
    {
        var r = await FirstAsync<Row>($"{Select} WHERE Id = @Id AND IsDeleted = 0;", new { Id = original.EntityId });
        // Rescheduled, cancelled or already handed over: the reminder for that appointment no longer applies.
        if (r is null || r.Status is not ("SCHEDULED" or "NOTIFIED") || r.AppointmentAt is null
            || !original.EventKey.Contains($":{r.AppointmentAt.Value.AddHours(7):yyyyMMddHHmm}:", StringComparison.Ordinal)) return null;
        return await FactAsync(original.TriggerCode, original.EventKey, r, original.OccurredAt, ct);
    }
}
