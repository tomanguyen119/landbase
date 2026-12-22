using System.Net;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-128: QR sign-in (computer ↔ signed-in phone) end to end through HTTP, every state and the attacks of the design: wrong number, second
/// scanner, expiry, replayed / parallel polls, cancel and reject, rate limit, wrong tenant, account no longer usable at collection time.
/// Also the sign-in address bound to one tenant (Auth:DefaultTenantCode): no tenant code needed for sign-in, forgotten and reset password.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class QrLoginTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private ApiUser Anonymous() => new(Api.CreateClient());

    private sealed record Started(ApiUser Desktop, string Code, string PollSecret, int MatchNumber, int ExpiresIn);

    private async Task<Started> StartAsync(string? tenantCode)
    {
        var desktop = Anonymous();
        var r = await TenantScenario.Ok(desktop.Post("/api/v1/auth/qr/start", new { tenantCode }), HttpStatusCode.OK);
        return new Started(desktop, r.Data.GetProperty("code").GetString()!, r.Data.GetProperty("pollSecret").GetString()!,
            r.Data.GetProperty("matchNumber").GetInt32(), r.Data.GetProperty("expiresInSeconds").GetInt32());
    }

    private static Task<ApiUser.Result> Poll(ApiUser desktop, Started qr) => desktop.Post("/api/v1/auth/qr/poll", new { pollSecret = qr.PollSecret });
    private static async Task<string> Status(ApiUser desktop, Started qr) =>
        (await TenantScenario.Ok(Poll(desktop, qr), HttpStatusCode.OK)).Data.GetProperty("status").GetString()!;
    private static Task<ApiUser.Result> Scan(ApiUser phone, Started qr) => phone.Post("/api/v1/auth/qr/scan", new { code = qr.Code });
    private static Task<ApiUser.Result> Approve(ApiUser phone, Started qr, int n) =>
        phone.Post("/api/v1/auth/qr/approve", new { code = qr.Code, matchNumber = n });
    private static int Wrong(int n) => n == 99 ? 10 : n + 1;

    private async Task<T> Scalar<T>(string sql, object? args = null)
    {
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        return (await conn.ExecuteScalarAsync<T>(sql, args))!;
    }

    /// <summary>Audit rows of an action for a user (core.AuditLog is behind row-level security: read as the system login).</summary>
    private async Task<int> Audits(string action, long userId)
    {
        await using var c = new SqlConnection(db.SystemConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"EXEC {LandBase.Platform.Abstractions.SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE Action = @action AND EntityName = 'core.AppUser' AND EntityId = @userId",
            new { action, userId });
    }

    private Task<int> QrSessions(long userId) => Scalar<int>("""
        SELECT COUNT(*) FROM core.QrLoginRequest q JOIN core.UserSession s ON s.Id = q.IssuedSessionId WHERE s.UserId = @userId;
        """, new { userId });

    private static async Task<long> UserIdOf(ApiUser u) => (await u.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();

    [SkippableFact]
    public async Task Happy_path_signs_the_computer_in_exactly_once_as_the_approving_account()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var phone = await t.SignInAsync(Api, "maker");
        var qr = await StartAsync(t.Code);
        Assert.Equal(120, qr.ExpiresIn);
        Assert.InRange(qr.MatchNumber, 10, 99);
        Assert.True(qr.Code.Length >= 40 && qr.PollSecret.Length >= 40 && qr.Code != qr.PollSecret);
        // Only hashes are stored: neither secret can be found as such in the table.
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM core.QrLoginRequest WHERE CodeHash = CAST(@c AS varbinary(max)) OR PollHash = CAST(@p AS varbinary(max))",
            new { c = qr.Code, p = qr.PollSecret }));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM core.QrLoginRequest WHERE CodeHash = HASHBYTES('SHA2_256', CAST(@c AS varchar(100)))",
            new { c = qr.Code }));
        Assert.Equal("PENDING", await Status(qr.Desktop, qr));

        var scan = await TenantScenario.Ok(Scan(phone, qr), HttpStatusCode.OK);
        var choices = scan.Data.GetProperty("numberChoices").EnumerateArray().Select(x => x.GetInt32()).ToList();
        Assert.Equal(3, choices.Distinct().Count());
        Assert.Contains(qr.MatchNumber, choices);
        Assert.Equal("SCANNED", await Status(qr.Desktop, qr));
        await TenantScenario.Ok(Approve(phone, qr, qr.MatchNumber), HttpStatusCode.OK);

        var done = await TenantScenario.Ok(Poll(qr.Desktop, qr), HttpStatusCode.OK);
        Assert.Equal("CONSUMED", done.Data.GetProperty("status").GetString());
        qr.Desktop.AccessToken = done.Data.GetProperty("login").GetProperty("accessToken").GetString();
        Assert.NotNull(qr.Desktop.RefreshCookie);   // same HttpOnly refresh cookie as a password sign-in
        Assert.Equal(t.MakerId, await UserIdOf(qr.Desktop));
        Assert.Equal(HttpStatusCode.OK, (await qr.Desktop.Post("/api/v1/auth/refresh")).Status);
        Assert.Equal(1, await QrSessions(t.MakerId));
        Assert.Equal(1, await Audits("LOGIN_QR", t.MakerId));

        // Replay: the same poll secret again gets no tokens and no second session.
        var replay = await TenantScenario.Ok(Poll(qr.Desktop, qr), HttpStatusCode.OK);
        Assert.Equal("CONSUMED", replay.Data.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, replay.Data.GetProperty("login").ValueKind);
        Assert.Equal("CONSUMED", await Status(Anonymous(), qr));
        Assert.Equal(1, await QrSessions(t.MakerId));
        // A used code cannot be scanned again; an unknown poll secret is refused.
        Assert.Equal("QR_INVALID", (await Scan(phone, qr)).ErrorCode);
        Assert.Equal((HttpStatusCode.Unauthorized, "QR_INVALID"),
            ((await Anonymous().Post("/api/v1/auth/qr/poll", new { pollSecret = qr.PollSecret + "x" })).Status,
             (await Anonymous().Post("/api/v1/auth/qr/poll", new { pollSecret = qr.PollSecret + "x" })).ErrorCode));
    }

    [SkippableFact]
    public async Task Parallel_polls_after_approval_sign_in_only_once()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var phone = await t.SignInAsync(Api, "maker");
        var qr = await StartAsync(t.Code);
        await TenantScenario.Ok(Scan(phone, qr), HttpStatusCode.OK);
        await TenantScenario.Ok(Approve(phone, qr, qr.MatchNumber), HttpStatusCode.OK);
        var polls = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Poll(Anonymous(), qr)));
        Assert.All(polls, p => Assert.Equal(HttpStatusCode.OK, p.Status));
        Assert.Single(polls, p => p.Data.GetProperty("login").ValueKind == JsonValueKind.Object);
        Assert.Equal(1, await QrSessions(t.MakerId));
    }

    [SkippableFact]
    public async Task Wrong_number_cancels_the_request_for_good()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var phone = await t.SignInAsync(Api, "maker");
        var qr = await StartAsync(t.Code);
        Assert.Equal("QR_NOT_SCANNED", (await Approve(phone, qr, qr.MatchNumber)).ErrorCode);   // approving needs the scan first
        await TenantScenario.Ok(Scan(phone, qr), HttpStatusCode.OK);
        var wrong = await Approve(phone, qr, Wrong(qr.MatchNumber));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "QR_MATCH_FAILED"), (wrong.Status, wrong.ErrorCode));
        Assert.Equal("QR_INVALID", (await Approve(phone, qr, qr.MatchNumber)).ErrorCode);
        Assert.Equal("REJECTED", await Status(qr.Desktop, qr));
        Assert.Equal(0, await QrSessions(t.MakerId));
        Assert.Equal(1, await Audits("QR_LOGIN_MATCH_FAILED", t.MakerId));
    }

    [SkippableFact]
    public async Task First_scanner_binds_the_request_and_scans_are_limited()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var phone = await t.SignInAsync(Api, "maker");
        var intruder = await t.SignInAsync(Api, "approver");
        var qr = await StartAsync(t.Code);
        await TenantScenario.Ok(Scan(phone, qr), HttpStatusCode.OK);
        var other = await Scan(intruder, qr);
        Assert.Equal((HttpStatusCode.Conflict, "QR_ALREADY_SCANNED"), (other.Status, other.ErrorCode));
        Assert.Equal("QR_NOT_SCANNED", (await Approve(intruder, qr, qr.MatchNumber)).ErrorCode);
        Assert.Equal("QR_INVALID", (await intruder.Post("/api/v1/auth/qr/reject", new { code = qr.Code })).ErrorCode);
        for (var i = 1; i < 5; i++) await TenantScenario.Ok(Scan(phone, qr), HttpStatusCode.OK);   // Auth:QrMaxScans = 5
        Assert.Equal("QR_INVALID", (await Scan(phone, qr)).ErrorCode);
        // The bound phone can still approve; the session is the phone's account, never the intruder's.
        await TenantScenario.Ok(Approve(phone, qr, qr.MatchNumber), HttpStatusCode.OK);
        var done = await TenantScenario.Ok(Poll(qr.Desktop, qr), HttpStatusCode.OK);
        qr.Desktop.AccessToken = done.Data.GetProperty("login").GetProperty("accessToken").GetString();
        Assert.Equal(t.MakerId, await UserIdOf(qr.Desktop));
    }

    [SkippableFact]
    public async Task Expired_requests_are_refused_on_both_sides()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var phone = await t.SignInAsync(Api, "maker");
        const string expire = "UPDATE core.QrLoginRequest SET ExpiresAt = DATEADD(second, -1, SYSUTCDATETIME()) WHERE CodeHash = HASHBYTES('SHA2_256', CAST(@c AS varchar(100)))";

        var qr = await StartAsync(t.Code);
        await Scalar<int>(expire, new { c = qr.Code });
        Assert.Equal("QR_INVALID", (await Scan(phone, qr)).ErrorCode);
        Assert.Equal("EXPIRED", await Status(qr.Desktop, qr));

        // Approved but not collected in time: no session.
        var late = await StartAsync(t.Code);
        await TenantScenario.Ok(Scan(phone, late), HttpStatusCode.OK);
        await TenantScenario.Ok(Approve(phone, late, late.MatchNumber), HttpStatusCode.OK);
        Assert.InRange(await Scalar<int>("SELECT DATEDIFF(second, SYSUTCDATETIME(), ExpiresAt) FROM core.QrLoginRequest WHERE CodeHash = HASHBYTES('SHA2_256', CAST(@c AS varchar(100)))",
            new { c = late.Code }), 20, 31);   // Auth:QrCollectSeconds
        await Scalar<int>(expire, new { c = late.Code });
        var poll = await TenantScenario.Ok(Poll(late.Desktop, late), HttpStatusCode.OK);
        Assert.Equal("EXPIRED", poll.Data.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, poll.Data.GetProperty("login").ValueKind);
        Assert.Equal(0, await QrSessions(t.MakerId));
    }

    [SkippableFact]
    public async Task Cancel_on_the_computer_and_reject_on_the_phone_end_the_request()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var phone = await t.SignInAsync(Api, "maker");

        var qr = await StartAsync(t.Code);
        var cancel = await TenantScenario.Ok(qr.Desktop.Post("/api/v1/auth/qr/cancel", new { pollSecret = qr.PollSecret }), HttpStatusCode.OK);
        Assert.Equal("CANCELLED", cancel.Data.GetProperty("status").GetString());
        Assert.Equal("QR_INVALID", (await Scan(phone, qr)).ErrorCode);
        Assert.Equal("CANCELLED", await Status(qr.Desktop, qr));

        var refused = await StartAsync(t.Code);
        await TenantScenario.Ok(Scan(phone, refused), HttpStatusCode.OK);
        await TenantScenario.Ok(phone.Post("/api/v1/auth/qr/reject", new { code = refused.Code }), HttpStatusCode.OK);
        Assert.Equal("REJECTED", await Status(refused.Desktop, refused));
        Assert.Equal("QR_INVALID", (await Approve(phone, refused, refused.MatchNumber)).ErrorCode);
        // cancelling a request that already ended changes nothing
        var again = await TenantScenario.Ok(refused.Desktop.Post("/api/v1/auth/qr/cancel", new { pollSecret = refused.PollSecret }), HttpStatusCode.OK);
        Assert.Equal("REJECTED", again.Data.GetProperty("status").GetString());
        Assert.Equal(0, await QrSessions(t.MakerId));
    }

    [SkippableFact]
    public async Task Approval_needs_a_usable_account_of_the_requested_tenant_until_the_computer_collects()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var phone = await t.SignInAsync(Api, "maker");

        // The computer asked for another tenant (the tenant of its sign-in address): this tenant's phone cannot approve it.
        var foreign = await StartAsync("SOMEWHERE-ELSE");
        Assert.Equal("QR_WRONG_TENANT", (await Scan(phone, foreign)).ErrorCode);
        Assert.Equal("PENDING", await Status(foreign.Desktop, foreign));

        // A phone session that still has to change its password cannot approve.
        var fresh = new ApiUser(Api.CreateClient());
        await TenantScenario.CreateUser(t.Admin, "qrfresh", t.LegalEntityId);
        Assert.True((await fresh.Login(t.Code, "qrfresh", TenantScenario.Password)).Data.GetProperty("mustChangePassword").GetBoolean());
        var notReady = await StartAsync(t.Code);
        await TenantScenario.Ok(Scan(fresh, notReady), HttpStatusCode.OK);
        Assert.Equal("QR_ACCOUNT_NOT_READY", (await Approve(fresh, notReady, notReady.MatchNumber)).ErrorCode);

        // Locked after approving: the computer gets nothing.
        var locked = await StartAsync(t.Code);
        await TenantScenario.Ok(Scan(phone, locked), HttpStatusCode.OK);
        await TenantScenario.Ok(Approve(phone, locked, locked.MatchNumber), HttpStatusCode.OK);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{t.MakerId}/lock", new { locked = true }), HttpStatusCode.OK);
        var poll = await TenantScenario.Ok(Poll(locked.Desktop, locked), HttpStatusCode.OK);
        Assert.Equal("REJECTED", poll.Data.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, poll.Data.GetProperty("login").ValueKind);
        Assert.Equal(0, await QrSessions(t.MakerId));
        Assert.Equal(1, await Audits("QR_LOGIN_BLOCKED", t.MakerId));

        // The approving phone signed out before the computer collected: nothing either.
        var approver = await t.SignInAsync(Api, "approver");
        var loggedOut = await StartAsync(t.Code);
        await TenantScenario.Ok(Scan(approver, loggedOut), HttpStatusCode.OK);
        await TenantScenario.Ok(Approve(approver, loggedOut, loggedOut.MatchNumber), HttpStatusCode.OK);
        await TenantScenario.Ok(approver.Post("/api/v1/auth/logout"), HttpStatusCode.OK);
        Assert.Equal("REJECTED", await Status(loggedOut.Desktop, loggedOut));
        Assert.Equal(0, await QrSessions(t.ApproverId));
    }

    [SkippableFact]
    public async Task Starting_requests_is_rate_limited_per_address()
    {
        Skip.IfNot(db.Available, Skip_);
        using var limited = Api.WithWebHostBuilder(b => b.UseSetting("RateLimit:QrStartPerTenMinutes", "3"));
        var desktop = new ApiUser(limited.CreateClient());
        for (var i = 0; i < 3; i++) await TenantScenario.Ok(desktop.Post("/api/v1/auth/qr/start", new { }), HttpStatusCode.OK);
        var fourth = await desktop.Post("/api/v1/auth/qr/start", new { });
        Assert.Equal((HttpStatusCode.TooManyRequests, "RATE_LIMITED"), (fourth.Status, fourth.ErrorCode));
    }

    [SkippableFact]
    public async Task A_sign_in_address_of_one_tenant_needs_no_tenant_code()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var user = "dt" + Guid.NewGuid().ToString("N")[..8];
        await TenantScenario.CreateUser(t.Admin, user, t.LegalEntityId);

        // Without Auth:DefaultTenantCode nothing changes: the code is required and an empty one signs nobody in.
        var plain = await TenantScenario.Ok(Anonymous().Get("/api/v1/auth/options"), HttpStatusCode.OK);
        Assert.True(plain.Data.GetProperty("tenantCodeRequired").GetBoolean());
        Assert.Equal(JsonValueKind.Null, plain.Data.GetProperty("tenantName").ValueKind);
        Assert.Equal("AUTH_INVALID_CREDENTIALS", (await Anonymous().Login("", user, TenantScenario.Password)).ErrorCode);

        // A default naming no active tenant keeps asking for the code (a typo in the settings must not lock everyone out).
        using (var typo = Api.WithWebHostBuilder(b => b.UseSetting("Auth:DefaultTenantCode", "NO-SUCH-TENANT")))
        {
            var asked = await TenantScenario.Ok(new ApiUser(typo.CreateClient()).Get("/api/v1/auth/options"), HttpStatusCode.OK);
            Assert.True(asked.Data.GetProperty("tenantCodeRequired").GetBoolean());
        }

        using var site = Api.WithWebHostBuilder(b => b.UseSetting("Auth:DefaultTenantCode", t.Code));
        ApiUser Visitor() => new(site.CreateClient());
        var options = await TenantScenario.Ok(Visitor().Get("/api/v1/auth/options"), HttpStatusCode.OK);
        Assert.False(options.Data.GetProperty("tenantCodeRequired").GetBoolean());
        Assert.Equal("Tenant " + t.Code, options.Data.GetProperty("tenantName").GetString());
        Assert.True(options.Data.GetProperty("qrLoginEnabled").GetBoolean());

        var u = Visitor();
        var login = await TenantScenario.Ok(u.Post("/api/v1/auth/login", new { userName = user, password = TenantScenario.Password }), HttpStatusCode.OK);
        Assert.True(login.Data.GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await Visitor().Login("", user, TenantScenario.Password)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Visitor().Login(t.Code, user, TenantScenario.Password)).Status);   // an explicit code still works
        Assert.Equal("AUTH_INVALID_CREDENTIALS", (await Visitor().Login("NOPE", user, TenantScenario.Password)).ErrorCode);

        // Forgotten password without a code: the link carries the tenant of the address, and the reset works without a code too.
        var address = user + "@example.test";
        await TenantScenario.Ok(Visitor().Post("/api/v1/auth/password/forgot", new { userName = user }), HttpStatusCode.OK);
        var mail = Assert.Single(Api.Mail.To(address));
        var link = System.Text.RegularExpressions.Regex.Match(mail.Body, @"/auth/reset-password\?tenant=([^&]+)&token=(\S+)");
        Assert.True(link.Success, mail.Body);
        Assert.Equal(t.Code, Uri.UnescapeDataString(link.Groups[1].Value));
        await TenantScenario.Ok(Visitor().Post("/api/v1/auth/password/reset", new { token = link.Groups[2].Value, newPassword = "Reset-pass-2027!" }),
            HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, (await Visitor().Login("", user, "Reset-pass-2027!")).Status);

        // QR on that address: the request is bound to the address's tenant.
        var desktop = Visitor();
        var r = await TenantScenario.Ok(desktop.Post("/api/v1/auth/qr/start", new { }), HttpStatusCode.OK);
        Assert.Equal(t.Code, await Scalar<string>("SELECT TenantCode FROM core.QrLoginRequest WHERE CodeHash = HASHBYTES('SHA2_256', CAST(@c AS varchar(100)))",
            new { c = r.Data.GetProperty("code").GetString() }));
    }
}
