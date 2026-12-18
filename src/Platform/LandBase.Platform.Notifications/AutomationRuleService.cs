using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Notifications;

/// <summary>The whitelisted triggers of every module loaded in this host (ADR-081).</summary>
public sealed class AutomationCatalog(IEnumerable<IAutomationTriggerSource> sources)
{
    private readonly List<(AutomationTrigger Trigger, IAutomationTriggerSource Source)> _all =
        sources.SelectMany(s => s.Triggers.Select(t => (t, s))).ToList();

    public IReadOnlyList<AutomationTrigger> Triggers => _all.Select(x => x.Trigger).ToList();

    public (AutomationTrigger Trigger, IAutomationTriggerSource Source)? Find(string code) =>
        _all.FirstOrDefault(x => x.Trigger.Code == code) is { Trigger: not null } hit ? hit : null;

    public IEnumerable<(AutomationTrigger Trigger, IAutomationTriggerSource Source)> ForEvent(string eventType) =>
        _all.Where(x => x.Trigger.Kind == AutomationTrigger.KindEvent && x.Trigger.EventType == eventType);
}

public sealed record AutomationCatalogDto(IReadOnlyList<AutomationTrigger> Triggers, IReadOnlyDictionary<string, string[]> Operators,
    IReadOnlyList<string> ActionTypes, IReadOnlyList<string> Recipients, int MaxDepth, int MaxActions, int MaxDelayMinutes);

/// <param name="Condition">{"op":"AND|OR","items":[{"field","operator","value"} | nested group]}; null = always.</param>
/// <param name="Actions">[{"type":"SEND_MESSAGE|NOTIFY|CREATE_TASK", …, "delayMinutes"}]</param>
public sealed record SaveAutomationRuleRequest(long? LegalEntityId, long? ProjectId, string? Name, string? Description, string? TriggerCode, int? TriggerOffset,
    JsonElement? Condition, JsonElement? Actions, int? MaxPerHour, string? ChangeNote);
public sealed record RejectAutomationRequest(string? Reason);

public sealed record AutomationRuleListItem(long Id, string Name, long LegalEntityId, long? ProjectId, string Status, string? TriggerCode, int? ActiveVersionNo,
    int LatestVersionNo, string? LatestVersionStatus, DateTime CreatedAt, int Done24h, int Failed24h);
public sealed record AutomationVersionDto(long Id, int VersionNo, string TriggerCode, int? TriggerOffset, JsonElement Condition, JsonElement Actions, int MaxPerHour,
    string Status, long? CreatedBy, long? UpdatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ActivatedBy, DateTime? ActivatedAt,
    long? RejectedBy, string? RejectReason, string? ChangeNote);
public sealed record AutomationRuleDto(long Id, string Name, string? Description, long LegalEntityId, long? ProjectId, string Status, long? ActiveVersionId,
    DateTime? PausedAt, long? CreatedBy, DateTime CreatedAt, IReadOnlyList<AutomationVersionDto> Versions);
public sealed record AutomationExecutionDto(long Id, long RuleId, string RuleName, int VersionNo, string TriggerCode, string EventKey, string EntityType, long EntityId,
    short ActionNo, string ActionType, string Status, string? Reason, DateTime RunAt, DateTime? ExecutedAt, DateTime CreatedAt, short ChainDepth, string? ResultRef);
public sealed record AutomationDryRunItem(string EventKey, DateTime OccurredAt, string EntityType, long EntityId, bool Matched, string? Reason,
    IReadOnlyDictionary<string, object?> Fields);
public sealed record AutomationDryRunResult(string TriggerCode, string Kind, int Scanned, int Matched, IReadOnlyList<AutomationDryRunItem> Items);
public sealed record AutomationTemplateDto(string Source, string Channel, string? SmsText, string? TemplateId);

/// <summary>
/// Tenant-configured automation rules (ADR-081): drafts and versions, submit, activation by a second person with automation.rule.activate (never the
/// author, last editor or submitter), reject, pause / resume, dry-run on recent data and the execution log. Every change is audited. The scope
/// (legal entity, project) is fixed at creation; an active version is immutable – an edit makes a new draft that runs only once activated.
/// </summary>
public sealed class AutomationRuleService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IClock clock,
    AutomationCatalog catalog, IUserDirectory users) : RepositoryBase(db)
{
    public const string Entity = "core.AutomationRule";

    public AutomationCatalogDto Catalog()
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleView);
        return new(catalog.Triggers, AutomationConditions.Operators, AutomationActionTypes.All, AutomationActionTypes.Recipients,
            AutomationConditions.MaxDepth, AutomationActionTypes.MaxActions, AutomationActionTypes.MaxDelayMinutes);
    }

    /// <summary>Message texts already configured for the fixed automations (ADR-066) – offered as templates in the builder. No personal data.</summary>
    public async Task<IReadOnlyList<AutomationTemplateDto>> TemplatesAsync(CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleManage);
        return (await QueryAsync<AutomationTemplateDto>("""
            SELECT Code AS Source, Channel, SmsText, TemplateId FROM core.MessageAutomation WHERE SmsText IS NOT NULL OR TemplateId IS NOT NULL ORDER BY Code;
            """)).ToList();
    }

    public async Task<IReadOnlyList<AutomationRuleListItem>> ListAsync(string? status, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleView);
        var since = clock.UtcNow.AddHours(-24);
        return (await QueryAsync<AutomationRuleListItem>("""
            SELECT r.Id, r.Name, r.LegalEntityId, r.ProjectId, r.Status, COALESCE(av.TriggerCode, lv.TriggerCode) AS TriggerCode, av.VersionNo AS ActiveVersionNo,
                   r.LatestVersionNo, lv.Status AS LatestVersionStatus, r.CreatedAt,
                   (SELECT COUNT(*) FROM core.AutomationExecution e WHERE e.RuleId = r.Id AND e.Status = 'DONE' AND e.CreatedAt >= @since) AS Done24h,
                   (SELECT COUNT(*) FROM core.AutomationExecution e WHERE e.RuleId = r.Id AND e.Status = 'FAILED' AND e.CreatedAt >= @since) AS Failed24h
            FROM core.AutomationRule r
            LEFT JOIN core.AutomationRuleVersion av ON av.Id = r.ActiveVersionId
            LEFT JOIN core.AutomationRuleVersion lv ON lv.RuleId = r.Id AND lv.VersionNo = r.LatestVersionNo
            WHERE r.IsDeleted = 0 AND (@status IS NULL OR r.Status = @status)
            ORDER BY r.Id DESC;
            """, new { status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant(), since })).ToList();
    }

    public async Task<AutomationRuleDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleView);
        return await LoadDtoAsync(id);
    }

    private async Task<AutomationRuleDto> LoadDtoAsync(long id)
    {
        var r = await FirstAsync<RuleRow>("""
            SELECT Id, Name, Description, LegalEntityId, ProjectId, Status, ActiveVersionId, PausedAt, CreatedBy, CreatedAt, LatestVersionNo
            FROM core.AutomationRule WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Quy tắc tự động hoá", id);
        var versions = (await QueryAsync<VersionRow>($"{VersionSelect} WHERE RuleId = @id ORDER BY VersionNo DESC;", new { id }))
            .Select(v => new AutomationVersionDto(v.Id, v.VersionNo, v.TriggerCode, v.TriggerOffset, Parse(v.ConditionJson), Parse(v.ActionsJson), v.MaxPerHour,
                v.Status, v.CreatedBy, v.UpdatedBy, v.CreatedAt, v.SubmittedBy, v.SubmittedAt, v.ActivatedBy, v.ActivatedAt, v.RejectedBy, v.RejectReason,
                v.ChangeNote)).ToList();
        return new AutomationRuleDto(r.Id, r.Name, r.Description, r.LegalEntityId, r.ProjectId, r.Status, r.ActiveVersionId, r.PausedAt, r.CreatedBy,
            r.CreatedAt, versions);
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>Validated definition of a version: trigger from the catalogue, offset in range, condition and actions checked against its fields.</summary>
    private async Task<(AutomationTrigger Trigger, int? Offset, string Condition, string Actions, int MaxPerHour)> ValidateAsync(SaveAutomationRuleRequest r,
        CancellationToken ct)
    {
        var code = (r.TriggerCode ?? "").Trim().ToUpperInvariant();
        var trigger = catalog.Find(code)?.Trigger ?? throw ValidationException.For("triggerCode", "Sự kiện không có trong danh mục.");
        int? offset = null;
        if (trigger.Kind == AutomationTrigger.KindSchedule)
        {
            offset = r.TriggerOffset ?? throw ValidationException.For("triggerOffset", "Nhập số ngày / giờ cho sự kiện theo lịch.");
            if (offset < trigger.OffsetMin || offset > trigger.OffsetMax)
                throw ValidationException.For("triggerOffset", $"Từ {trigger.OffsetMin} đến {trigger.OffsetMax}.");
        }
        var condition = AutomationConditions.Parse(r.Condition, trigger);
        var actions = AutomationActions.Parse(r.Actions, trigger);
        var userIds = actions.Where(a => a.UserId is not null).Select(a => a.UserId!.Value).Distinct().ToList();
        if (userIds.Count > 0)
        {
            var found = (await users.GetUsersAsync(userIds, ct)).Where(u => u.IsActive && u.UserType == "INTERNAL").Select(u => u.Id).ToHashSet();
            if (userIds.FirstOrDefault(u => !found.Contains(u)) is var missing and > 0)
                throw ValidationException.For("actions", $"Người dùng {missing} không phải người dùng nội bộ đang hoạt động.");
        }
        foreach (var role in actions.Where(a => a.RoleCode is not null).Select(a => a.RoleCode!).Distinct())
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE RoleCode = @role AND IsDeleted = 0;", new { role }) == 0)
                throw ValidationException.For("actions", $"Vai trò '{role}' không tồn tại.");
        var maxPerHour = r.MaxPerHour ?? 60;
        if (maxPerHour is < 1 or > 1000) throw ValidationException.For("maxPerHour", "Từ 1 đến 1000 lần mỗi giờ.");
        return (trigger, offset, AutomationConditions.ToJson(condition), AutomationActions.ToJson(actions), maxPerHour);
    }

    private static string Name(string? name) =>
        string.IsNullOrWhiteSpace(name) ? throw ValidationException.For("name", "Bắt buộc.")
        : name.Trim().Length > 200 ? throw ValidationException.For("name", "Tối đa 200 ký tự.") : name.Trim();

    private static string? Optional(string? v, string field, int max) =>
        string.IsNullOrWhiteSpace(v) ? null : v.Trim().Length > max ? throw ValidationException.For(field, $"Tối đa {max} ký tự.") : v.Trim();

    public async Task<AutomationRuleDto> CreateAsync(SaveAutomationRuleRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleManage);
        var le = r.LegalEntityId ?? (me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân."));
        if (!me.LegalEntityIds.Contains(le)) throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.");
        if (r.ProjectId is <= 0) throw ValidationException.For("projectId", "Dự án không hợp lệ.");
        var name = Name(r.Name);
        var description = Optional(r.Description, "description", 1000);
        var note = Optional(r.ChangeNote, "changeNote", 1000);
        var v = await ValidateAsync(r, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var ruleId = await ScalarAsync<long>("""
                INSERT core.AutomationRule (TenantId, LegalEntityId, Name, Description, ProjectId, Status, LatestVersionNo, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @le, @name, @description, @ProjectId, 'DRAFT', 1, @UserId);
                """, new { me.TenantId, le, name, description, r.ProjectId, me.UserId });
            await ExecAsync("""
                INSERT core.AutomationRuleVersion (TenantId, RuleId, VersionNo, TriggerCode, TriggerOffset, ConditionJson, ActionsJson, MaxPerHour, Status, ChangeNote, CreatedBy)
                VALUES (@TenantId, @ruleId, 1, @code, @offset, @cond, @actions, @max, 'DRAFT', @note, @UserId);
                """, new { me.TenantId, ruleId, code = v.Trigger.Code, offset = v.Offset, cond = v.Condition, actions = v.Actions, max = v.MaxPerHour, note, me.UserId });
            await audit.WriteAsync("CREATE", Entity, ruleId, after: new { name, le, r.ProjectId, trigger = v.Trigger.Code, v.Offset, condition = v.Condition,
                actions = v.Actions, v.MaxPerHour }, legalEntityId: le, ct: ct);
            return ruleId;
        }, ct: ct);
        return await LoadDtoAsync(id);
    }

    /// <summary>Edits the latest draft, or starts a new draft version when the latest was activated, superseded or rejected. A submitted version
    /// is not editable (reject it first).</summary>
    public async Task<AutomationRuleDto> UpdateAsync(long id, SaveAutomationRuleRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleManage);
        var rule = await RuleAsync(id);
        if (r.LegalEntityId is { } le && le != rule.LegalEntityId || r.ProjectId != rule.ProjectId)
            throw new BusinessRuleException("AUTOMATION_SCOPE_FIXED", "Không đổi pháp nhân / dự án của quy tắc; hãy tạo quy tắc mới.");
        var name = Name(r.Name);
        var description = Optional(r.Description, "description", 1000);
        var note = Optional(r.ChangeNote, "changeNote", 1000);
        var v = await ValidateAsync(r, ct);
        await Db.InTransactionAsync(async () =>
        {
            var latest = await LatestAsync(id, lockRow: true);
            if (latest.Status == "SUBMITTED")
                throw new BusinessRuleException("AUTOMATION_VERSION_SUBMITTED", "Phiên bản đang chờ kích hoạt; người kích hoạt từ chối trước khi sửa.");
            if (latest.Status == "DRAFT")
                await ExecAsync("""
                    UPDATE core.AutomationRuleVersion SET TriggerCode = @code, TriggerOffset = @offset, ConditionJson = @cond, ActionsJson = @actions,
                        MaxPerHour = @max, ChangeNote = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @Id AND Status = 'DRAFT';
                    """, new { latest.Id, code = v.Trigger.Code, offset = v.Offset, cond = v.Condition, actions = v.Actions, max = v.MaxPerHour, note, me.UserId });
            else
            {
                var no = latest.VersionNo + 1;
                await ExecAsync("""
                    INSERT core.AutomationRuleVersion (TenantId, RuleId, VersionNo, TriggerCode, TriggerOffset, ConditionJson, ActionsJson, MaxPerHour, Status, ChangeNote, CreatedBy)
                    VALUES (@TenantId, @id, @no, @code, @offset, @cond, @actions, @max, 'DRAFT', @note, @UserId);
                    UPDATE core.AutomationRule SET LatestVersionNo = @no WHERE Id = @id;
                    """, new { me.TenantId, id, no, code = v.Trigger.Code, offset = v.Offset, cond = v.Condition, actions = v.Actions, max = v.MaxPerHour, note, me.UserId });
            }
            await ExecAsync("""
                UPDATE core.AutomationRule SET Name = @name, Description = @description, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id;
                """, new { id, name, description, me.UserId });
            await audit.WriteAsync("UPDATE", Entity, id, before: new { rule.Name, latest.VersionNo, latest.Status },
                after: new { name, trigger = v.Trigger.Code, v.Offset, condition = v.Condition, actions = v.Actions, v.MaxPerHour }, legalEntityId: rule.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadDtoAsync(id);
    }

    public async Task<AutomationRuleDto> SubmitAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleManage);
        var rule = await RuleAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            var latest = await LatestAsync(id, lockRow: true);
            if (latest.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình phiên bản nháp.");
            await ExecAsync("""
                UPDATE core.AutomationRuleVersion SET Status = 'SUBMITTED', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @Id;
                """, new { latest.Id, me.UserId });
            await audit.WriteAsync("SUBMIT", Entity, id, after: new { latest.VersionNo }, legalEntityId: rule.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadDtoAsync(id);
    }

    /// <summary>
    /// Four eyes (consistent with signing authorities / partner activation): the activator holds automation.rule.activate (critical, step-up,
    /// people only) and is neither the author, the last editor nor the submitter of the version. The definition is validated again against the
    /// current catalogue. The previous active version is superseded.
    /// </summary>
    public async Task<AutomationRuleDto> ActivateAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleActivate);
        var rule = await RuleAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            var latest = await LatestAsync(id, lockRow: true);
            if (latest.Status != "SUBMITTED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ kích hoạt phiên bản đã trình.");
            if (me.UserId == latest.CreatedBy || me.UserId == latest.UpdatedBy || me.UserId == latest.SubmittedBy)
                throw new BusinessRuleException("SOD_VIOLATION", "Người soạn / sửa / trình quy tắc không tự kích hoạt (4 mắt).");
            await ValidateAsync(new SaveAutomationRuleRequest(null, null, null, null, latest.TriggerCode, latest.TriggerOffset, Parse(latest.ConditionJson),
                Parse(latest.ActionsJson), latest.MaxPerHour, null), ct);
            await ExecAsync("""
                UPDATE core.AutomationRuleVersion SET Status = 'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE RuleId = @id AND Status = 'ACTIVE';
                UPDATE core.AutomationRuleVersion SET Status = 'ACTIVE', ActivatedBy = @UserId, ActivatedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @versionId;
                UPDATE core.AutomationRule SET Status = 'ACTIVE', ActiveVersionId = @versionId, PausedAt = NULL, PausedBy = NULL, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId WHERE Id = @id;
                """, new { id, versionId = latest.Id, me.UserId });
            await audit.WriteAsync("ACTIVATE", Entity, id, before: new { rule.Status, rule.ActiveVersionId }, after: new { latest.VersionNo, versionId = latest.Id },
                legalEntityId: rule.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadDtoAsync(id);
    }

    public async Task<AutomationRuleDto> RejectAsync(long id, RejectAutomationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleActivate);
        var reason = Optional(r.Reason, "reason", 1000) ?? throw ValidationException.For("reason", "Nhập lý do từ chối.");
        var rule = await RuleAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            var latest = await LatestAsync(id, lockRow: true);
            if (latest.Status != "SUBMITTED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ từ chối phiên bản đã trình.");
            await ExecAsync("""
                UPDATE core.AutomationRuleVersion SET Status = 'REJECTED', RejectedBy = @UserId, RejectReason = @reason, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @Id;
                """, new { latest.Id, me.UserId, reason });
            await audit.WriteAsync("REJECT", Entity, id, after: new { latest.VersionNo, reason }, legalEntityId: rule.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadDtoAsync(id);
    }

    /// <summary>Stops the rule at once: nothing new starts and pending delayed actions are cancelled when they come due.</summary>
    public async Task<AutomationRuleDto> PauseAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleManage);
        var rule = await RuleAsync(id);
        if (rule.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ tạm dừng quy tắc đang chạy.");
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE core.AutomationRule SET Status = 'PAUSED', PausedAt = SYSUTCDATETIME(), PausedBy = @UserId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'ACTIVE';
                """, new { id, me.UserId });
            await audit.WriteAsync("PAUSE", Entity, id, before: new { rule.Status }, after: new { Status = "PAUSED" }, legalEntityId: rule.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadDtoAsync(id);
    }

    /// <summary>Runs the already activated version again (it was approved by a second person); needs automation.rule.activate.</summary>
    public async Task<AutomationRuleDto> ResumeAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleActivate);
        var rule = await RuleAsync(id);
        if (rule.Status != "PAUSED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ chạy lại quy tắc đang tạm dừng.");
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE core.AutomationRule SET Status = 'ACTIVE', PausedAt = NULL, PausedBy = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'PAUSED';
                """, new { id, me.UserId });
            await audit.WriteAsync("RESUME", Entity, id, before: new { rule.Status }, after: new { Status = "ACTIVE" }, legalEntityId: rule.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadDtoAsync(id);
    }

    public async Task<IReadOnlyList<AutomationExecutionDto>> ExecutionsAsync(long? ruleId, string? status, int take, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleView);
        take = Math.Clamp(take, 1, 500);
        // The join on core.AutomationRule applies its legal-entity row-level security: only logs of visible rules.
        return (await QueryAsync<AutomationExecutionDto>("""
            SELECT TOP (@take) e.Id, e.RuleId, r.Name AS RuleName, v.VersionNo, e.TriggerCode, e.EventKey, e.EntityType, e.EntityId, e.ActionNo, e.ActionType,
                   e.Status, e.Reason, e.RunAt, e.ExecutedAt, e.CreatedAt, e.ChainDepth, e.ResultRef
            FROM core.AutomationExecution e
            JOIN core.AutomationRule r ON r.Id = e.RuleId AND r.IsDeleted = 0
            JOIN core.AutomationRuleVersion v ON v.Id = e.VersionId
            WHERE (@ruleId IS NULL OR e.RuleId = @ruleId) AND (@status IS NULL OR e.Status = @status)
            ORDER BY e.Id DESC;
            """, new { take, ruleId, status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant() })).ToList();
    }

    /// <summary>
    /// "Thử với dữ liệu gần đây": which recent events (last <paramref name="days"/> days, at most 200) or which records due now (schedule triggers)
    /// the latest version would match – nothing is executed, nothing is written. Data is read with the caller's own visibility.
    /// </summary>
    public async Task<AutomationDryRunResult> DryRunAsync(long id, int days, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleManage);
        var rule = await RuleAsync(id);
        var v = await LatestAsync(id, lockRow: false);
        var (trigger, source) = catalog.Find(v.TriggerCode) ?? throw new BusinessRuleException("AUTOMATION_TRIGGER_UNAVAILABLE", "Sự kiện không còn trong danh mục.");
        var condition = AutomationConditions.Parse(Parse(v.ConditionJson), trigger);
        var facts = new List<AutomationFact>();
        var scanned = 0;
        if (trigger.Kind == AutomationTrigger.KindEvent)
        {
            var since = clock.UtcNow.AddDays(-Math.Clamp(days, 1, 90));
            var events = (await QueryAsync<OutboxRow>("""
                SELECT TOP (200) EventId, EventType, EventVersion, TenantId, LegalEntityId, PayloadJson, CorrelationId, OccurredAt
                FROM core.OutboxMessage WHERE EventType = @EventType AND OccurredAt >= @since AND (LegalEntityId IS NULL OR LegalEntityId = @le)
                ORDER BY Id DESC;
                """, new { trigger.EventType, since, le = rule.LegalEntityId })).ToList();
            scanned = events.Count;
            foreach (var e in events)
                if (await source.FromEventAsync(trigger.Code, e.ToEnvelope(), ct) is { } fact) facts.Add(fact);
        }
        else
        {
            facts.AddRange(await source.ScanAsync(trigger.Code, v.TriggerOffset ?? 0, clock.UtcNow, ct));
            scanned = facts.Count;
        }
        var items = new List<AutomationDryRunItem>();
        foreach (var f in facts)
        {
            string? reason = null;
            if (f.LegalEntityId != rule.LegalEntityId || rule.ProjectId is { } p && f.ProjectId != p) reason = "OUT_OF_SCOPE";
            else if (!AutomationConditions.Evaluate(condition, f.Fields, trigger)) reason = "CONDITION";
            items.Add(new(f.EventKey, f.OccurredAt, f.EntityType, f.EntityId, reason is null, reason, AutomationValues.ForJson(trigger, f.Fields)));
        }
        await audit.WriteAsync("DRY_RUN", Entity, id, after: new { v.VersionNo, scanned, matched = items.Count(i => i.Matched) },
            legalEntityId: rule.LegalEntityId, ct: ct);
        return new(trigger.Code, trigger.Kind, scanned, items.Count(i => i.Matched), items.Take(100).ToList());
    }

    private async Task<RuleRow> RuleAsync(long id) =>
        await FirstAsync<RuleRow>("""
            SELECT Id, Name, Description, LegalEntityId, ProjectId, Status, ActiveVersionId, PausedAt, CreatedBy, CreatedAt, LatestVersionNo
            FROM core.AutomationRule WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Quy tắc tự động hoá", id);

    private async Task<VersionRow> LatestAsync(long id, bool lockRow) =>
        await FirstAsync<VersionRow>($"""
            {VersionSelect.Replace("FROM core.AutomationRuleVersion", lockRow ? "FROM core.AutomationRuleVersion WITH (UPDLOCK, HOLDLOCK)" : "FROM core.AutomationRuleVersion")}
            WHERE RuleId = @id AND VersionNo = (SELECT LatestVersionNo FROM core.AutomationRule WHERE Id = @id);
            """, new { id }) ?? throw new NotFoundException("Phiên bản quy tắc", id);

    private const string VersionSelect = """
        SELECT Id, RuleId, VersionNo, TriggerCode, TriggerOffset, ConditionJson, ActionsJson, MaxPerHour, Status, CreatedBy, UpdatedBy, CreatedAt, SubmittedBy,
               SubmittedAt, ActivatedBy, ActivatedAt, RejectedBy, RejectReason, ChangeNote
        FROM core.AutomationRuleVersion
        """;

    internal sealed class RuleRow
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string? Description { get; init; }
        public long LegalEntityId { get; init; }
        public long? ProjectId { get; init; }
        public string Status { get; init; } = "";
        public long? ActiveVersionId { get; init; }
        public DateTime? PausedAt { get; init; }
        public long? CreatedBy { get; init; }
        public DateTime CreatedAt { get; init; }
        public int LatestVersionNo { get; init; }
    }

    internal sealed class VersionRow
    {
        public long Id { get; init; }
        public long RuleId { get; init; }
        public int VersionNo { get; init; }
        public string TriggerCode { get; init; } = "";
        public int? TriggerOffset { get; init; }
        public string ConditionJson { get; init; } = "{}";
        public string ActionsJson { get; init; } = "[]";
        public int MaxPerHour { get; init; }
        public string Status { get; init; } = "";
        public long? CreatedBy { get; init; }
        public long? UpdatedBy { get; init; }
        public DateTime CreatedAt { get; init; }
        public long? SubmittedBy { get; init; }
        public DateTime? SubmittedAt { get; init; }
        public long? ActivatedBy { get; init; }
        public DateTime? ActivatedAt { get; init; }
        public long? RejectedBy { get; init; }
        public string? RejectReason { get; init; }
        public string? ChangeNote { get; init; }
    }
}

internal sealed class OutboxRow
{
    public Guid EventId { get; init; }
    public string EventType { get; init; } = "";
    public int EventVersion { get; init; }
    public long TenantId { get; init; }
    public long? LegalEntityId { get; init; }
    public string PayloadJson { get; init; } = "{}";
    public string? CorrelationId { get; init; }
    public DateTime OccurredAt { get; init; }

    public OutboxEnvelope ToEnvelope() => new(EventId, EventType, EventVersion, TenantId, LegalEntityId, PayloadJson, CorrelationId, OccurredAt);
}

/// <summary>
/// Tenant sending limits of automated customer messages (ADR-096, BQ-174): quiet hours and the hourly cap, always inside the hard bounds of
/// <see cref="AutomationSendingSettings"/>. View: automation.rule.view; change: automation.rule.activate (the approver role – changing when
/// customers may be messaged is as sensitive as activating a rule). Audited by the setting store.
/// </summary>
public sealed class AutomationSendingSettingsService(IPermissionChecker permissions, ITenantSettings settings)
{
    public sealed record Dto(int QuietFromHour, int QuietUntilHour, int MaxMessagesPerHour, bool AllowServiceInQuietHours, bool IsDefault,
        int QuietFromMin, int QuietFromMax, int QuietUntilMin, int QuietUntilMax, int MaxPerHourMin, int MaxPerHourMax);

    public sealed record Request(int? QuietFromHour, int? QuietUntilHour, int? MaxMessagesPerHour, bool? AllowServiceInQuietHours);

    public async Task<Dto> GetAsync(CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleView);
        var json = await settings.GetAsync(TenantSettingKeys.AutomationSending, ct);
        return ToDto(AutomationSendingSettings.Read(json), json is null);
    }

    public async Task<Dto> SaveAsync(Request r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AutomationRuleActivate);
        var d = AutomationSendingSettings.Default;
        var s = new AutomationSendingSettings(r.QuietFromHour ?? d.QuietFromHour, r.QuietUntilHour ?? d.QuietUntilHour,
            r.MaxMessagesPerHour ?? d.MaxMessagesPerHour, r.AllowServiceInQuietHours ?? d.AllowServiceInQuietHours);
        if (s.Problems() is { Count: > 0 } errors) throw ValidationException.For("settings", string.Join(" ", errors));
        await settings.SetAsync(TenantSettingKeys.AutomationSending,
            System.Text.Json.JsonSerializer.Serialize(s, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), ct);
        return ToDto(s, false);
    }

    private static Dto ToDto(AutomationSendingSettings s, bool isDefault) => new(s.QuietFromHour, s.QuietUntilHour, s.MaxMessagesPerHour,
        s.AllowServiceInQuietHours, isDefault, AutomationSendingSettings.QuietFromMin, AutomationSendingSettings.QuietFromMax,
        AutomationSendingSettings.QuietUntilMin, AutomationSendingSettings.QuietUntilMax, AutomationSendingSettings.MaxPerHourMin,
        AutomationSendingSettings.MaxPerHourMax);
}
