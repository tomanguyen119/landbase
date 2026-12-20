using System.Collections.Concurrent;
using System.Net;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Identity;
using LandBase.Platform.Integration;
using LandBase.Platform.Jobs;
using LandBase.Platform.Notifications;
using LandBase.Platform.Workflow;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>Background jobs as LandBase.Worker runs them: Worker (system) login, system data context, job runner (ADR-009).</summary>
[Collection(SqlCollection.Name)]
public sealed class JobTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; set; } = DateTime.UtcNow;
        public DateOnly BusinessToday => DateOnly.FromDateTime(UtcNow.AddHours(7));
        public DateOnly ToBusinessDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));
    }

    private sealed record TestEvent(long TenantId, long? LegalEntityId, string Marker, string Type) : IIntegrationEvent
    {
        public string EventType => Type;
        public int EventVersion => 1;
    }

    /// <summary>Records deliveries; fails for "*.Broken". Writes a notification so the test can check it shares the inbox transaction.</summary>
    private sealed class RecordingHandler(IDataContextAccessor ctx) : IIntegrationEventHandler
    {
        public static readonly ConcurrentQueue<(string Type, Guid EventId, long? Tenant, bool IsSystem)> Seen = new();
        public string Name => "test.recording";
        public bool CanHandle(string eventType, int eventVersion) => eventType.StartsWith("JobTest.", StringComparison.Ordinal);
        public Task HandleAsync(OutboxEnvelope e, CancellationToken ct)
        {
            Seen.Enqueue((e.EventType, e.EventId, ctx.Current.TenantId, ctx.Current.IsSystem));
            if (e.EventType.EndsWith(".Broken", StringComparison.Ordinal)) throw new InvalidOperationException("handler failure");
            return Task.CompletedTask;
        }
    }

    private CapturedMail Mail { get; } = new();

    private ServiceProvider Worker(TestClock clock, string? connectionString = null)
    {
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddLandBaseData(db.Options(connectionString ?? db.SystemConnectionString));
        s.AddSingleton<IClock>(clock);
        s.AddLandBaseUserDirectory();
        s.AddLandBaseNotifications();
        s.AddLandBaseEmail(new EmailOptions { Host = "smtp.invalid", From = "noreply@example.test", SendNotifications = true });
        s.AddSingleton<IEmailQueue>(Mail); // captured, never sent
        // One batch covers every pending event of the run: the events of this test must not depend on how many other tests enqueued before it.
        s.AddLandBaseOutboxDispatcher(new OutboxOptions { MaxAttempts = 2, BatchSize = 100_000 });
        s.AddLandBaseWorkflowJobs();
        s.AddScoped<IIntegrationEventHandler, RecordingHandler>();
        s.AddSingleton<ScheduledJobRunner>();
        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private async Task<Guid> EnqueueAsync(string marker, string type)
    {
        var c = DataContext.ForUser(db.Data.TenantA, db.Data.MakerA, [db.Data.Le1], "corr-job");
        var acc = new ScopedDataContextAccessor();
        acc.Set(c);
        await using var s = db.Session(c);
        return await s.InTransactionAsync(() => new OutboxWriter(s, acc, new SystemClock()).EnqueueAsync(new TestEvent(db.Data.TenantA, db.Data.Le1, marker, type)));
    }

    private async Task<(string Status, int Attempts, string? LastError, DateTime? NextAttemptAt)> RowAsync(Guid eventId)
    {
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        return await conn.QuerySingleAsync<(string, int, string?, DateTime?)>(
            $"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t; SELECT Status, Attempts, LastError, NextAttemptAt FROM core.OutboxMessage WHERE EventId = @eventId",
            new { t = db.Data.TenantA, eventId });
    }

    private static async Task DrainNotificationEmailsAsync(ScheduledJobRunner runner)
    {
        for (var i = 0; i < 50; i++)
            if (await runner.RunNowAsync(NotificationEmailJob.JobId) is var r && r.Contains("sent=0 skipped=0")) return;
    }

    [SkippableFact]
    public async Task Committed_notifications_are_e_mailed_once_and_old_ones_are_not()
    {
        Skip.IfNot(db.Available, Skip_);
        var clock = new TestClock();
        await using var sp = Worker(clock);
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using (var conn = new SqlConnection(db.AdminDbConnectionString))
            await conn.ExecuteAsync($"""
                EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t;
                INSERT core.Notification (TenantId, UserId, Category, Title, Body, CreatedAt)
                VALUES (@t, @u, 'TEST', N'Mới ' + @tag, N'Nội dung', DATEADD(minute, -5, @now)),
                       (@t, @u, 'TEST', N'Cũ ' + @tag, NULL, DATEADD(hour, -30, @now));
                """, new { t = db.Data.TenantA, u = db.Data.MakerA, tag, now = clock.UtcNow });
        var runner = sp.GetRequiredService<ScheduledJobRunner>();
        // The job sends at most 500 per run, oldest first; other tests may have left a backlog in the shared database, so drain it.
        await DrainNotificationEmailsAsync(runner);
        await runner.RunNowAsync(NotificationEmailJob.JobId);
        var mine = Mail.To("maker@example.test").Where(m => m.Subject.Contains(tag)).ToList();
        Assert.Single(mine);
        Assert.Contains("Mới", mine[0].Subject);
        Assert.Contains("Nội dung", mine[0].Body);

        // A user who turned notification e-mails off (ADR-062) gets none; the notification itself stays in the app.
        await using (var conn = new SqlConnection(db.AdminDbConnectionString))
            await conn.ExecuteAsync($"""
                EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t;
                UPDATE core.AppUser SET NotifyByEmail = 0 WHERE Id = @u;
                INSERT core.Notification (TenantId, UserId, Category, Title, Body, CreatedAt)
                VALUES (@t, @u, 'TEST', N'Tắt ' + @tag, NULL, DATEADD(minute, -1, @now));
                """, new { t = db.Data.TenantA, u = db.Data.MakerA, tag, now = clock.UtcNow });
        try
        {
            await DrainNotificationEmailsAsync(runner);
            Assert.DoesNotContain(Mail.To("maker@example.test"), m => m.Subject.Contains("Tắt " + tag));
        }
        finally
        {
            await using var conn = new SqlConnection(db.AdminDbConnectionString);
            await conn.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t; UPDATE core.AppUser SET NotifyByEmail = 1 WHERE Id = @u;",
                new { t = db.Data.TenantA, u = db.Data.MakerA });
        }
    }

    [SkippableFact]
    public async Task Expired_idempotency_keys_are_removed_and_live_ones_kept()
    {
        Skip.IfNot(db.Available, Skip_);
        var clock = new TestClock();
        await using var sp = Worker(clock);
        await using (var conn = new SqlConnection(db.AdminDbConnectionString))
            await conn.ExecuteAsync($"""
                EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t;
                INSERT core.IdempotencyRecord (TenantId, IdemKey, UserId, Method, Path, RequestHash, StatusCode, ExpiresAt)
                VALUES (@t, 'job-expired-key-0001', 1, 'POST', '/x', 0x01, 201, DATEADD(hour, -1, @now)),
                       (@t, 'job-live-key-000001', 1, 'POST', '/x', 0x01, 201, DATEADD(hour, 1, @now));
                """, new { t = db.Data.TenantA, now = clock.UtcNow });
        await sp.GetRequiredService<ScheduledJobRunner>().RunNowAsync("idempotency-cleanup");
        await using var check = new SqlConnection(db.AdminDbConnectionString);
        var keys = (await check.QueryAsync<string>($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t; SELECT IdemKey FROM core.IdempotencyRecord WHERE IdemKey LIKE 'job-%'",
            new { t = db.Data.TenantA })).ToList();
        Assert.Equal(["job-live-key-000001"], keys);
    }

    [SkippableFact]
    public async Task Outbox_events_are_delivered_once_per_handler_retried_with_backoff_and_kept_when_failing()
    {
        Skip.IfNot(db.Available, Skip_);
        var clock = new TestClock();
        await using var sp = Worker(clock);
        var runner = sp.GetRequiredService<ScheduledJobRunner>();
        var ok = await EnqueueAsync("m-ok", "JobTest.Happened");
        var broken = await EnqueueAsync("m-broken", "JobTest.Broken");

        await runner.RunNowAsync("outbox-dispatch");
        Assert.Equal("PUBLISHED", (await RowAsync(ok)).Status);
        var b1 = await RowAsync(broken);
        Assert.Equal(("PENDING", 1), (b1.Status, b1.Attempts));
        Assert.Contains("handler failure", b1.LastError);
        Assert.True(b1.NextAttemptAt > clock.UtcNow);
        // the handler ran in a scope fixed to the event's tenant
        Assert.Contains(RecordingHandler.Seen, x => x.EventId == ok && x.Tenant == db.Data.TenantA && x.IsSystem);

        await runner.RunNowAsync("outbox-dispatch"); // not due yet: back-off respected
        Assert.Equal(1, (await RowAsync(broken)).Attempts);

        clock.UtcNow = clock.UtcNow.AddHours(2);
        await runner.RunNowAsync("outbox-dispatch");
        var b2 = await RowAsync(broken);
        Assert.Equal(("FAILED", 2), (b2.Status, b2.Attempts)); // kept for an operator, never dropped
        Assert.Null(b2.NextAttemptAt);

        // Re-delivery of an already processed event (e.g. a crash after the handler committed) does not run the handler again.
        await using (var conn = new SqlConnection(db.AdminDbConnectionString))
            await conn.ExecuteAsync($"""
                EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t;
                UPDATE core.OutboxMessage SET Status = 'PENDING', NextAttemptAt = NULL WHERE EventId = @ok;
                """, new { t = db.Data.TenantA, ok });
        await runner.RunNowAsync("outbox-dispatch");
        Assert.Equal("PUBLISHED", (await RowAsync(ok)).Status);
        Assert.Single(RecordingHandler.Seen, x => x.EventId == ok);
    }

    [SkippableFact]
    public async Task The_api_login_cannot_do_cross_tenant_job_work_nor_reach_the_job_storage()
    {
        Skip.IfNot(db.Available, Skip_);
        var marker = await EnqueueAsync("m-runtime", "JobTest.Happened");
        var clock = new TestClock();
        await using (var sp = Worker(clock, db.RuntimeConnectionString))
            await sp.GetRequiredService<ScheduledJobRunner>().RunNowAsync("outbox-dispatch");
        Assert.Equal("PENDING", (await RowAsync(marker)).Status); // IsSystem without landbase_system membership sees nothing (RLS)

        await using var api = new SqlConnection(db.RuntimeConnectionString);
        var ex = await Assert.ThrowsAsync<SqlException>(() => api.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hangfire.Job"));
        Assert.Contains("permission was denied", ex.Message);
        await using var worker = new SqlConnection(db.SystemConnectionString);
        Assert.True(await worker.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hangfire.Job") >= 0);

        await using (var sp = Worker(new TestClock()))
            await sp.GetRequiredService<ScheduledJobRunner>().RunNowAsync("outbox-dispatch");
        Assert.Equal("PUBLISHED", (await RowAsync(marker)).Status);
    }

    [SkippableFact]
    public async Task Overdue_approvals_are_reminded_then_escalated_once_and_never_reassigned()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, db.Api);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC_SLA", workflowName = "Duyệt có SLA",
            documentType = "BUSINESS_RULE", variant = "ACCOUNTING", priority = 10,
            steps = new[] { new { stepNo = 1, stepName = "Kế toán trưởng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId,
                slaHours = 1 } } }), HttpStatusCode.Created);
        var maker = await t.SignInAsync(db.Api, "maker");
        var approver = await t.SignInAsync(db.Api, "approver");
        var id = (await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId = t.LegalEntityId,
            value = new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" }, effectiveFrom = "2027-01-01" }), HttpStatusCode.Created)).Id;
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id}/submit"), HttpStatusCode.OK);

        var clock = new TestClock();
        await using var sp = Worker(clock);
        var runner = sp.GetRequiredService<ScheduledJobRunner>();
        async Task<List<string>> Categories(ApiUser u) =>
            (await TenantScenario.Ok(u.Get("/api/v1/me/notifications"), HttpStatusCode.OK)).Data.GetProperty("items").EnumerateArray()
                .Select(n => n.GetProperty("category").GetString()!).ToList();

        await runner.RunNowAsync("workflow-sla");
        Assert.DoesNotContain("APPROVAL_OVERDUE", await Categories(approver)); // not due yet

        clock.UtcNow = DateTime.UtcNow.AddMinutes(90);
        await runner.RunNowAsync("workflow-sla");
        await runner.RunNowAsync("workflow-sla"); // idempotent
        Assert.Single(await Categories(approver), c => c == "APPROVAL_OVERDUE");
        Assert.DoesNotContain("APPROVAL_ESCALATED", await Categories(maker));

        clock.UtcNow = DateTime.UtcNow.AddMinutes(150);
        await runner.RunNowAsync("workflow-sla");
        await runner.RunNowAsync("workflow-sla");
        Assert.Single(await Categories(maker), c => c == "APPROVAL_ESCALATED");
        Assert.Single(await Categories(t.Admin), c => c == "APPROVAL_ESCALATED");
        Assert.DoesNotContain("APPROVAL_ESCALATED", await Categories(approver));

        // Still the same pending task for the same approver; history shows the follow-up without an actor.
        var inbox = (await TenantScenario.Ok(approver.Get("/api/v1/wf/tasks?box=inbox"), HttpStatusCode.OK)).Data.GetProperty("items").EnumerateArray().ToList();
        Assert.Single(inbox);
        var instance = (await TenantScenario.Ok(approver.Get($"/api/v1/wf/instances/{inbox[0].GetProperty("instanceId").GetInt64()}"), HttpStatusCode.OK)).Data;
        Assert.Equal(["SUBMIT", "REMIND", "ESCALATE"], instance.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString()));
        await approver.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(approver.Post($"/api/v1/wf/tasks/{inbox[0].GetProperty("taskId").GetInt64()}/act", new { action = "APPROVE" }), HttpStatusCode.OK);
    }
}
