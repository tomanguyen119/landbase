using System.Globalization;
using System.Text.Json;
using Dapper;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LandBase.Modules.Reporting;

public sealed record ReportScheduleRequest(string? Frequency, int? DayOfWeek, int? DayOfMonth, int? SendHour, string? Format,
    IReadOnlyList<long>? RecipientUserIds, bool? IsEnabled);
public sealed record ScheduleRecipientDto(long UserId, string? FullName);
public sealed record ReportScheduleDto(long Id, long SavedReportId, string Frequency, int? DayOfWeek, int? DayOfMonth, int SendHour, string Format,
    IReadOnlyList<ScheduleRecipientDto> Recipients, bool IsEnabled, DateTime NextRunAt, DateTime? LastRunAt);
public sealed record ReportDeliveryDto(long Id, DateTime RunAt, bool IsManual, long RecipientUserId, string? RecipientName, string Status, string? Reason,
    string Format, int? RowCount, DateTime CreatedAt);
public sealed record ReportScheduleViewDto(ReportScheduleDto? Schedule, IReadOnlyList<ReportDeliveryDto> Deliveries);
public sealed record DeliveryRunResult(int Sent, int Skipped, int NotSent, int Failed);

/// <summary>Delivery outcomes and reasons recorded in rpt.ReportDelivery (ADR-078).</summary>
public static class DeliveryStatus
{
    public const string Sent = "SENT", Skipped = "SKIPPED", NotSent = "NOT_SENT", Failed = "FAILED";
}

/// <summary>
/// Scheduled delivery of a saved report (ADR-078). Only the report's owner sets the schedule, and needs rpt.report.manage and rpt.report.export.
/// Recipients are active internal users of the tenant; each receives the report computed with THEIR OWN permissions and data scope
/// (see <see cref="ReportDeliverer"/>). Schedule times are Vietnam time; NextRunAt is stored in UTC.
/// </summary>
public sealed class ReportScheduleService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, StudioService studio, IUserDirectory users,
    IAuditLog audit, IClock clock, ReportDeliverer deliverer) : RepositoryBase(db)
{
    public const int MaxRecipients = 50;
    private static readonly string[] Frequencies = ["DAILY", "WEEKLY", "MONTHLY"], Formats = ["CSV", "XLSX"];

    internal sealed record ScheduleRow(long Id, long SavedReportId, string Frequency, short? DayOfWeek, short? DayOfMonth, short SendHour, string Format,
        string RecipientsJson, bool IsEnabled, DateTime NextRunAt, DateTime? LastRunAt)
    {
        public IReadOnlyList<long> Recipients => JsonSerializer.Deserialize<List<long>>(RecipientsJson) ?? [];
    }

    private const string Columns = "Id, SavedReportId, Frequency, DayOfWeek, DayOfMonth, SendHour, Format, RecipientsJson, IsEnabled, NextRunAt, LastRunAt";

    public async Task<ReportScheduleViewDto> GetAsync(long reportId, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        await studio.LoadOwnAsync(reportId);
        var s = await LoadAsync(reportId);
        var deliveries = (await QueryAsync<(long Id, DateTime RunAt, bool IsManual, long RecipientUserId, string Status, string? Reason, string Format,
            int? RowCount, DateTime CreatedAt)>("""
            SELECT TOP (100) Id, RunAt, IsManual, RecipientUserId, Status, Reason, Format, [RowCount], CreatedAt
            FROM rpt.ReportDelivery WHERE SavedReportId = @reportId ORDER BY Id DESC;
            """, new { reportId })).ToList();
        var names = await NamesAsync([.. deliveries.Select(d => d.RecipientUserId), .. s?.Recipients ?? []], ct);
        return new ReportScheduleViewDto(s is null ? null : Dto(s, names),
            deliveries.Select(d => new ReportDeliveryDto(d.Id, d.RunAt, d.IsManual, d.RecipientUserId, names.GetValueOrDefault(d.RecipientUserId), d.Status,
                d.Reason, d.Format, d.RowCount, d.CreatedAt)).ToList());
    }

    public async Task<ReportScheduleViewDto> SaveAsync(long reportId, ReportScheduleRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        permissions.Ensure(ReportingPermissions.ReportExport);
        var report = await studio.LoadOwnAsync(reportId);
        var frequency = Input.OneOf(r.Frequency, "frequency", Frequencies);
        var format = Input.OneOf(r.Format ?? "XLSX", "format", Formats);
        var hour = r.SendHour ?? 7;
        if (hour is < 0 or > 23) throw ValidationException.For("sendHour", "Giờ gửi từ 0 đến 23 (giờ Việt Nam).");
        short? dow = null, dom = null;
        if (frequency == "WEEKLY")
            dow = r.DayOfWeek is >= 1 and <= 7 ? (short)r.DayOfWeek.Value : throw ValidationException.For("dayOfWeek", "Thứ trong tuần 1 (thứ Hai) – 7 (Chủ nhật).");
        if (frequency == "MONTHLY")
            dom = r.DayOfMonth is >= 1 and <= 28 ? (short)r.DayOfMonth.Value : throw ValidationException.For("dayOfMonth", "Ngày trong tháng 1 – 28.");
        var ids = (r.RecipientUserIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaxRecipients) throw ValidationException.For("recipientUserIds", $"Chọn 1 – {MaxRecipients} người nhận.");
        var found = (await users.GetUsersAsync(ids, ct)).ToDictionary(u => u.Id);
        foreach (var (id, i) in ids.Select((id, i) => (id, i)))
            if (!found.TryGetValue(id, out var u) || u.UserType != "INTERNAL" || !u.IsActive)
                throw ValidationException.For($"recipientUserIds[{i}]", "Người nhận phải là người dùng nội bộ đang hoạt động.");
        var enabled = r.IsEnabled ?? true;
        var next = NextRun(frequency, dow, dom, hour, clock.UtcNow);
        var json = JsonSerializer.Serialize(ids);
        var before = await LoadAsync(reportId);
        await Db.InTransactionAsync(async () =>
        {
            if (before is null)
                await ExecAsync("""
                    INSERT INTO rpt.ReportSchedule (TenantId, SavedReportId, OwnerUserId, Frequency, DayOfWeek, DayOfMonth, SendHour, Format, RecipientsJson,
                        IsEnabled, NextRunAt, CreatedBy)
                    VALUES (@TenantId, @reportId, @UserId, @frequency, @dow, @dom, @hour, @format, @json, @enabled, @next, @UserId);
                    """, new { me.TenantId, reportId, me.UserId, frequency, dow, dom, hour, format, json, enabled, next });
            else
                await ExecAsync("""
                    UPDATE rpt.ReportSchedule SET Frequency = @frequency, DayOfWeek = @dow, DayOfMonth = @dom, SendHour = @hour, Format = @format,
                        RecipientsJson = @json, IsEnabled = @enabled, NextRunAt = @next, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @Id AND IsDeleted = 0;
                    """, new { before.Id, frequency, dow, dom, hour, format, json, enabled, next, me.UserId });
            await audit.WriteAsync("SCHEDULE_SAVE", StudioService.Entity, reportId, before: before,
                after: new { frequency, dayOfWeek = dow, dayOfMonth = dom, sendHour = hour, format, recipients = ids, enabled, nextRunAt = next, report.ReportName },
                ct: ct);
        }, ct: ct);
        return await GetAsync(reportId, ct);
    }

    public async Task DeleteAsync(long reportId, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        await studio.LoadOwnAsync(reportId);
        var s = await LoadAsync(reportId) ?? throw new NotFoundException("Lịch gửi báo cáo", reportId);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("UPDATE rpt.ReportSchedule SET IsDeleted = 1, IsEnabled = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @Id;",
                new { s.Id, me.UserId });
            await audit.WriteAsync("SCHEDULE_DELETE", StudioService.Entity, reportId, before: s, ct: ct);
        }, ct: ct);
    }

    /// <summary>The owner sends the report now to the schedule's recipients (same per-recipient rules, logged as manual).</summary>
    public async Task<DeliveryRunResult> RunNowAsync(long reportId, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        permissions.Ensure(ReportingPermissions.ReportExport);
        var report = await studio.LoadOwnAsync(reportId);
        var s = await LoadAsync(reportId) ?? throw new BusinessRuleException("RPT_SCHEDULE_REQUIRED", "Đặt lịch gửi (người nhận, định dạng) trước khi gửi ngay.");
        var result = await deliverer.DeliverAsync(me.TenantId, s, report.DatasetCode, clock.UtcNow, manual: true, ct);
        await Db.InTransactionAsync(() => audit.WriteAsync("SCHEDULE_RUN", StudioService.Entity, reportId, after: result, ct: ct), ct: ct);
        return result;
    }

    /// <summary>
    /// The first slot strictly after <paramref name="afterUtc"/> at <paramref name="hour"/>:00 Vietnam time (UTC+7, no daylight saving) on a
    /// matching day: every day, the ISO day of week (1 = Monday) or the day of month (1 – 28). Returned in UTC.
    /// </summary>
    public static DateTime NextRun(string frequency, int? dayOfWeek, int? dayOfMonth, int hour, DateTime afterUtc)
    {
        var local = afterUtc.AddHours(7);
        for (var day = local.Date; ; day = day.AddDays(1))
        {
            var slot = day.AddHours(hour);
            if (slot <= local) continue;
            var iso = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
            if (frequency == "DAILY" || (frequency == "WEEKLY" && iso == dayOfWeek) || (frequency == "MONTHLY" && day.Day == dayOfMonth))
                return DateTime.SpecifyKind(slot.AddHours(-7), DateTimeKind.Utc);
        }
    }

    private Task<ScheduleRow?> LoadAsync(long reportId) =>
        FirstAsync<ScheduleRow>($"SELECT {Columns} FROM rpt.ReportSchedule WHERE SavedReportId = @reportId AND IsDeleted = 0;", new { reportId });

    private async Task<Dictionary<long, string>> NamesAsync(IReadOnlyCollection<long> ids, CancellationToken ct) =>
        ids.Count == 0 ? [] : (await users.GetUsersAsync(ids.Distinct().ToList(), ct)).ToDictionary(u => u.Id, u => u.FullName);

    private static ReportScheduleDto Dto(ScheduleRow s, IReadOnlyDictionary<long, string> names) =>
        new(s.Id, s.SavedReportId, s.Frequency, s.DayOfWeek, s.DayOfMonth, s.SendHour, s.Format,
            s.Recipients.Select(id => new ScheduleRecipientDto(id, names.GetValueOrDefault(id))).ToList(), s.IsEnabled, s.NextRunAt, s.LastRunAt);
}

/// <summary>
/// Sends one run of a schedule (ADR-078). For EACH recipient the report is computed inside a scope acting as that recipient
/// (<see cref="IUserScopeRunner"/>): their permissions, project scope and legal entities. A recipient is skipped – and the reason logged – when
/// the account is not an active internal user, lacks rpt.report.view or the dataset permission, cannot see the report (private report of
/// someone else), or has no e-mail / turned e-mail off. Without SMTP nothing is sent: NOT_SENT / EMAIL_NOT_CONFIGURED. Every recipient gets
/// one rpt.ReportDelivery row (no file content); a file that was sent is audited as EXPORT in the recipient's name.
/// </summary>
public sealed class ReportDeliverer(IServiceScopeFactory scopes, IUserScopeRunner runner, IEmailSender sender, ILogger<ReportDeliverer> logger)
{
    private sealed record Attempt(string Status, string? Reason, int? RowCount);

    internal async Task<DeliveryRunResult> DeliverAsync(long tenantId, ReportScheduleService.ScheduleRow s, string datasetCode, DateTime runAt, bool manual,
        CancellationToken ct)
    {
        var recipients = s.Recipients;
        var emails = await SystemScopes.ForTenantAsync(scopes, tenantId, $"report-delivery:{s.Id}", sp =>
            sp.GetRequiredService<IUserDirectory>().GetActiveEmailsAsync(recipients, ct));
        var attempts = new List<Attempt>();
        foreach (var userId in recipients)
        {
            ct.ThrowIfCancellationRequested();
            Attempt attempt;
            try
            {
                var outcome = await runner.RunAsUserAsync(tenantId, userId, $"report-delivery:{s.Id}", sp => SendAsUserAsync(sp, s, datasetCode, runAt,
                    emails.GetValueOrDefault(userId), ct), ct);
                attempt = outcome.Ran ? outcome.Value! : new Attempt(DeliveryStatus.Skipped, outcome.Reason, null);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Report delivery failed (schedule {ScheduleId}, user {UserId})", s.Id, userId);
                attempt = new Attempt(DeliveryStatus.Failed, e is AppException app ? Trim(app.Code) : "SEND_FAILED", null);
            }
            attempts.Add(attempt);
            await SystemScopes.ForTenantAsync(scopes, tenantId, $"report-delivery:{s.Id}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                try
                {
                    await session.Connection.ExecuteAsync($"""
                        INSERT INTO rpt.ReportDelivery (TenantId, ScheduleId, SavedReportId, RunAt, IsManual, RecipientUserId, Status, Reason, Format, [RowCount])
                        SELECT CAST({SqlCompat.SessionContext("TenantId")} AS bigint), @Id, @SavedReportId, @runAt, @manual, @userId, @Status, @Reason, @Format, @RowCount;
                        """, new { s.Id, s.SavedReportId, runAt, manual, userId, attempt.Status, attempt.Reason, s.Format, attempt.RowCount }, session.Transaction);
                }
                catch (SqlException e) when (e.Number is 2601 or 2627) { /* this slot was already logged for the recipient */ }
            });
        }
        return new DeliveryRunResult(attempts.Count(a => a.Status == DeliveryStatus.Sent), attempts.Count(a => a.Status == DeliveryStatus.Skipped),
            attempts.Count(a => a.Status == DeliveryStatus.NotSent), attempts.Count(a => a.Status == DeliveryStatus.Failed));
    }

    private async Task<Attempt> SendAsUserAsync(IServiceProvider sp, ReportScheduleService.ScheduleRow s, string datasetCode, DateTime runAt, string? email,
        CancellationToken ct)
    {
        var permissions = sp.GetRequiredService<IPermissionChecker>();
        if (!permissions.Has(ReportingPermissions.ReportView)) return new(DeliveryStatus.Skipped, "NO_REPORT_PERMISSION", null);
        var ds = StudioCatalogue.Find(datasetCode);
        if (ds is null || !permissions.Has(ds.Permission)) return new(DeliveryStatus.Skipped, "NO_DATASET_PERMISSION", null);
        var studio = sp.GetRequiredService<StudioService>();
        StudioService.Row row;
        try { row = await studio.LoadAsync(s.SavedReportId); }
        catch (NotFoundException) { return new(DeliveryStatus.Skipped, "REPORT_NOT_VISIBLE", null); }
        if (email is null) return new(DeliveryStatus.Skipped, "NO_EMAIL", null);
        if (!sender.IsConfigured) return new(DeliveryStatus.NotSent, "EMAIL_NOT_CONFIGURED", null);

        var file = await studio.RenderAsync(row, s.Format, ct);
        var vn = runAt.AddHours(7).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var body = $"""
            Báo cáo "{row.ReportName}" ({ds.Name}) – lập lúc {vn} (giờ Việt Nam).
            Số liệu tính theo quyền và phạm vi dữ liệu của chính bạn: {file.RowCount} dòng{(file.Truncated ? " (đã cắt theo giới hạn số dòng của báo cáo)" : "")}.
            Tệp đính kèm: {file.FileName}.

            Đây là email tự động của LANDBASE, vui lòng không trả lời.
            """;
        await sender.SendAsync(new EmailMessage(email, $"LANDBASE – Báo cáo định kỳ: {row.ReportName}", body,
            [new EmailAttachment(file.FileName, file.ContentType, file.Content)]), ct);
        var session = sp.GetRequiredService<IDbSession>();
        await session.InTransactionAsync(() => sp.GetRequiredService<IAuditLog>().WriteAsync("EXPORT", StudioService.Entity, row.Id,
            after: new { format = s.Format, row.ReportName, Dataset = ds.Code, rows = file.RowCount, file.Truncated, scheduleId = s.Id, scheduled = true }, ct: ct),
            ct: ct);
        return new(DeliveryStatus.Sent, null, file.RowCount);
    }

    private static string Trim(string code) => code.Length > 100 ? code[..100] : code;
}

/// <summary>
/// Runs the due schedules (ADR-078): per active tenant, in that tenant's system scope, each enabled schedule whose NextRunAt has come is claimed
/// by moving NextRunAt to the following slot (an UPDATE only one API instance wins), then delivered once for the claimed slot. A missed slot
/// (server down) is sent once when it comes back, not once per missed slot.
/// </summary>
public sealed class ReportScheduleJob(IServiceScopeFactory scopes, IUserScopeRunner runner, IClock clock, ReportDeliverer deliverer)
{
    private sealed record Due(long Id, long SavedReportId, string Frequency, short? DayOfWeek, short? DayOfMonth, short SendHour, string Format,
        string RecipientsJson, bool IsEnabled, DateTime NextRunAt, DateTime? LastRunAt, string DatasetCode);

    public async Task<string> RunAsync(DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = nowUtc ?? clock.UtcNow;
        int runs = 0, sent = 0, skipped = 0, notSent = 0, failed = 0;
        foreach (var tenant in await runner.ActiveTenantsAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            var claimed = await SystemScopes.ForTenantAsync(scopes, tenant, $"report-schedule:{now:yyyyMMddHHmm}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                var due = (await session.Connection.QueryAsync<Due>("""
                    SELECT s.Id, s.SavedReportId, s.Frequency, s.DayOfWeek, s.DayOfMonth, s.SendHour, s.Format, s.RecipientsJson, s.IsEnabled, s.NextRunAt,
                           s.LastRunAt, r.DatasetCode
                    FROM rpt.ReportSchedule s JOIN rpt.SavedReport r ON r.Id = s.SavedReportId AND r.IsDeleted = 0
                    WHERE s.IsDeleted = 0 AND s.IsEnabled = 1 AND s.NextRunAt <= @now;
                    """, new { now }, session.Transaction)).ToList();
                var mine = new List<Due>();
                foreach (var d in due)
                {
                    var next = ReportScheduleService.NextRun(d.Frequency, d.DayOfWeek, d.DayOfMonth, d.SendHour, now);
                    if (await session.Connection.ExecuteAsync("""
                            UPDATE rpt.ReportSchedule SET NextRunAt = @next, LastRunAt = @NextRunAt
                            WHERE Id = @Id AND NextRunAt = @NextRunAt AND IsEnabled = 1 AND IsDeleted = 0;
                            """, new { d.Id, next, d.NextRunAt }, session.Transaction) == 1)
                        mine.Add(d);
                }
                return mine;
            });
            foreach (var d in claimed)
            {
                var row = new ReportScheduleService.ScheduleRow(d.Id, d.SavedReportId, d.Frequency, d.DayOfWeek, d.DayOfMonth, d.SendHour, d.Format,
                    d.RecipientsJson, d.IsEnabled, d.NextRunAt, d.LastRunAt);
                var r = await deliverer.DeliverAsync(tenant, row, d.DatasetCode, d.NextRunAt, manual: false, ct);
                runs++; sent += r.Sent; skipped += r.Skipped; notSent += r.NotSent; failed += r.Failed;
            }
        }
        return $"runs={runs} sent={sent} skipped={skipped} notSent={notSent} failed={failed}";
    }
}

/// <summary>Ticks every 5 minutes in the API (ReportSchedules:Enabled=false turns it off, e.g. in tests). Errors are logged, never thrown.</summary>
public sealed class ReportScheduleHostedService(IServiceScopeFactory scopes, ILogger<ReportScheduleHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(null, "report-schedule"));
                var summary = await scope.ServiceProvider.GetRequiredService<ReportScheduleJob>().RunAsync(null, stoppingToken);
                logger.LogInformation("Report schedules: {Summary}", summary);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "Report schedule run failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
