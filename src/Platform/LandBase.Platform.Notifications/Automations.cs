using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Notifications;

public sealed record AutomationView(string Code, bool IsEnabled, string Channel, int DaysBefore, int SendHour, string? SmsText, string? TemplateId,
    DateOnly? LastRunDate, long SentTotal, long FailedTotal);
public sealed record SaveAutomationRequest(bool? IsEnabled, string? Channel, int? DaysBefore, int? SendHour, string? SmsText, string? TemplateId);

/// <summary>
/// Automated customer messages (ADR-066): birthday greetings, payment-due and handover-appointment reminders by SMS / Zalo OA. Off until a
/// person with core.messaging.manage turns one on; the Worker runs enabled ones once a day at the chosen hour (Vietnam time).
/// </summary>
public sealed class MessageAutomationService(IDbSession db, IPermissionChecker permissions, IDataContextAccessor ctx, IAuditLog audit, IClock clock,
    IEnumerable<IMessageAutomationRunner> runners) : RepositoryBase(db)
{
    private static string OneOf(string value, string field, IReadOnlyList<string> allowed)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        return allowed.Contains(v) ? v : throw ValidationException.For(field, $"Một trong: {string.Join(", ", allowed)}.");
    }

    public static int DefaultDays(string code) => code == AutomationCodes.Birthday ? 0 : code == AutomationCodes.PaymentDue ? 3 : 1;

    public async Task<IReadOnlyList<AutomationView>> ListAsync(CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.MessagingManage);
        var rows = (await QueryAsync<AutomationView>("""
            SELECT a.Code, a.IsEnabled, a.Channel, CAST(a.DaysBefore AS int) AS DaysBefore, CAST(a.SendHour AS int) AS SendHour, a.SmsText, a.TemplateId, a.LastRunDate,
                   (SELECT COUNT_BIG(*) FROM core.MessageAutomationSent s WHERE s.Code = a.Code AND s.Status = 'SENT') AS SentTotal,
                   (SELECT COUNT_BIG(*) FROM core.MessageAutomationSent s WHERE s.Code = a.Code AND s.Status = 'FAILED') AS FailedTotal
            FROM core.MessageAutomation a;
            """)).ToDictionary(r => r.Code);
        return AutomationCodes.All.Select(c => rows.GetValueOrDefault(c)
            ?? new AutomationView(c, false, MessageChannels.Sms, DefaultDays(c), 9, null, null, null, 0, 0)).ToList();
    }

    public async Task<AutomationView> SaveAsync(string code, SaveAutomationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.MessagingManage);
        code = OneOf(code, "code", AutomationCodes.All);
        var channel = OneOf(r.Channel ?? MessageChannels.Sms, "channel", [MessageChannels.Sms, MessageChannels.Zalo]);
        var days = r.DaysBefore ?? DefaultDays(code);
        if (days is < 0 or > 60) throw ValidationException.For("daysBefore", "Từ 0 đến 60 ngày.");
        var hour = r.SendHour ?? 9;
        if (hour is < 7 or > 20) throw ValidationException.For("sendHour", "Chỉ gửi trong khung 7 – 20 giờ.");
        var text = string.IsNullOrWhiteSpace(r.SmsText) ? null : r.SmsText.Trim();
        var template = string.IsNullOrWhiteSpace(r.TemplateId) ? null : r.TemplateId.Trim();
        if (text is { Length: > 1000 }) throw ValidationException.For("smsText", "Tối đa 1000 ký tự.");
        if (template is { Length: > 100 }) throw ValidationException.For("templateId", "Tối đa 100 ký tự.");
        var enabled = r.IsEnabled ?? false;
        if (enabled && channel == MessageChannels.Sms && text is null) throw ValidationException.For("smsText", "Nhập nội dung SMS (đúng mẫu brandname đã đăng ký).");
        if (enabled && channel == MessageChannels.Zalo && template is null) throw ValidationException.For("templateId", "Nhập mã mẫu ZNS đã được Zalo duyệt.");
        var before = (await ListAsync(ct)).First(a => a.Code == code);
        await ExecAsync("""
            MERGE core.MessageAutomation WITH (HOLDLOCK) AS t
            USING (SELECT @TenantId AS TenantId, @code AS Code) AS s ON t.TenantId = s.TenantId AND t.Code = s.Code
            WHEN MATCHED THEN UPDATE SET IsEnabled = @enabled, Channel = @channel, DaysBefore = @days, SendHour = @hour, SmsText = @text, TemplateId = @template,
                UpdatedByUser = @UserId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHEN NOT MATCHED THEN INSERT (TenantId, Code, IsEnabled, Channel, DaysBefore, SendHour, SmsText, TemplateId, UpdatedByUser, CreatedBy)
                VALUES (@TenantId, @code, @enabled, @channel, @days, @hour, @text, @template, @UserId, @UserId);
            """, new { ctx.Current.TenantId, ctx.Current.UserId, code, enabled, channel, days, hour, text, template });
        var after = (await ListAsync(ct)).First(a => a.Code == code);
        await audit.WriteAsync("AUTOMATION_SAVE", "core.MessageAutomation", null, before, after, ct: ct);
        return after;
    }

    /// <summary>A person runs one automation now (it still sends each target at most once). Returns what happened.</summary>
    public async Task<AutomationRunResult> RunNowAsync(string code, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.MessagingManage);
        code = OneOf(code, "code", AutomationCodes.All);
        var a = (await ListAsync(ct)).First(x => x.Code == code);
        if (!a.IsEnabled) throw new BusinessRuleException("AUTOMATION_DISABLED", "Bật tự động hóa này trước khi chạy.");
        var runner = runners.FirstOrDefault(x => x.Code == code)
            ?? throw new BusinessRuleException("AUTOMATION_NOT_AVAILABLE", "Phân hệ xử lý tự động hóa này chưa được cài trên máy chủ.");
        var result = await runner.RunAsync(new AutomationSettings(code, a.Channel, a.DaysBefore, a.SmsText, a.TemplateId, clock.BusinessToday.AddDays(a.DaysBefore)), ct);
        await audit.WriteAsync("AUTOMATION_RUN", "core.MessageAutomation", null, after: new { code, result.Sent, result.Failed, result.Skipped }, ct: ct);
        return result;
    }
}

public sealed class AutomationSender(IDbSession db, IMessageGateway gateway) : RepositoryBase(db), IAutomationSender
{
    public async Task<AutomationOutcome> SendAsync(AutomationSettings s, string targetKey, string? phone, IReadOnlyDictionary<string, string> data,
        string sourceType, long sourceId, string? skipReason = null, CancellationToken ct = default)
    {
        var status = skipReason is not null || phone is null ? "SKIPPED" : "SENT";
        var reason = skipReason ?? (phone is null ? "NO_PHONE" : null);
        try
        {
            await ExecAsync($"""
                INSERT core.MessageAutomationSent (TenantId, Code, TargetKey, Status, Reason)
                SELECT CAST({SqlCompat.SessionContext("TenantId")} AS bigint), @Code, @targetKey, @status, @reason;
                """, new { s.Code, targetKey, status, reason });
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { return AutomationOutcome.AlreadyDone; }
        if (status == "SKIPPED") return AutomationOutcome.Skipped;
        var text = s.Channel == MessageChannels.Sms ? data.Aggregate(s.SmsText ?? "", (t, kv) => t.Replace("{" + kv.Key + "}", kv.Value)) : null;
        MessageResult result;
        try
        {
            result = await gateway.SendAsync(new OutboundMessage(s.Channel, phone!, text, s.TemplateId, s.Channel == MessageChannels.Zalo ? data : null,
                sourceType, sourceId), ct);
        }
        catch (ValidationException) { result = new MessageResult(false, null, "INVALID_PHONE_OR_TEXT"); }
        if (result.Sent) return AutomationOutcome.Sent;
        await ExecAsync("UPDATE core.MessageAutomationSent SET Status = 'FAILED', Reason = LEFT(@err, 100) WHERE Code = @Code AND TargetKey = @targetKey;",
            new { s.Code, targetKey, err = result.Error ?? "FAILED" });
        return AutomationOutcome.Failed;
    }

    public static AutomationRunResult Tally(IEnumerable<AutomationOutcome> outcomes)
    {
        var list = outcomes.ToList();
        return new(list.Count(o => o == AutomationOutcome.Sent), list.Count(o => o == AutomationOutcome.Failed), list.Count(o => o == AutomationOutcome.Skipped));
    }
}

/// <summary>
/// Runs each enabled automation once a day at or after its hour (Vietnam time). Hosted by the API, where the personal-data keys and the SMS / Zalo
/// settings already are (the Worker has neither). Tenants come from core.Tenant (no RLS); each tenant runs in its own system scope with all its legal entities in context (RLS), and the
/// LastRunDate claim (an UPDATE that only one instance wins) keeps it to one run a day across API instances.
/// </summary>
public sealed class MessageAutomationJob(IDbSession db, IServiceScopeFactory scopes, IClock clock)
{
    public async Task<string> RunAsync(CancellationToken ct)
    {
        var today = clock.BusinessToday;
        var hour = clock.UtcNow.AddHours(7).Hour;
        var tenants = (await db.Connection.QueryAsync<long>("SELECT Id FROM core.Tenant WHERE Status = 'ACTIVE';", transaction: db.Transaction)).ToList();
        int runs = 0, sent = 0, failed = 0, skipped = 0;
        foreach (var tenant in tenants)
        {
            ct.ThrowIfCancellationRequested();
            var results = await SystemScopes.ForTenantAllLegalEntitiesAsync(scopes, tenant, $"automation:{today:yyyyMMdd}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                var due = (await session.Connection.QueryAsync<(long Id, string Code, string Channel, short DaysBefore, string? SmsText, string? TemplateId)>("""
                    SELECT Id, Code, Channel, DaysBefore, SmsText, TemplateId FROM core.MessageAutomation
                    WHERE IsEnabled = 1 AND SendHour <= @hour AND (LastRunDate IS NULL OR LastRunDate < @today);
                    """, new { hour, today }, session.Transaction)).ToList();
                var list = new List<AutomationRunResult>();
                foreach (var a in due)
                {
                    var claimed = await session.Connection.ExecuteAsync(
                        "UPDATE core.MessageAutomation SET LastRunDate = @today WHERE Id = @Id AND IsEnabled = 1 AND (LastRunDate IS NULL OR LastRunDate < @today);",
                        new { a.Id, today }, session.Transaction);
                    var runner = sp.GetServices<IMessageAutomationRunner>().FirstOrDefault(x => x.Code == a.Code);
                    if (claimed == 0 || runner is null) continue;
                    list.Add(await runner.RunAsync(new AutomationSettings(a.Code, a.Channel, a.DaysBefore, a.SmsText, a.TemplateId, today.AddDays(a.DaysBefore)), ct));
                }
                return list;
            });
            foreach (var r in results) { runs++; sent += r.Sent; failed += r.Failed; skipped += r.Skipped; }
        }
        return $"runs={runs} sent={sent} failed={failed} skipped={skipped}";
    }
}

/// <summary>Ticks every 10 minutes (Automation:Enabled=false turns it off, e.g. in tests). Errors are logged, never thrown out of the host.</summary>
public sealed class MessageAutomationHostedService(IServiceScopeFactory scopes, Microsoft.Extensions.Logging.ILogger<MessageAutomationHostedService> logger)
    : Microsoft.Extensions.Hosting.BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(null, "automation"));
                var summary = await scope.ServiceProvider.GetRequiredService<MessageAutomationJob>().RunAsync(stoppingToken);
                logger.LogInformation("Message automation: {Summary}", summary);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "Message automation run failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

public static class AutomationServiceCollectionExtensions
{
    /// <summary>API and Worker: settings service and the shared sender (runners come from the modules).</summary>
    public static IServiceCollection AddLandBaseMessageAutomation(this IServiceCollection services)
    {
        services.AddScoped<IAutomationSender, AutomationSender>();
        services.AddScoped<MessageAutomationService>();
        return services;
    }

    /// <summary>API host: the daily scheduler (see <see cref="MessageAutomationJob"/>).</summary>
    public static IServiceCollection AddMessageAutomationScheduler(this IServiceCollection services, bool enabled)
    {
        services.AddScoped<MessageAutomationJob>();
        if (enabled) services.AddHostedService<MessageAutomationHostedService>();
        return services;
    }
}
