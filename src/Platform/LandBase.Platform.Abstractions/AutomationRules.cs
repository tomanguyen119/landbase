using System.Text.Json;

namespace LandBase.Platform.Abstractions;

/// <summary>Types of trigger fields (ADR-081). Each type has its own whitelist of condition operators.</summary>
public static class AutomationFieldTypes
{
    public const string String = "STRING";
    public const string Enum = "ENUM";
    public const string Number = "NUMBER";
    public const string Date = "DATE";
    public const string Bool = "BOOL";
    /// <summary>A record id (project, user…): equality and lists only.</summary>
    public const string Id = "ID";
}

/// <summary>
/// A field a trigger exposes to conditions and message / notification texts. Never personal data: names, phone numbers, e-mails and identity
/// numbers are not fields. The customer's own name is added only to a message sent to that same customer (<c>{customer_name}</c>).
/// </summary>
public sealed record AutomationField(string Key, string Label, string Type, IReadOnlyList<string>? Values = null);

/// <summary>
/// A whitelisted trigger (code-defined by the module that owns the data). EVENT triggers come from outbox events (<see cref="EventType"/>);
/// SCHEDULE triggers are found by a periodic scan with an offset (<see cref="OffsetUnit"/> DAYS / HOURS, between <see cref="OffsetMin"/> and
/// <see cref="OffsetMax"/>), e.g. "installment due in N days".
/// </summary>
/// <param name="HasCustomer">The record has a customer: the SEND_MESSAGE action is available (consent of that customer is checked).</param>
/// <param name="HasOwner">The record has a responsible user (sales / assignee): OWNER and OWNER_MANAGER recipients are available.</param>
/// <param name="CanCreateTask">A CRM follow-up activity can be attached (the record has a lead or a customer).</param>
public sealed record AutomationTrigger(string Code, string Label, string Module, string Kind, string? EventType, string EntityType,
    IReadOnlyList<AutomationField> Fields, bool HasCustomer, bool HasOwner, bool CanCreateTask, string? OffsetUnit = null, int OffsetMin = 0,
    int OffsetMax = 0)
{
    public const string KindEvent = "EVENT";
    public const string KindSchedule = "SCHEDULE";
}

/// <summary>
/// One occurrence of a trigger: the record, its scope and the trigger's field values (no personal data). <see cref="EventKey"/> identifies the
/// occurrence (outbox event id, or record + date for schedule triggers) and makes execution idempotent.
/// </summary>
public sealed record AutomationFact(string TriggerCode, string EventKey, string EntityType, long EntityId, long LegalEntityId, long? ProjectId,
    long? CustomerId, long? OwnerUserId, long? LeadId, IReadOnlyDictionary<string, object?> Fields, DateTime OccurredAt, int ChainDepth = 0,
    string? SourceCorrelation = null);

/// <summary>
/// Implemented by each module for its own triggers (it reads only its own schema). Never changes data: it only describes records.
/// </summary>
public interface IAutomationTriggerSource
{
    IReadOnlyList<AutomationTrigger> Triggers { get; }

    /// <summary>The occurrence for an outbox event, or null when the event does not fit the trigger (e.g. another status) or the record is gone.</summary>
    Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope envelope, CancellationToken ct = default);

    /// <summary>Schedule triggers: occurrences due at <paramref name="utcNow"/> for the offset (e.g. installments due in exactly N days).</summary>
    Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default);

    /// <summary>The same occurrence with the record's current state (delayed actions re-check their conditions); null when the record is gone or
    /// no longer qualifies (e.g. the installment was paid).</summary>
    Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default);
}

/// <summary>Whom an automated customer message reaches, or why not (consent missing, no phone).</summary>
public sealed record AutomationRecipient(string? Phone, string? CustomerName, string? SkipReason);

/// <summary>Customer side of the SEND_MESSAGE action (implemented by CRM: consent check, phone decrypted for sending only).</summary>
public interface IAutomationCustomerChannel
{
    /// <param name="marketing">Marketing message: refused unless the tenant declared a consent purpose required for AUTOMATION_MARKETING and the
    /// customer granted it (fail closed). Service messages need the purposes declared for AUTOMATION_SERVICE (none declared = allowed).</param>
    Task<AutomationRecipient> PrepareAsync(long customerId, long legalEntityId, bool marketing, DateOnly date, CancellationToken ct = default);
}

public sealed record AutomationTaskRequest(long LegalEntityId, long? LeadId, long? CustomerId, long OwnerUserId, string Subject, string? Content, DateTime DueAt);

/// <summary>
/// SET_FIELD of an automation rule (ADR-096, BQ-174): only a whitelist of low-risk lead fields can be set – the lead priority, a lead tag (catalogue
/// CRM_LEAD_TAG) or a system note (crm.Activity NOTE, source SYSTEM). Status, owner, price, money, contract and permission fields are never
/// settable by a rule.
/// </summary>
public static class AutomationSettableFields
{
    public const string LeadPriority = "LEAD_PRIORITY";
    public const string LeadTag = "LEAD_TAG";
    public const string SystemNote = "SYSTEM_NOTE";
    public static readonly IReadOnlyList<string> All = [LeadPriority, LeadTag, SystemNote];
    public static readonly IReadOnlyList<string> Priorities = ["LOW", "NORMAL", "HIGH", "URGENT"];
}

public sealed record AutomationFieldWrite(long LegalEntityId, long LeadId, long? OwnerUserId, string Field, string Value);

/// <summary>Writes a whitelisted field of a lead (implemented by CRM). Returns a reference of what was written, or null when the lead is gone.</summary>
public interface IAutomationFieldWriter
{
    Task<string?> SetAsync(AutomationFieldWrite write, CancellationToken ct = default);
}

/// <summary>
/// Sending limits of automated customer messages per tenant (ADR-096, tenant setting AUTOMATION_SENDING) – always inside the hard bounds:
/// quiet hours start between 18:00 and 22:00 and end between 06:00 and 09:00 (Vietnam time); at most 1–1000 messages per hour for the tenant.
/// MARKETING messages always respect quiet hours; SERVICE ones may be allowed during quiet hours only when the tenant says so.
/// </summary>
public sealed record AutomationSendingSettings(int QuietFromHour = 21, int QuietUntilHour = 7, int MaxMessagesPerHour = 60,
    bool AllowServiceInQuietHours = false)
{
    public static readonly AutomationSendingSettings Default = new();
    public const int QuietFromMin = 18, QuietFromMax = 22, QuietUntilMin = 6, QuietUntilMax = 9, MaxPerHourMin = 1, MaxPerHourMax = 1000;

    public IReadOnlyList<string> Problems()
    {
        var errors = new List<string>();
        if (QuietFromHour is < QuietFromMin or > QuietFromMax) errors.Add($"Giờ bắt đầu giờ yên lặng từ {QuietFromMin}h đến {QuietFromMax}h.");
        if (QuietUntilHour is < QuietUntilMin or > QuietUntilMax) errors.Add($"Giờ kết thúc giờ yên lặng từ {QuietUntilMin}h đến {QuietUntilMax}h.");
        if (MaxMessagesPerHour is < MaxPerHourMin or > MaxPerHourMax) errors.Add($"Số tin tối đa mỗi giờ từ {MaxPerHourMin} đến {MaxPerHourMax}.");
        return errors;
    }

    public static AutomationSendingSettings Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Default;
        try
        {
            var s = System.Text.Json.JsonSerializer.Deserialize<AutomationSendingSettings>(json,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            return s is null || s.Problems().Count > 0 ? Default : s;
        }
        catch (System.Text.Json.JsonException) { return Default; }
    }
}

/// <summary>Follow-up task of the CREATE_TASK action (implemented by CRM as an open crm.Activity of type TASK, source SYSTEM).</summary>
public interface IAutomationTaskWriter
{
    /// <summary>The new activity id, or null when the record has neither a visible lead nor a customer of the legal entity.</summary>
    Task<long?> CreateFollowUpAsync(AutomationTaskRequest request, CancellationToken ct = default);
}

/// <summary>Reading outbox payloads (camelCase JSON written by the outbox) in trigger sources.</summary>
public static class AutomationPayload
{
    public static JsonElement Root(OutboxEnvelope e)
    {
        using var doc = JsonDocument.Parse(e.PayloadJson);
        return doc.RootElement.Clone();
    }

    public static long? Long(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;

    public static string? Str(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static decimal? Dec(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
}
