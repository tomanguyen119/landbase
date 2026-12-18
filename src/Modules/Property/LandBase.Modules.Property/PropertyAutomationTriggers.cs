using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Property;

/// <summary>Property trigger for automation rules (ADR-081): one status dimension of a unit changed. Information only – an automation never changes a
/// status (the status service is not reachable from the automation catalogue).</summary>
internal sealed class PropertyAutomationTriggers(IDbSession db) : RepositoryBase(db), IAutomationTriggerSource
{
    private static readonly string[] AllCodes = PropertyStatusRules.Codes.SelectMany(d => d.Value).Distinct().Order().ToArray();

    public IReadOnlyList<AutomationTrigger> Triggers { get; } =
    [
        new("PROPERTY_STATUS_CHANGED", "Sản phẩm đổi trạng thái", "PROPERTY", AutomationTrigger.KindEvent, "Property.StatusChanged", "prop.Property",
        [
            new("property_code", "Mã sản phẩm", AutomationFieldTypes.String),
            new("dimension", "Chiều trạng thái", AutomationFieldTypes.Enum, PropertyStatusRules.Codes.Keys.ToArray()),
            new("from_status", "Trạng thái trước", AutomationFieldTypes.Enum, AllCodes),
            new("to_status", "Trạng thái mới", AutomationFieldTypes.Enum, AllCodes),
            new("change_kind", "Loại thay đổi", AutomationFieldTypes.String),
            new("project_id", "Dự án", AutomationFieldTypes.Id),
            new("subdivision_id", "Phân khu", AutomationFieldTypes.Id),
        ], HasCustomer: false, HasOwner: false, CanCreateTask: false),
    ];

    private async Task<AutomationFact?> FactAsync(string trigger, string key, long propertyId, DateTime at, IReadOnlyDictionary<string, object?> eventFields)
    {
        var p = await FirstAsync<(long Id, string PropertyCode, long LegalEntityId, long ProjectId, long SubdivisionId)>(
            "SELECT Id, PropertyCode, LegalEntityId, ProjectId, SubdivisionId FROM prop.Property WHERE Id = @propertyId AND IsDeleted = 0;", new { propertyId });
        if (p == default) return null;
        var fields = new Dictionary<string, object?>(eventFields)
        {
            ["property_code"] = p.PropertyCode, ["project_id"] = p.ProjectId, ["subdivision_id"] = p.SubdivisionId,
        };
        return new AutomationFact(trigger, key, "prop.Property", p.Id, p.LegalEntityId, p.ProjectId, null, null, null, fields, at);
    }

    public Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope e, CancellationToken ct = default)
    {
        var x = AutomationPayload.Root(e);
        if (x.Long("propertyId") is not { } id) return Task.FromResult<AutomationFact?>(null);
        return FactAsync(triggerCode, $"evt:{e.EventId:N}", id, e.OccurredAt, new Dictionary<string, object?>
        {
            ["dimension"] = x.Str("dimension"), ["from_status"] = x.Str("fromStatus"), ["to_status"] = x.Str("toStatus"), ["change_kind"] = x.Str("changeKind"),
        });
    }

    public Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AutomationFact>>([]);

    public Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default) =>
        FactAsync(original.TriggerCode, original.EventKey, original.EntityId, original.OccurredAt,
            original.Fields.Where(f => f.Key is "dimension" or "from_status" or "to_status" or "change_kind").ToDictionary(f => f.Key, f => f.Value));
}
