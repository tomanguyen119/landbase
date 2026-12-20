using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Notifications;

public sealed record AutomationEngineSummary(int Events, int Facts, int Started, int Executed, int Skipped, int Failed)
{
    public static AutomationEngineSummary operator +(AutomationEngineSummary a, AutomationEngineSummary b) =>
        new(a.Events + b.Events, a.Facts + b.Facts, a.Started + b.Started, a.Executed + b.Executed, a.Skipped + b.Skipped, a.Failed + b.Failed);
    public static readonly AutomationEngineSummary Zero = new(0, 0, 0, 0, 0, 0);
}

/// <summary>
/// Runs the active automation rules of one tenant (ADR-081). Works in a scope fixed to the tenant with all of its legal entities visible:
/// 1. new outbox events of the catalogue's event types (each event once: core.InboxMessage, handler "automation-engine") → occurrences;
/// 2. schedule triggers scanned for the rule's offset;
/// 3. delayed actions that came due: the record is reloaded and the condition evaluated again (else SKIPPED_CONDITION).
/// Every occurrence is checked for scope (legal entity / project), loop depth, condition and the rule's hourly limit, then one execution row per
/// action is claimed with a unique key (rule version, event, target, action) – a repeat never executes twice. Actions run at most once (the
/// row is claimed before the action). Only the catalogue's actions exist: message, in-app notification, CRM follow-up task.
/// </summary>
public sealed class AutomationEngine(IDbSession db, AutomationCatalog catalog, IServiceScopeFactory scopes, IDataContextAccessor ctx, IClock clock,
    ILogger<AutomationEngine> logger, ITenantSettings? tenantSettings = null) : RepositoryBase(db)
{
    public const string InboxHandler = "automation-engine";
    /// <summary>Correlation of everything an action writes: "aut:{ruleId}:{depth}". Events carrying it have that chain depth.</summary>
    public const string CorrelationPrefix = "aut:";
    /// <summary>Events produced by actions (depth 1) may start other rules but never the same rule; nothing starts from depth 2.</summary>
    public const int MaxChainDepth = 1;
    public const int QuietFromHour = 21, QuietUntilHour = 7;

    internal sealed class ActiveRule
    {
        public long RuleId { get; init; }
        public long VersionId { get; init; }
        public long LegalEntityId { get; init; }
        public long? ProjectId { get; init; }
        public string TriggerCode { get; init; } = "";
        public int? TriggerOffset { get; init; }
        public string ConditionJson { get; init; } = "{}";
        public string ActionsJson { get; init; } = "[]";
        public int MaxPerHour { get; init; }
        public DateTime ActivatedAt { get; init; }
    }

    private sealed class Counter { public int Events, Facts, Started, Executed, Skipped, Failed; }

    private AutomationSendingSettings sending = AutomationSendingSettings.Default;

    public async Task<AutomationEngineSummary> RunAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        // ADR-096: the tenant's quiet hours and hourly message cap (within the hard bounds); default 21:00–07:00, 60 messages / hour.
        sending = AutomationSendingSettings.Read(tenantSettings is null ? null : await tenantSettings.GetAsync(TenantSettingKeys.AutomationSending, ct));
        var c = new Counter();
        var rules = (await QueryAsync<ActiveRule>("""
            SELECT r.Id AS RuleId, v.Id AS VersionId, r.LegalEntityId, r.ProjectId, v.TriggerCode, v.TriggerOffset, v.ConditionJson, v.ActionsJson, v.MaxPerHour,
                   v.ActivatedAt
            FROM core.AutomationRule r JOIN core.AutomationRuleVersion v ON v.Id = r.ActiveVersionId AND v.Status = 'ACTIVE'
            WHERE r.Status = 'ACTIVE' AND r.IsDeleted = 0;
            """)).ToList();

        // 1. events
        var byTrigger = rules.GroupBy(r => r.TriggerCode).ToDictionary(g => g.Key, g => g.ToList());
        var eventTypes = rules.Select(r => catalog.Find(r.TriggerCode)?.Trigger).Where(t => t?.Kind == AutomationTrigger.KindEvent)
            .Select(t => t!.EventType!).Distinct().ToArray();
        if (eventTypes.Length > 0)
        {
            var since = rules.Min(r => r.ActivatedAt);
            var events = (await QueryAsync<OutboxRow>("""
                SELECT TOP (500) o.EventId, o.EventType, o.EventVersion, o.TenantId, o.LegalEntityId, o.PayloadJson, o.CorrelationId, o.OccurredAt
                FROM core.OutboxMessage o
                WHERE o.EventType IN @eventTypes AND o.OccurredAt >= @since
                  AND NOT EXISTS (SELECT 1 FROM core.InboxMessage i WHERE i.Handler = @InboxHandler AND i.EventId = o.EventId)
                ORDER BY o.Id;
                """, new { eventTypes, since, InboxHandler })).ToList();
            foreach (var e in events)
            {
                ct.ThrowIfCancellationRequested();
                c.Events++;
                var (depth, sourceRule) = ChainOf(e.CorrelationId);
                foreach (var (trigger, source) in catalog.ForEvent(e.EventType))
                {
                    if (!byTrigger.TryGetValue(trigger.Code, out var triggerRules)) continue;
                    AutomationFact? fact;
                    try { fact = await source.FromEventAsync(trigger.Code, e.ToEnvelope(), ct); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Automation trigger {Trigger} could not read event {EventId}", trigger.Code, e.EventId);
                        continue;
                    }
                    if (fact is null) continue;
                    fact = fact with { ChainDepth = depth, SourceCorrelation = sourceRule?.ToString() };
                    c.Facts++;
                    foreach (var rule in triggerRules.Where(r => r.ActivatedAt <= e.OccurredAt))
                        await ProcessAsync(rule, trigger, fact, now, c, ct);
                }
                await ExecAsync("""
                    INSERT core.InboxMessage (TenantId, EventId, Handler, ProcessedAt)
                    SELECT @TenantId, @EventId, @InboxHandler, SYSUTCDATETIME()
                    WHERE NOT EXISTS (SELECT 1 FROM core.InboxMessage WHERE Handler = @InboxHandler AND EventId = @EventId);
                    """, new { e.TenantId, e.EventId, InboxHandler });
            }
        }

        // 2. schedule triggers
        foreach (var rule in rules)
        {
            if (catalog.Find(rule.TriggerCode) is not { } hit || hit.Trigger.Kind != AutomationTrigger.KindSchedule) continue;
            IReadOnlyList<AutomationFact> facts;
            try { facts = await hit.Source.ScanAsync(hit.Trigger.Code, rule.TriggerOffset ?? 0, now, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Automation schedule trigger {Trigger} failed", rule.TriggerCode);
                continue;
            }
            foreach (var fact in facts)
            {
                c.Facts++;
                await ProcessAsync(rule, hit.Trigger, fact, now, c, ct);
            }
        }

        // 3. delayed actions due now
        await RunDueAsync(now, c, ct);
        return new(c.Events, c.Facts, c.Started, c.Executed, c.Skipped, c.Failed);
    }

    public static (int Depth, long? SourceRule) ChainOf(string? correlationId)
    {
        if (correlationId is null || !correlationId.StartsWith(CorrelationPrefix, StringComparison.Ordinal)) return (0, null);
        var parts = correlationId[CorrelationPrefix.Length..].Split(':');
        return parts.Length >= 2 && long.TryParse(parts[0], out var rule) && int.TryParse(parts[1], out var depth) ? (depth, rule) : (0, null);
    }

    private async Task ProcessAsync(ActiveRule rule, AutomationTrigger trigger, AutomationFact fact, DateTime now, Counter c, CancellationToken ct)
    {
        if (fact.LegalEntityId != rule.LegalEntityId || rule.ProjectId is { } p && fact.ProjectId != p) return;
        var target = $"{fact.EntityType}:{fact.EntityId}";
        if (await ScalarAsync<int>("""
                SELECT COUNT(*) FROM core.AutomationExecution WHERE VersionId = @VersionId AND EventKey = @EventKey AND TargetKey = @target;
                """, new { rule.VersionId, fact.EventKey, target }) > 0) return;   // idempotent: this occurrence was handled
        var factJson = FactJson(trigger, fact);

        if (fact.ChainDepth > MaxChainDepth || fact.ChainDepth >= 1 && fact.SourceCorrelation == rule.RuleId.ToString())
        {
            await RecordAsync(rule, fact, target, 0, "-", "SKIPPED_LOOP", $"Sự kiện do tự động hoá sinh ra (cấp {fact.ChainDepth}).", now, factJson);
            c.Skipped++;
            return;
        }
        ConditionGroup condition;
        try
        {
            using var doc = JsonDocument.Parse(rule.ConditionJson);
            condition = AutomationConditions.Parse(doc.RootElement.Clone(), trigger);
        }
        catch (AppException e)
        {
            await RecordAsync(rule, fact, target, 0, "-", "FAILED", "Điều kiện không còn hợp lệ: " + e.Message, now, factJson);
            c.Failed++;
            return;
        }
        if (!AutomationConditions.Evaluate(condition, fact.Fields, trigger))
        {
            await RecordAsync(rule, fact, target, 0, "-", "SKIPPED_CONDITION", "Không thoả điều kiện.", now, factJson);
            c.Skipped++;
            return;
        }
        var started = await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AutomationExecution WHERE RuleId = @RuleId AND ActionNo = 1 AND CreatedAt >= @from;
            """, new { rule.RuleId, from = now.AddHours(-1) });
        if (started >= rule.MaxPerHour)
        {
            await RecordAsync(rule, fact, target, 0, "-", "SKIPPED_RATE_LIMIT", $"Vượt giới hạn {rule.MaxPerHour} lần / giờ.", now, factJson);
            c.Skipped++;
            return;
        }
        c.Started++;
        var actions = AutomationActions.FromJson(rule.ActionsJson);
        for (var i = 0; i < actions.Count; i++)
        {
            var a = actions[i];
            var runAt = now.AddMinutes(a.DelayMinutes);
            if (a.Type == AutomationActionTypes.SendMessage) runAt = await SendSlotAsync(runAt, a, now);
            var id = await RecordAsync(rule, fact, target, (short)(i + 1), a.Type, "PENDING", runAt > now ? "Chờ đến giờ chạy." : null, runAt, factJson);
            if (id is { } rowId && runAt <= now) await ExecuteAsync(rowId, rule, trigger, a, fact, c, ct);
        }
    }

    /// <summary>Messages to customers only between 07:00 and 21:00 Vietnam time; later ones wait for 07:00.</summary>
    public static DateTime OutsideQuietHours(DateTime utc) => OutsideQuietHours(utc, QuietFromHour, QuietUntilHour);

    /// <summary>Messages to customers only between <paramref name="untilHour"/> and <paramref name="fromHour"/> Vietnam time (tenant setting).</summary>
    public static DateTime OutsideQuietHours(DateTime utc, int fromHour, int untilHour)
    {
        var local = utc.AddHours(7);
        if (local.Hour >= untilHour && local.Hour < fromHour) return utc;
        var day = local.Hour >= fromHour ? local.Date.AddDays(1) : local.Date;
        return day.AddHours(untilHour).AddHours(-7);
    }

    /// <summary>
    /// When a message may go out: after the quiet hours (MARKETING always; SERVICE unless the tenant allows it) and under the tenant's hourly cap –
    /// a message over the cap waits 15 minutes and is checked again (it is never dropped).
    /// </summary>
    private async Task<DateTime> SendSlotAsync(DateTime runAt, AutomationAction a, DateTime now)
    {
        if (a.Purpose == "MARKETING" || !sending.AllowServiceInQuietHours)
            runAt = OutsideQuietHours(runAt, sending.QuietFromHour, sending.QuietUntilHour);
        if (runAt > now) return runAt;
        var sent = await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AutomationExecution
            WHERE ActionType = 'SEND_MESSAGE' AND Status = 'DONE' AND ExecutedAt >= @from;
            """, new { from = now.AddHours(-1) });
        return sent >= sending.MaxMessagesPerHour ? now.AddMinutes(15) : runAt;
    }

    private static string FactJson(AutomationTrigger trigger, AutomationFact f) => JsonSerializer.Serialize(new
    {
        f.TriggerCode, f.EventKey, f.EntityType, f.EntityId, f.LegalEntityId, f.ProjectId, f.CustomerId, f.OwnerUserId, f.LeadId, f.OccurredAt, f.ChainDepth,
        f.SourceCorrelation, Fields = AutomationValues.ForJson(trigger, f.Fields),
    });

    private static AutomationFact FactFromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        long? L(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
        var fields = r.GetProperty("Fields").EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
        return new AutomationFact(r.GetProperty("TriggerCode").GetString()!, r.GetProperty("EventKey").GetString()!, r.GetProperty("EntityType").GetString()!,
            r.GetProperty("EntityId").GetInt64(), r.GetProperty("LegalEntityId").GetInt64(), L("ProjectId"), L("CustomerId"), L("OwnerUserId"), L("LeadId"),
            fields, r.GetProperty("OccurredAt").GetDateTime(), r.GetProperty("ChainDepth").GetInt32(),
            r.TryGetProperty("SourceCorrelation", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null);
    }

    private async Task<long?> RecordAsync(ActiveRule rule, AutomationFact fact, string target, short actionNo, string actionType, string status, string? reason,
        DateTime runAt, string factJson)
    {
        try
        {
            return await ScalarAsync<long>($"""
                INSERT core.AutomationExecution (TenantId, RuleId, VersionId, LegalEntityId, TriggerCode, EventKey, TargetKey, ActionNo, ActionType, Status, Reason,
                    RunAt, ExecutedAt, EntityType, EntityId, ChainDepth, FactJson)
                OUTPUT inserted.Id
                VALUES (CAST({SqlCompat.SessionContext("TenantId")} AS bigint), @RuleId, @VersionId, @LegalEntityId, @TriggerCode, @EventKey, @target, @actionNo, @actionType,
                    @status, @reason, @runAt, CASE WHEN @status = 'PENDING' THEN NULL ELSE SYSUTCDATETIME() END, @EntityType, @EntityId, @ChainDepth, @factJson);
                """, new { rule.RuleId, rule.VersionId, fact.LegalEntityId, fact.TriggerCode, fact.EventKey, target, actionNo, actionType, status,
                    reason = Cut(reason, 500), runAt, fact.EntityType, fact.EntityId, ChainDepth = (short)fact.ChainDepth, factJson });
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { return null; }   // another run took it
    }

    private async Task RunDueAsync(DateTime now, Counter c, CancellationToken ct)
    {
        var due = (await QueryAsync<(long Id, long RuleId, long VersionId, short ActionNo, string FactJson)>("""
            SELECT TOP (200) Id, RuleId, VersionId, ActionNo, FactJson FROM core.AutomationExecution
            WHERE Status = 'PENDING' AND RunAt <= @now ORDER BY RunAt, Id;
            """, new { now })).ToList();
        foreach (var row in due)
        {
            ct.ThrowIfCancellationRequested();
            var rule = await FirstAsync<ActiveRule>("""
                SELECT r.Id AS RuleId, v.Id AS VersionId, r.LegalEntityId, r.ProjectId, v.TriggerCode, v.TriggerOffset, v.ConditionJson, v.ActionsJson, v.MaxPerHour,
                       v.ActivatedAt
                FROM core.AutomationRule r JOIN core.AutomationRuleVersion v ON v.Id = @VersionId
                WHERE r.Id = @RuleId AND r.IsDeleted = 0 AND r.Status = 'ACTIVE' AND r.ActiveVersionId = v.Id;
                """, new { row.RuleId, row.VersionId });
            if (rule is null)
            {
                await FinishAsync(row.Id, "CANCELLED", "Quy tắc đã tạm dừng hoặc có phiên bản mới.", null, claimFromPending: true);
                c.Skipped++;
                continue;
            }
            if (catalog.Find(rule.TriggerCode) is not { } hit)
            {
                await FinishAsync(row.Id, "FAILED", "Sự kiện không còn trong danh mục.", null, claimFromPending: true);
                c.Failed++;
                continue;
            }
            var original = FactFromJson(row.FactJson);
            AutomationFact? current;
            try { current = await hit.Source.ReloadAsync(original, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Automation reload failed for execution {Id}", row.Id);
                continue;   // retried on the next pass
            }
            if (current is null)
            {
                await FinishAsync(row.Id, "SKIPPED_CONDITION", "Bản ghi không còn thoả sự kiện khi đến giờ chạy.", null, claimFromPending: true);
                c.Skipped++;
                continue;
            }
            using var doc = JsonDocument.Parse(rule.ConditionJson);
            if (!AutomationConditions.Evaluate(AutomationConditions.Parse(doc.RootElement.Clone(), hit.Trigger), current.Fields, hit.Trigger))
            {
                await FinishAsync(row.Id, "SKIPPED_CONDITION", "Điều kiện không còn đúng khi đến giờ chạy.", null, claimFromPending: true);
                c.Skipped++;
                continue;
            }
            var actions = AutomationActions.FromJson(rule.ActionsJson);
            if (row.ActionNo < 1 || row.ActionNo > actions.Count)
            {
                await FinishAsync(row.Id, "FAILED", "Hành động không còn trong phiên bản.", null, claimFromPending: true);
                c.Failed++;
                continue;
            }
            var action = actions[row.ActionNo - 1];
            if (action.Type == AutomationActionTypes.SendMessage && await SendSlotAsync(now, action, now) is var slot && slot > now)
            {
                await ExecAsync("UPDATE core.AutomationExecution SET RunAt = @at, UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id AND Status = 'PENDING';",
                    new { row.Id, at = slot });
                continue;
            }
            await ExecuteAsync(row.Id, rule, hit.Trigger, action, current with { ChainDepth = original.ChainDepth, SourceCorrelation = original.SourceCorrelation },
                c, ct);
        }
    }

    /// <summary>Sets the final outcome. With <paramref name="claimFromPending"/> only a row still PENDING is changed (several API instances).</summary>
    private Task<int> FinishAsync(long id, string status, string? reason, string? resultRef, bool claimFromPending) =>
        ExecAsync($"""
            UPDATE core.AutomationExecution SET Status = @status, Reason = @reason, ResultRef = @resultRef, ExecutedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @id {(claimFromPending ? "AND Status = 'PENDING'" : "")};
            """, new { id, status, reason = Cut(reason, 500), resultRef = Cut(resultRef, 100) });

    private async Task ExecuteAsync(long rowId, ActiveRule rule, AutomationTrigger trigger, AutomationAction action, AutomationFact fact, Counter c,
        CancellationToken ct)
    {
        // Claim first (at most once): only the instance that moves the row out of PENDING runs the action.
        if (await FinishAsync(rowId, "DONE", "Đang thực hiện…", null, claimFromPending: true) == 0) return;
        string status, reason;
        string? resultRef = null;
        try
        {
            var current = ctx.Current;
            var scopeContext = new DataContext
            {
                TenantId = current.TenantId, IsSystem = current.IsSystem, LegalEntityIds = current.LegalEntityIds,
                CorrelationId = $"{CorrelationPrefix}{rule.RuleId}:{fact.ChainDepth + 1}",
            };
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(scopeContext);
            (status, reason, resultRef) = action.Type switch
            {
                AutomationActionTypes.SendMessage => await SendMessageAsync(scope.ServiceProvider, rowId, trigger, action, fact, ct),
                AutomationActionTypes.Notify => await NotifyAsync(scope.ServiceProvider, trigger, action, fact, ct),
                AutomationActionTypes.CreateTask => await CreateTaskAsync(scope.ServiceProvider, trigger, action, fact, ct),
                AutomationActionTypes.SetField => await SetFieldAsync(scope.ServiceProvider, trigger, action, fact, ct),
                _ => ("FAILED", "Hành động không có trong danh mục.", null),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Automation action {Type} failed (execution {Id})", action.Type, rowId);
            (status, reason) = ("FAILED", ex is AppException app ? app.Message : ex.GetType().Name);
        }
        await FinishAsync(rowId, status, reason, resultRef, claimFromPending: false);
        if (status == "DONE") c.Executed++;
        else if (status == "FAILED") c.Failed++;
        else c.Skipped++;
    }

    private static readonly string[] ConsentReasons = ["CRM_CONSENT_REQUIRED", "RULE_NOT_CONFIGURED", "MARKETING_CONSENT_NOT_CONFIGURED"];

    private async Task<(string, string, string?)> SendMessageAsync(IServiceProvider sp, long rowId, AutomationTrigger trigger, AutomationAction a,
        AutomationFact fact, CancellationToken ct)
    {
        if (fact.CustomerId is not { } customerId) return ("FAILED", "Bản ghi không có khách hàng.", null);
        var channel = sp.GetService<IAutomationCustomerChannel>();
        if (channel is null) return ("FAILED", "Phân hệ CRM chưa được cài trên máy chủ.", null);
        var recipient = await channel.PrepareAsync(customerId, fact.LegalEntityId, a.Purpose == "MARKETING", clock.BusinessToday, ct);
        if (recipient.SkipReason is { } skip)
            return (ConsentReasons.Contains(skip) ? "SKIPPED_CONSENT" : "FAILED", skip, null);
        var text = a.SmsText is null ? null : AutomationActions.Render(a.SmsText, trigger, fact.Fields, recipient.CustomerName);
        var data = a.Channel == MessageChannels.Zalo ? AutomationActions.TemplateData(trigger, fact.Fields, recipient.CustomerName) : null;
        MessageResult result;
        try
        {
            result = await sp.GetRequiredService<IMessageGateway>().SendAsync(new OutboundMessage(a.Channel!, recipient.Phone!, text, a.TemplateId, data,
                "core.AutomationExecution", rowId), ct);
        }
        catch (ValidationException) { result = new MessageResult(false, null, "INVALID_PHONE_OR_TEXT"); }
        return result.Sent ? ("DONE", $"Đã gửi {a.Channel}.", result.ProviderMessageId) : ("FAILED", result.Error ?? "Gửi không thành công.", null);
    }

    private async Task<(string, string, string?)> NotifyAsync(IServiceProvider sp, AutomationTrigger trigger, AutomationAction a, AutomationFact fact,
        CancellationToken ct)
    {
        var candidates = new List<long>();
        switch (a.Recipient)
        {
            case "OWNER" when fact.OwnerUserId is { } owner: candidates.Add(owner); break;
            case "OWNER_MANAGER" when fact.OwnerUserId is { } owner:
                if (await sp.GetRequiredService<IOrgReportingLines>().DirectManagerOfAsync(owner, ct) is { } manager) candidates.Add(manager);
                break;
            case "USER" when a.UserId is { } user: candidates.Add(user); break;
            case "ROLE" when a.RoleCode is { } role:
                var session = sp.GetRequiredService<IDbSession>();
                candidates.AddRange(await session.Connection.QueryAsync<long>("""
                    SELECT DISTINCT a.UserId FROM core.RoleAssignment a JOIN core.Role r ON r.Id = a.RoleId AND r.IsDeleted = 0
                    WHERE r.RoleCode = @role AND a.IsDeleted = 0 AND a.Status = 'ACTIVE' AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today)
                      AND (a.ValidTo IS NULL OR a.ValidTo >= @today) AND (a.ScopeLegalEntityId IS NULL OR a.ScopeLegalEntityId = @le);
                    """, new { role, today = clock.BusinessToday, le = fact.LegalEntityId }, session.Transaction));
                break;
        }
        var users = sp.GetRequiredService<IUserDirectory>();
        var recipients = candidates.Count == 0 ? [] : (await users.GetUsersAsync(candidates.Distinct().ToList(), ct))
            .Where(u => u.IsActive && u.UserType == "INTERNAL").Select(u => u.Id).ToList();
        if (recipients.Count == 0) return ("FAILED", "Không tìm thấy người nhận đang hoạt động.", null);
        var title = AutomationActions.Render(a.Title!, trigger, fact.Fields);
        var body = a.Body is null ? null : AutomationActions.Render(a.Body, trigger, fact.Fields);
        await sp.GetRequiredService<INotificationSink>().NotifyAsync(recipients, "AUTOMATION", title, body, fact.EntityType, fact.EntityId, ct);
        return ("DONE", $"Đã báo {recipients.Count} người.", string.Join(',', recipients.Take(10)));
    }

    private async Task<(string, string, string?)> CreateTaskAsync(IServiceProvider sp, AutomationTrigger trigger, AutomationAction a, AutomationFact fact,
        CancellationToken ct)
    {
        var owner = a.Recipient == "USER" ? a.UserId : fact.OwnerUserId;
        if (owner is not { } ownerId) return ("FAILED", "Bản ghi chưa có người phụ trách.", null);
        var user = (await sp.GetRequiredService<IUserDirectory>().GetUsersAsync([ownerId], ct)).FirstOrDefault();
        if (user is not { IsActive: true, UserType: "INTERNAL" }) return ("FAILED", "Người làm không còn hoạt động.", null);
        var writer = sp.GetService<IAutomationTaskWriter>();
        if (writer is null) return ("FAILED", "Phân hệ CRM chưa được cài trên máy chủ.", null);
        var id = await writer.CreateFollowUpAsync(new AutomationTaskRequest(fact.LegalEntityId, fact.LeadId, fact.CustomerId, ownerId,
            AutomationActions.Render(a.Subject!, trigger, fact.Fields), a.Content is null ? null : AutomationActions.Render(a.Content, trigger, fact.Fields),
            clock.UtcNow.AddHours(a.DueInHours ?? 24)), ct);
        return id is { } activityId ? ("DONE", "Đã tạo việc cần làm.", $"crm.Activity:{activityId}") : ("FAILED", "Không có lead / khách hàng để gắn việc.", null);
    }

    private static async Task<(string, string, string?)> SetFieldAsync(IServiceProvider sp, AutomationTrigger trigger, AutomationAction a, AutomationFact fact,
        CancellationToken ct)
    {
        if (a.Field is null || !AutomationSettableFields.All.Contains(a.Field)) return ("FAILED", "Trường không có trong danh sách cho phép.", null);
        var leadId = fact.LeadId ?? (fact.EntityType == "crm.Lead" ? fact.EntityId : null);
        if (leadId is not { } lead) return ("FAILED", "Bản ghi không gắn với lead.", null);
        var writer = sp.GetService<IAutomationFieldWriter>();
        if (writer is null) return ("FAILED", "Phân hệ CRM chưa được cài trên máy chủ.", null);
        var value = a.Field == AutomationSettableFields.SystemNote ? AutomationActions.Render(a.Value!, trigger, fact.Fields) : a.Value!;
        var result = await writer.SetAsync(new AutomationFieldWrite(fact.LegalEntityId, lead, fact.OwnerUserId, a.Field, value), ct);
        return result is null ? ("FAILED", "Lead không còn hoặc không thuộc pháp nhân.", null) : ("DONE", $"Đã đặt {a.Field}.", result);
    }

    private static string? Cut(string? s, int n) => s is null ? null : s.Length > n ? s[..n] : s;
}

/// <summary>
/// Runs <see cref="AutomationEngine"/> for every active tenant that has active rules. Hosted by the API (ADR-066 pattern): the personal-data keys,
/// the SMS / Zalo settings and the business modules are there. Each tenant runs in a scope fixed to it with all of its legal entities visible.
/// </summary>
public sealed class AutomationRuleJob(IDbSession db, IServiceScopeFactory scopes)
{
    public async Task<AutomationEngineSummary> RunAsync(long? onlyTenantId, CancellationToken ct)
    {
        var tenants = (await db.Connection.QueryAsync<long>("SELECT Id FROM core.Tenant WHERE Status = 'ACTIVE' AND (@onlyTenantId IS NULL OR Id = @onlyTenantId);",
            new { onlyTenantId }, db.Transaction)).ToList();
        var total = AutomationEngineSummary.Zero;
        foreach (var tenant in tenants)
        {
            ct.ThrowIfCancellationRequested();
            var les = await SystemScopes.ForTenantAsync(scopes, tenant, "automation-rules", async sp =>
            {
                // Tenant-level tables only: the rule itself is legal-entity scoped and invisible until the legal entities are in the context.
                var s = sp.GetRequiredService<IDbSession>();
                var hasRules = await s.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AutomationRuleVersion WHERE Status = 'ACTIVE' AND IsDeleted = 0;",
                    transaction: s.Transaction) > 0
                    || await s.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AutomationExecution WHERE Status = 'PENDING';", transaction: s.Transaction) > 0;
                return hasRules ? (await s.Connection.QueryAsync<long>("SELECT Id FROM core.LegalEntity ORDER BY Id;", transaction: s.Transaction)).ToList() : [];
            });
            if (les.Count == 0) continue;
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>()
                .Set(new DataContext { TenantId = tenant, IsSystem = true, LegalEntityIds = les.Distinct().Order().ToList(), CorrelationId = "automation-rules" });
            total += await scope.ServiceProvider.GetRequiredService<AutomationEngine>().RunAsync(ct);
        }
        return total;
    }
}

/// <summary>Every minute (Automation:Enabled=false turns it off, e.g. in tests). Errors are logged, never thrown out of the host.</summary>
public sealed class AutomationRuleHostedService(IServiceScopeFactory scopes, ILogger<AutomationRuleHostedService> logger)
    : Microsoft.Extensions.Hosting.BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(null, "automation-rules"));
                var s = await scope.ServiceProvider.GetRequiredService<AutomationRuleJob>().RunAsync(null, stoppingToken);
                if (s.Facts > 0 || s.Executed > 0) logger.LogInformation("Automation rules: {Summary}", s);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "Automation rule run failed"); }
        }
    }
}

public static class AutomationRuleServiceCollectionExtensions
{
    /// <summary>API host: rule administration, the engine and (when enabled) its scheduler. Trigger sources come from the modules.</summary>
    public static IServiceCollection AddLandBaseAutomationRules(this IServiceCollection services, bool schedulerEnabled)
    {
        services.AddScoped<AutomationCatalog>();
        services.AddScoped<AutomationRuleService>();
        services.AddScoped<AutomationSendingSettingsService>();
        services.AddScoped<AutomationEngine>();
        services.AddScoped<AutomationRuleJob>();
        if (schedulerEnabled) services.AddHostedService<AutomationRuleHostedService>();
        return services;
    }
}
