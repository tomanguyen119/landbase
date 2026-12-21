using Microsoft.Data.SqlClient;
using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary>
/// CRM triggers (ADR-081): lead created / assigned / status changed / converted (outbox events) and "new lead not contacted N hours after its
/// first-contact deadline" (schedule); opportunity closed won / lost or reopened (Opportunity.StageChanged, ADR-088). Fields are codes and ids
/// only – never the lead's or customer's name, phone or e-mail, nor the free-text close note.
/// </summary>
internal sealed class CrmAutomationTriggers(IDbSession db) : RepositoryBase(db), IAutomationTriggerSource
{
    private static readonly string[] Statuses = ["NEW", "CONTACTING", "QUALIFIED", "UNQUALIFIED", "CONVERTED", "DUPLICATE", "LOST"];

    private static List<AutomationField> LeadFields() =>
    [
        new("lead_code", "Mã lead", AutomationFieldTypes.String),
        new("source_channel", "Nguồn", AutomationFieldTypes.Enum, LeadService.SourceChannels),
        new("status", "Trạng thái hiện tại", AutomationFieldTypes.Enum, Statuses),
        new("project_id", "Dự án", AutomationFieldTypes.Id),
        new("campaign_id", "Chiến dịch", AutomationFieldTypes.Id),
        new("assigned_user_id", "Nhân viên phụ trách", AutomationFieldTypes.Id),
        new("has_phone", "Có số điện thoại", AutomationFieldTypes.Bool),
        new("is_assigned", "Đã giao người phụ trách", AutomationFieldTypes.Bool),
        new("lost_reason_code", "Lý do mất (mã danh mục)", AutomationFieldTypes.String),   // ADR-088
    ];

    private static readonly string[] Stages = [.. LeadService.OpenStages, "WON", "LOST"];

    private static List<AutomationField> OpportunityFields() =>
    [
        new("opportunity_code", "Mã cơ hội", AutomationFieldTypes.String),
        new("stage", "Giai đoạn mới", AutomationFieldTypes.Enum, Stages),
        new("previous_stage", "Giai đoạn trước", AutomationFieldTypes.Enum, Stages),
        new("lost_reason_code", "Lý do mất (mã danh mục)", AutomationFieldTypes.String),
        new("project_id", "Dự án", AutomationFieldTypes.Id),
        new("owner_user_id", "Nhân viên phụ trách", AutomationFieldTypes.Id),
    ];

    public IReadOnlyList<AutomationTrigger> Triggers { get; } =
    [
        new("LEAD_CREATED", "Có lead mới", "CRM", AutomationTrigger.KindEvent, "Lead.Created", LeadService.Entity, LeadFields(),
            HasCustomer: false, HasOwner: true, CanCreateTask: true),
        new("LEAD_ASSIGNED", "Lead được giao cho nhân viên", "CRM", AutomationTrigger.KindEvent, "Lead.Assigned", LeadService.Entity,
            [.. LeadFields(), new("previous_assigned_user_id", "Người phụ trách trước", AutomationFieldTypes.Id)],
            HasCustomer: false, HasOwner: true, CanCreateTask: true),
        new("LEAD_STATUS_CHANGED", "Lead đổi trạng thái", "CRM", AutomationTrigger.KindEvent, "Lead.StatusChanged", LeadService.Entity,
            [.. LeadFields(), new("from_status", "Trạng thái trước", AutomationFieldTypes.Enum, Statuses), new("to_status", "Trạng thái mới", AutomationFieldTypes.Enum, Statuses)],
            HasCustomer: false, HasOwner: true, CanCreateTask: true),
        new("LEAD_CONVERTED", "Lead chuyển thành khách hàng", "CRM", AutomationTrigger.KindEvent, "Lead.Converted", LeadService.Entity,
            [.. LeadFields(), new("has_opportunity", "Có cơ hội bán hàng", AutomationFieldTypes.Bool)],
            HasCustomer: true, HasOwner: true, CanCreateTask: true),
        new("LEAD_FIRST_CONTACT_OVERDUE", "Lead mới quá hạn liên hệ lần đầu (sau N giờ)", "CRM", AutomationTrigger.KindSchedule, null, LeadService.Entity,
            [.. LeadFields(), new("first_contact_due_date", "Hạn liên hệ lần đầu", AutomationFieldTypes.Date)],
            HasCustomer: false, HasOwner: true, CanCreateTask: true, OffsetUnit: "HOURS", OffsetMin: 0, OffsetMax: 72),
        new("OPPORTUNITY_STAGE_CHANGED", "Cơ hội chuyển giai đoạn, đóng thắng / thua hoặc mở lại", "CRM", AutomationTrigger.KindEvent, "Opportunity.StageChanged",
            OpportunityEntity, OpportunityFields(), HasCustomer: true, HasOwner: true, CanCreateTask: true),
    ];

    private const string OpportunityEntity = "crm.Opportunity";
    private const string OpportunityTrigger = "OPPORTUNITY_STAGE_CHANGED";

    private sealed record OpportunityRow(long Id, string OpportunityCode, long LegalEntityId, long ProjectId, long CustomerId, long? LeadId, long OwnerUserId);

    private Task<OpportunityRow?> LoadOpportunityAsync(long id) => FirstAsync<OpportunityRow>("""
        SELECT Id, OpportunityCode, LegalEntityId, ProjectId, CustomerId, LeadId, OwnerUserId FROM crm.Opportunity WHERE Id = @id AND IsDeleted = 0;
        """, new { id });

    /// <summary>The stage fields come from the event (what happened), not from the current row: a delayed action re-checks the condition
    /// against the change it was started for.</summary>
    private static AutomationFact OpportunityFact(string key, OpportunityRow o, object? stage, object? previousStage, object? lostReasonCode, DateTime at) =>
        new(OpportunityTrigger, key, OpportunityEntity, o.Id, o.LegalEntityId, o.ProjectId, o.CustomerId, o.OwnerUserId, o.LeadId,
            new Dictionary<string, object?>
            {
                ["opportunity_code"] = o.OpportunityCode, ["stage"] = stage, ["previous_stage"] = previousStage, ["lost_reason_code"] = lostReasonCode,
                ["project_id"] = o.ProjectId, ["owner_user_id"] = o.OwnerUserId,
            }, at);

    private sealed record LeadRow(long Id, string LeadCode, long LegalEntityId, long? ProjectId, long? CustomerId, string SourceChannel, string Status,
        long? AssignedUserId, long? CampaignId, bool HasPhone, DateTime? FirstContactDueAt, string? LostReasonCode);

    private Task<LeadRow?> LoadAsync(long id) => FirstAsync<LeadRow>("""
        SELECT Id, LeadCode, LegalEntityId, ProjectId, CustomerId, SourceChannel, Status, AssignedUserId, CampaignId,
               CAST(CASE WHEN PhoneHash IS NULL THEN 0 ELSE 1 END AS bit) AS HasPhone, FirstContactDueAt, LostReasonCode
        FROM crm.Lead WHERE Id = @id AND IsDeleted = 0;
        """, new { id });

    private static AutomationFact Fact(string trigger, string key, LeadRow l, DateTime at, IDictionary<string, object?>? extra = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["lead_code"] = l.LeadCode, ["source_channel"] = l.SourceChannel, ["status"] = l.Status, ["project_id"] = l.ProjectId,
            ["campaign_id"] = l.CampaignId, ["assigned_user_id"] = l.AssignedUserId, ["has_phone"] = l.HasPhone, ["is_assigned"] = l.AssignedUserId is not null,
            ["first_contact_due_date"] = l.FirstContactDueAt is { } d ? DateOnly.FromDateTime(d.AddHours(7)) : null,
            ["lost_reason_code"] = l.LostReasonCode,
        };
        foreach (var (k, v) in extra ?? new Dictionary<string, object?>()) fields[k] = v;
        return new AutomationFact(trigger, key, LeadService.Entity, l.Id, l.LegalEntityId, l.ProjectId, l.CustomerId, l.AssignedUserId, l.Id, fields, at);
    }

    private static readonly string[] EventOnly = ["previous_assigned_user_id", "from_status", "to_status", "has_opportunity"];

    public async Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope e, CancellationToken ct = default)
    {
        var p = AutomationPayload.Root(e);
        if (triggerCode == OpportunityTrigger)
            return p.Long("opportunityId") is { } oppId && await LoadOpportunityAsync(oppId) is { } o
                ? OpportunityFact($"evt:{e.EventId:N}", o, p.Str("toStage"), p.Str("fromStage"), p.Str("lostReasonCode"), e.OccurredAt)
                : null;
        if (p.Long("leadId") is not { } leadId || await LoadAsync(leadId) is not { } lead) return null;
        var extra = triggerCode switch
        {
            "LEAD_ASSIGNED" => new Dictionary<string, object?> { ["previous_assigned_user_id"] = p.Long("previousAssignedUserId") },
            "LEAD_STATUS_CHANGED" => new Dictionary<string, object?> { ["from_status"] = p.Str("fromStatus"), ["to_status"] = p.Str("toStatus") },
            "LEAD_CONVERTED" => new Dictionary<string, object?> { ["has_opportunity"] = p.Long("opportunityId") is not null },
            _ => null,
        };
        return Fact(triggerCode, $"evt:{e.EventId:N}", lead, e.OccurredAt, extra);
    }

    public async Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default)
    {
        if (triggerCode != "LEAD_FIRST_CONTACT_OVERDUE") return [];
        var rows = await QueryAsync<LeadRow>("""
            SELECT TOP (500) Id, LeadCode, LegalEntityId, ProjectId, CustomerId, SourceChannel, Status, AssignedUserId, CampaignId,
                   CAST(CASE WHEN PhoneHash IS NULL THEN 0 ELSE 1 END AS bit) AS HasPhone, FirstContactDueAt, LostReasonCode
            FROM crm.Lead
            WHERE IsDeleted = 0 AND Status = 'NEW' AND FirstContactedAt IS NULL AND FirstContactDueAt IS NOT NULL
              AND FirstContactDueAt <= DATEADD(HOUR, -@offset, @utcNow) AND FirstContactDueAt > DATEADD(DAY, -7, @utcNow)
            ORDER BY FirstContactDueAt;
            """, new { offset, utcNow });
        return rows.Select(l => Fact(triggerCode, $"lead:{l.Id}:sla:{offset}", l, utcNow)).ToList();
    }

    public async Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default)
    {
        if (original.TriggerCode == OpportunityTrigger)
            return await LoadOpportunityAsync(original.EntityId) is { } o
                ? OpportunityFact(original.EventKey, o, original.Fields.GetValueOrDefault("stage"),
                    original.Fields.GetValueOrDefault("previous_stage"), original.Fields.GetValueOrDefault("lost_reason_code"), original.OccurredAt)
                : null;
        if (await LoadAsync(original.EntityId) is not { } lead) return null;
        if (original.TriggerCode == "LEAD_FIRST_CONTACT_OVERDUE" && lead.Status != "NEW") return null;
        var extra = original.Fields.Where(f => EventOnly.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value);
        return Fact(original.TriggerCode, original.EventKey, lead, original.OccurredAt, extra);
    }
}

/// <summary>
/// SEND_MESSAGE of an automation rule: the customer must be linked to the rule's legal entity; the consent purposes declared for
/// AUTOMATION_SERVICE (or AUTOMATION_MARKETING) must be granted. Marketing fails closed: without a purpose declared for it nobody receives it.
/// The phone is decrypted for sending only.
/// </summary>
internal sealed class AutomationCustomerChannel(ICustomerDirectory customers, IBusinessRules rules, CustomerService customerService)
    : IAutomationCustomerChannel
{
    public async Task<AutomationRecipient> PrepareAsync(long customerId, long legalEntityId, bool marketing, DateOnly date, CancellationToken ct = default)
    {
        var info = await customers.GetAsync(customerId, legalEntityId, ct);
        if (info is null || info.Status != "ACTIVE") return new(null, null, "CUSTOMER_NOT_AVAILABLE");
        ConsentPolicy policy;
        try { policy = await ConsentPolicy.RequireAsync(rules, legalEntityId, date, ct); }
        catch (AppException e) { return new(null, null, e.Code); }
        var action = marketing ? ConsentActions.AutomationMarketing : ConsentActions.AutomationService;
        if (marketing && !policy.Purposes.Any(p => p.RequiredFor.Contains(action))) return new(null, null, "MARKETING_CONSENT_NOT_CONFIGURED");
        try { policy.RequireGranted(action, await customerService.ActivePurposesAsync(customerId)); }
        catch (AppException e) { return new(null, null, e.Code); }
        var phone = await customers.ContactPhoneAsync(customerId, legalEntityId, ct);
        return phone is null ? new(null, null, "NO_PHONE") : new(phone, info.FullName, null);
    }
}

/// <summary>CREATE_TASK of an automation rule: an open crm.Activity (TASK, source SYSTEM) on the lead or the customer of the legal entity.</summary>
internal sealed class AutomationTaskWriter(IDbSession db, IAuditLog audit) : RepositoryBase(db), IAutomationTaskWriter
{
    public async Task<long?> CreateFollowUpAsync(AutomationTaskRequest r, CancellationToken ct = default)
    {
        var id = await FirstAsync<long?>($"""
            DECLARE @lead bigint = (SELECT Id FROM crm.Lead WHERE Id = @LeadId AND LegalEntityId = @LegalEntityId AND IsDeleted = 0);
            DECLARE @customer bigint = (SELECT c.Id FROM crm.Customer c WHERE c.Id = @CustomerId AND c.IsDeleted = 0
                AND EXISTS (SELECT 1 FROM crm.CustomerEntityLink l WHERE l.CustomerId = c.Id AND l.LegalEntityId = @LegalEntityId));
            IF @lead IS NULL AND @customer IS NULL SELECT CAST(NULL AS bigint);
            ELSE
                INSERT crm.Activity (TenantId, LegalEntityId, CustomerId, LeadId, ActivityType, Subject, Content, DueAt, OwnerUserId, Source)
                OUTPUT inserted.Id
                VALUES (CAST({SqlCompat.SessionContext("TenantId")} AS bigint), @LegalEntityId, @customer, @lead, 'TASK', @Subject, @Content, @DueAt, @OwnerUserId, 'SYSTEM');
            """, new { r.LeadId, r.CustomerId, r.LegalEntityId, Subject = r.Subject.Length > 255 ? r.Subject[..255] : r.Subject, r.Content, r.DueAt, r.OwnerUserId });
        if (id is { } activityId)
            await audit.WriteAsync("CREATE", "crm.Activity", activityId, after: new { type = "TASK", source = "AUTOMATION", r.LeadId, r.CustomerId, r.OwnerUserId },
                legalEntityId: r.LegalEntityId, ct: ct);
        return id;
    }
}

/// <summary>
/// SET_FIELD of an automation rule (ADR-096): only the whitelist – lead priority, a lead tag (active item of CRM_LEAD_TAG) or a system note
/// (crm.Activity NOTE, source SYSTEM, done at once). Nothing else of the lead (status, owner, customer, money) is ever written.
/// </summary>
internal sealed class AutomationFieldWriter(IDbSession db, IAuditLog audit, ICatalogue catalogue) : RepositoryBase(db), IAutomationFieldWriter
{
    public async Task<string?> SetAsync(AutomationFieldWrite w, CancellationToken ct = default)
    {
        var lead = await FirstAsync<(long Id, long? AssignedUserId, long CreatedBy, string? Priority)?>("""
            SELECT Id, AssignedUserId, CreatedBy, Priority FROM crm.Lead WHERE Id = @LeadId AND LegalEntityId = @LegalEntityId AND IsDeleted = 0;
            """, new { w.LeadId, w.LegalEntityId });
        if (lead is not { } l) return null;
        switch (w.Field)
        {
            case AutomationSettableFields.LeadPriority:
                if (!AutomationSettableFields.Priorities.Contains(w.Value)) throw ValidationException.For("value", "Mức ưu tiên không hợp lệ.");
                if (l.Priority == w.Value) return $"crm.Lead:{l.Id}";
                await ExecAsync("UPDATE crm.Lead SET Priority = @Value, UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id;", new { w.Value, l.Id });
                await audit.WriteAsync("SET_PRIORITY", LeadService.Entity, l.Id, before: new { l.Priority }, after: new { Priority = w.Value, source = "AUTOMATION" },
                    legalEntityId: w.LegalEntityId, ct: ct);
                return $"crm.Lead:{l.Id}";
            case AutomationSettableFields.LeadTag:
            {
                var code = await catalogue.RequireAsync(CrmCatalogues.LeadTag, w.Value, "value", ct: ct);
                int n;
                try
                {
                    n = await ExecAsync($"""
                        INSERT INTO crm.LeadTag (TenantId, LeadId, TagCode, CreatedBy)
                        SELECT CAST({SqlCompat.SessionContext("TenantId")} AS bigint), @Id, @code, @CreatedBy
                        WHERE NOT EXISTS (SELECT 1 FROM crm.LeadTag WITH (UPDLOCK, HOLDLOCK) WHERE LeadId = @Id AND TagCode = @code AND IsDeleted = 0);
                        """, new { l.Id, code, CreatedBy = w.OwnerUserId ?? l.AssignedUserId ?? l.CreatedBy });
                }
                catch (SqlException e) when (e.Number is 2601 or 2627) { n = 0; }
                if (n > 0) await audit.WriteAsync("TAG_ADD", LeadService.Entity, l.Id, after: new { tagCode = code, source = "AUTOMATION" },
                    legalEntityId: w.LegalEntityId, ct: ct);
                return $"crm.Lead:{l.Id}";
            }
            case AutomationSettableFields.SystemNote:
            {
                var owner = l.AssignedUserId ?? w.OwnerUserId ?? l.CreatedBy;
                var text = w.Value.Length > 1000 ? w.Value[..1000] : w.Value;
                var id = await ScalarAsync<long>($"""
                    INSERT crm.Activity (TenantId, LegalEntityId, LeadId, ActivityType, Subject, Content, DoneAt, OwnerUserId, Source)
                    OUTPUT inserted.Id
                    VALUES (CAST({SqlCompat.SessionContext("TenantId")} AS bigint), @LegalEntityId, @Id, 'NOTE', @subject, @text, SYSUTCDATETIME(), @owner, 'SYSTEM');
                    """, new { w.LegalEntityId, l.Id, subject = text.Length > 255 ? text[..255] : text, text, owner });
                await audit.WriteAsync("CREATE", "crm.Activity", id, after: new { type = "NOTE", source = "AUTOMATION", LeadId = l.Id },
                    legalEntityId: w.LegalEntityId, ct: ct);
                return $"crm.Activity:{id}";
            }
            default:
                throw new BusinessRuleException("AUTOMATION_FIELD_NOT_ALLOWED", "Trường không được phép đặt tự động.");
        }
    }
}
