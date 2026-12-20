using System.Net;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>End-to-end through HTTP: authentication, authorisation, SoD and the Business Rule Registry (06 §3.1–3.3, 05 §1).</summary>
[Collection(SqlCollection.Name)]
public sealed class ApiTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private ApiUser Anonymous() => new(Api.CreateClient());

    private static object RoundingValue(string mode = "AWAY_FROM_ZERO") => new { currency = "VND", decimals = 0, mode, level = "LINE" };

    [SkippableFact]
    public async Task Rule_governance_end_to_end()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);

        // The tenant administrator manages access but is not a business approver (05 §1 principle 4).
        var adminCreate = await t.Admin.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId = t.LegalEntityId,
            value = RoundingValue(), effectiveFrom = "2027-01-01" });
        Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (adminCreate.Status, adminCreate.ErrorCode));
        var selfAssign = await t.Admin.Post($"/api/v1/core/users/{(await t.Admin.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64()}/role-assignments",
            new { roleId = t.MakerRoleId, scope = new { v = 1, all = true } });
        Assert.Equal("SOD_VIOLATION", selfAssign.ErrorCode);

        var maker = await t.SignInAsync(Api, "maker");
        var me = (await maker.Get("/api/v1/auth/me")).Data;
        Assert.Equal([t.LegalEntityId], me.GetProperty("workingLegalEntityIds").EnumerateArray().Select(x => x.GetInt64()));
        Assert.Contains("core.rule.manage", me.GetProperty("permissions").EnumerateArray().Select(x => x.GetString()));
        // The context switcher lists the caller's own memberships with names, without any catalogue permission.
        var mine = (await maker.Get("/api/v1/core/me/legal-entities")).Data.EnumerateArray().ToList();
        Assert.Equal([t.LegalEntityId], mine.Select(x => x.GetProperty("id").GetInt64()));
        Assert.True(mine[0].GetProperty("isDefault").GetBoolean());
        Assert.False(string.IsNullOrEmpty(mine[0].GetProperty("legalName").GetString()));

        // Value must match the definition's schema; scope must be allowed by the definition.
        var bad = await maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId = t.LegalEntityId,
            value = new { currency = "VND", decimals = 9, mode = "SOMETIMES", level = "LINE" }, effectiveFrom = "2027-01-01" });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "RULE_SCHEMA_INVALID"), (bad.Status, bad.ErrorCode));
        var badScope = await maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeProjectId = 5,
            value = RoundingValue(), effectiveFrom = "2027-01-01" });
        Assert.Equal("RULE_SCOPE_NOT_ALLOWED", badScope.ErrorCode);

        // Missing rule blocks: no default value exists anywhere.
        var missing = await maker.Post("/api/v1/core/rules/evaluate-preview", new { ruleCode = "PRICE_ROUNDING", legalEntityId = t.LegalEntityId,
            businessDate = "2027-02-01" });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "RULE_NOT_CONFIGURED"), (missing.Status, missing.ErrorCode));
        var gaps = await maker.Get($"/api/v1/core/rules/coverage?legalEntityId={t.LegalEntityId}&onDate=2027-02-01");
        Assert.Contains("PRICE_ROUNDING", gaps.Data.EnumerateArray().Select(x => x.GetProperty("ruleCode").GetString()));

        var created = await maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId = t.LegalEntityId,
            value = RoundingValue(), legalReference = "Quyết định KTT số 01/2027", effectiveFrom = "2027-01-01" });
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        var id = created.Id;
        Assert.Equal(HttpStatusCode.OK, (await maker.Post($"/api/v1/core/rules/versions/{id}/submit")).Status);
        Assert.Equal("INVALID_TRANSITION", (await maker.Post($"/api/v1/core/rules/versions/{id}/submit")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await maker.Post($"/api/v1/core/rules/versions/{id}/approve")).ErrorCode); // maker lacks core.rule.approve

        var approver = await t.SignInAsync(Api, "approver");
        Assert.Equal("STEP_UP_REQUIRED", (await approver.Post($"/api/v1/core/rules/versions/{id}/approve")).ErrorCode);
        Assert.Equal("STEP_UP_FAILED", (await approver.Post("/api/v1/security/step-up", new { password = "wrong-password-1" })).ErrorCode);
        await approver.StepUp(TenantScenario.NewPassword);
        var approved = await approver.Post($"/api/v1/core/rules/versions/{id}/approve");
        Assert.True(approved.Status == HttpStatusCode.OK, approved.ToString());

        var preview = await maker.Post("/api/v1/core/rules/evaluate-preview", new { ruleCode = "PRICE_ROUNDING", legalEntityId = t.LegalEntityId,
            businessDate = "2027-02-01" });
        Assert.Equal(id, preview.Data.GetProperty("versionId").GetInt64());
        Assert.Equal("AWAY_FROM_ZERO", System.Text.Json.JsonDocument.Parse(preview.Data.GetProperty("valueJson").GetString()!).RootElement
            .GetProperty("mode").GetString());
        gaps = await maker.Get($"/api/v1/core/rules/coverage?legalEntityId={t.LegalEntityId}&onDate=2027-02-01");
        Assert.DoesNotContain("PRICE_ROUNDING", gaps.Data.EnumerateArray().Select(x => x.GetProperty("ruleCode").GetString()));

        // Every step left an audit record in the tenant.
        await using var conn = new SqlConnection(db.SystemConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var actions = (await conn.QueryAsync<string>(
            "SELECT Action FROM core.AuditLog WHERE EntityName = 'core.BusinessRuleVersion' AND EntityId = @id ORDER BY Id", new { id })).ToList();
        Assert.Equal(["CREATE", "SUBMIT", "APPROVE"], actions);

        // Another tenant cannot see the version, even knowing its id (404, not 403).
        var other = await TenantScenario.CreateAsync(db, Api);
        var stranger = await other.SignInAsync(Api, "maker");
        var foreign = await stranger.Get($"/api/v1/core/rules/versions/{id}");
        Assert.Equal((HttpStatusCode.NotFound, "NOT_FOUND"), (foreign.Status, foreign.ErrorCode));
    }

    [SkippableFact]
    public async Task A_user_holding_both_roles_still_cannot_approve_their_own_rule()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        Assert.Equal(HttpStatusCode.Created, (await t.Admin.Post($"/api/v1/core/users/{t.MakerId}/role-assignments",
            new { roleId = t.ApproverRoleId, scope = new { v = 1, all = true } })).Status);
        await t.ApproveAllPendingAsync(t.Admin2);

        var maker = await t.SignInAsync(Api, "maker");
        await maker.StepUp(TenantScenario.NewPassword);
        var id = (await maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId = t.LegalEntityId,
            value = RoundingValue(), effectiveFrom = "2027-01-01" })).Id;
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id}/submit"), HttpStatusCode.OK);
        Assert.Empty((await maker.Get("/api/v1/wf/tasks")).Data.GetProperty("items").EnumerateArray()); // the maker gets no task
        var self = await maker.Post($"/api/v1/core/rules/versions/{id}/approve");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "SELF_APPROVAL_FORBIDDEN"), (self.Status, self.ErrorCode));
    }

    [SkippableFact]
    public async Task Revoking_a_role_takes_effect_on_the_next_request()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");
        Assert.Equal(HttpStatusCode.OK, (await maker.Get("/api/v1/core/rules/definitions")).Status);
        var aid = (await t.Admin.Get($"/api/v1/core/users/{t.MakerId}/role-assignments")).Data[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await t.Admin.Delete($"/api/v1/core/users/{t.MakerId}/role-assignments/{aid}")).Status);
        Assert.Equal("FORBIDDEN", (await maker.Get("/api/v1/core/rules/definitions")).ErrorCode);
    }

    [SkippableFact]
    public async Task Unauthenticated_and_forged_requests_get_401_envelopes()
    {
        Skip.IfNot(db.Available, Skip_);
        var anon = Anonymous();
        var r = await anon.Get("/api/v1/core/rules/definitions");
        Assert.Equal((HttpStatusCode.Unauthorized, "UNAUTHORIZED"), (r.Status, r.ErrorCode));
        anon.AccessToken = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Get("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().Get("/health/live")).Status);
    }

    [SkippableFact]
    public async Task Wrong_tenant_user_or_password_look_identical_and_repeated_failures_lock_the_account()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var u = Anonymous();
        var noTenant = await u.Login("NO_SUCH_TENANT", "maker", "whatever-123456");
        var noUser = await u.Login(t.Code, "nobody", "whatever-123456");
        var badPw = await u.Login(t.Code, "maker", "whatever-123456");
        Assert.All(new[] { noTenant, noUser, badPw }, x => Assert.Equal((HttpStatusCode.Unauthorized, "AUTH_INVALID_CREDENTIALS"), (x.Status, x.ErrorCode)));
        Assert.Equal(noTenant.Body.GetProperty("error").GetProperty("message").GetString(), badPw.Body.GetProperty("error").GetProperty("message").GetString());

        for (var i = 0; i < 4; i++) await u.Login(t.Code, "maker", "whatever-123456"); // 5 failures in total
        var locked = await u.Login(t.Code, "maker", TenantScenario.Password);           // correct password, but locked out
        Assert.Equal((HttpStatusCode.Forbidden, "AUTH_ACCOUNT_LOCKED"), (locked.Status, locked.ErrorCode));
    }

    [SkippableFact]
    public async Task Refresh_tokens_rotate_and_a_replayed_token_revokes_the_session()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");
        var first = maker.RefreshCookie!;
        var r1 = await maker.Post("/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, r1.Status);
        var second = maker.RefreshCookie!;
        Assert.NotEqual(first, second);
        maker.AccessToken = r1.Data.GetProperty("accessToken").GetString();
        Assert.Equal(HttpStatusCode.OK, (await maker.Get("/api/v1/auth/me")).Status);

        var thief = Anonymous();
        thief.RefreshCookie = first;                                     // replay of the rotated-away token
        Assert.Equal("AUTH_REFRESH_REUSED", (await thief.Post("/api/v1/auth/refresh")).ErrorCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await maker.Post("/api/v1/auth/refresh")).Status); // whole session revoked
        Assert.Equal(HttpStatusCode.Unauthorized, (await maker.Get("/api/v1/auth/me")).Status);
    }

    [SkippableFact]
    public async Task Forgotten_password_is_reset_by_a_one_time_e_mail_link_without_revealing_accounts()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var a = await t.SignInAsync(Api, "maker");
        var address = "maker@example.test";

        // Own preference for notification e-mails (ADR-062): on by default, the user turns it off and back on; never required for security mail.
        Assert.True((await TenantScenario.Ok(a.Get("/api/v1/auth/preferences"), HttpStatusCode.OK)).Data.GetProperty("notifyByEmail").GetBoolean());
        Assert.Equal("VALIDATION_ERROR", (await a.Put("/api/v1/auth/preferences", new { })).ErrorCode);
        await TenantScenario.Ok(a.Put("/api/v1/auth/preferences", new { notifyByEmail = false }), HttpStatusCode.OK);
        Assert.False((await TenantScenario.Ok(a.Get("/api/v1/auth/preferences"), HttpStatusCode.OK)).Data.GetProperty("notifyByEmail").GetBoolean());
        var anon = Anonymous();

        // Unknown user and wrong tenant get the same answer as a real one, and no mail.
        var unknown = await anon.Post("/api/v1/auth/password/forgot", new { tenantCode = t.Code, userName = "nobody" });
        var wrongTenant = await anon.Post("/api/v1/auth/password/forgot", new { tenantCode = "NOPE", userName = "maker" });
        var real = await anon.Post("/api/v1/auth/password/forgot", new { tenantCode = t.Code, userName = "maker" });
        Assert.All(new[] { unknown, wrongTenant, real }, x => Assert.Equal(HttpStatusCode.OK, x.Status));
        Assert.Equal(unknown.Data.ToString(), real.Data.ToString());
        var mails = Api.Mail.To(address);
        Assert.Single(mails);
        // A second request within a minute sends nothing new.
        await anon.Post("/api/v1/auth/password/forgot", new { tenantCode = t.Code, userName = "maker" });
        Assert.Single(Api.Mail.To(address));

        var link = System.Text.RegularExpressions.Regex.Match(mails[0].Body, @"https://erp\.example\.test/auth/reset-password\?tenant=([^&]+)&token=(\S+)");
        Assert.True(link.Success, mails[0].Body);
        var token = link.Groups[2].Value;

        Assert.Equal("AUTH_RESET_TOKEN_INVALID", (await anon.Post("/api/v1/auth/password/reset",
            new { tenantCode = t.Code, token = token + "x", newPassword = "Reset-pass-2027!" })).ErrorCode);
        Assert.Equal("AUTH_RESET_TOKEN_INVALID", (await anon.Post("/api/v1/auth/password/reset",
            new { tenantCode = "NOPE", token, newPassword = "Reset-pass-2027!" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await anon.Post("/api/v1/auth/password/reset", new { tenantCode = t.Code, token, newPassword = "short" })).ErrorCode);
        // A failed attempt does not burn the token.
        Assert.Equal(HttpStatusCode.OK, (await anon.Post("/api/v1/auth/password/reset",
            new { tenantCode = t.Code, token, newPassword = "Reset-pass-2027!" })).Status);

        // Every existing session is gone, the old password no longer works, the new one does, the link works once.
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.Get("/api/v1/auth/me")).Status);
        Assert.Equal("AUTH_INVALID_CREDENTIALS", (await Anonymous().Login(t.Code, "maker", TenantScenario.NewPassword)).ErrorCode);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().Login(t.Code, "maker", "Reset-pass-2027!")).Status);
        Assert.Equal("AUTH_RESET_TOKEN_INVALID", (await anon.Post("/api/v1/auth/password/reset",
            new { tenantCode = t.Code, token, newPassword = "Another-pass-2027!" })).ErrorCode);

        // A locked account gets no link.
        Assert.Equal(HttpStatusCode.OK, (await t.Admin.Post($"/api/v1/core/users/{t.MakerId}/lock", new { locked = true })).Status);
        var before = Api.Mail.To(address).Count;
        await anon.Post("/api/v1/auth/password/forgot", new { tenantCode = t.Code, userName = "maker" });
        Assert.Equal(before, Api.Mail.To(address).Count);
    }

    [SkippableFact]
    public async Task Logout_password_change_and_locking_invalidate_access_tokens_immediately()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var a = await t.SignInAsync(Api, "maker");
        var b = new ApiUser(Api.CreateClient());
        await b.Login(t.Code, "maker", TenantScenario.NewPassword);       // a second session of the same user
        Assert.Equal(HttpStatusCode.OK, (await b.Get("/api/v1/auth/me")).Status);

        Assert.Equal(HttpStatusCode.OK, (await a.Post("/api/v1/auth/logout")).Status);
        Assert.Null(a.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.Get("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await b.Get("/api/v1/auth/me")).Status);       // other session unaffected

        Assert.Equal(HttpStatusCode.OK, (await t.Admin.Post($"/api/v1/core/users/{t.MakerId}/lock", new { locked = true })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.Get("/api/v1/auth/me")).Status);
        Assert.Equal("AUTH_ACCOUNT_LOCKED", (await Anonymous().Login(t.Code, "maker", TenantScenario.NewPassword)).ErrorCode);
    }

    [SkippableFact]
    public async Task A_role_marked_as_requiring_two_step_sign_in_blocks_its_holders_until_they_enrol()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var a = await t.SignInAsync(Api, "maker");
        var other = await t.SignInAsync(Api, "approver");
        Assert.Equal(HttpStatusCode.OK, (await a.Get("/api/v1/core/rules/definitions")).Status);
        Assert.False((await a.Get("/api/v1/auth/mfa")).Data.GetProperty("required").GetBoolean());

        // Only a role manager may mark a role; the maker cannot.
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Put($"/api/v1/core/roles/{t.MakerRoleId}/mfa-requirement", new { requiresMfa = true })).Status);
        await TenantScenario.Ok(t.Admin.Put($"/api/v1/core/roles/{t.MakerRoleId}/mfa-requirement", new { requiresMfa = true }), HttpStatusCode.OK);
        var roles = await t.Admin.Get("/api/v1/core/roles");
        Assert.Contains(roles.Data.EnumerateArray(), r => r.GetProperty("id").GetInt64() == t.MakerRoleId && r.GetProperty("requiresMfa").GetBoolean());

        // Holders are stopped on their very next request, except for account routes; holders of other roles are not affected.
        Assert.Equal("MFA_ENROLLMENT_REQUIRED", (await a.Get("/api/v1/core/rules/definitions")).ErrorCode);
        Assert.True((await a.Get("/api/v1/auth/mfa")).Data.GetProperty("required").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await other.Get("/api/v1/core/rules/definitions")).Status);

        var setup = await a.Post("/api/v1/auth/mfa/setup", new { password = TenantScenario.NewPassword });
        var secret = FromBase32(setup.Data.GetProperty("secret").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/api/v1/auth/mfa/enable", new { code = Now(secret) })).Status);
        Assert.Equal(HttpStatusCode.OK, (await a.Get("/api/v1/core/rules/definitions")).Status);
        // While the role requires it, it cannot be turned off.
        var next = LandBase.Platform.Identity.Totp.Code(secret, LandBase.Platform.Identity.Totp.StepAt(DateTime.UtcNow) + 1);
        Assert.Equal("MFA_REQUIRED_BY_ROLE", (await a.Post("/api/v1/auth/mfa/disable", new { password = TenantScenario.NewPassword, code = next })).ErrorCode);

        await TenantScenario.Ok(t.Admin.Put($"/api/v1/core/roles/{t.MakerRoleId}/mfa-requirement", new { requiresMfa = false }), HttpStatusCode.OK);
        Assert.False((await a.Get("/api/v1/auth/mfa")).Data.GetProperty("required").GetBoolean());
    }

    [SkippableFact]
    public async Task Two_step_sign_in_needs_a_fresh_code_and_can_be_reset_by_an_administrator()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var a = await t.SignInAsync(Api, "maker");
        Assert.Equal("AUTH_INVALID_CREDENTIALS", (await a.Post("/api/v1/auth/mfa/setup", new { password = "wrong-password" })).ErrorCode);
        var setup = await a.Post("/api/v1/auth/mfa/setup", new { password = TenantScenario.NewPassword });
        Assert.Equal(HttpStatusCode.OK, setup.Status);
        Assert.StartsWith("otpauth://totp/", setup.Data.GetProperty("otpAuthUri").GetString());
        var secret = FromBase32(setup.Data.GetProperty("secret").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().Login(t.Code, "maker", TenantScenario.NewPassword)).Status);   // not active until confirmed
        Assert.Equal("VALIDATION_ERROR", (await a.Post("/api/v1/auth/mfa/enable", new { code = "000000" == Now(secret) ? "111111" : "000000" })).ErrorCode);
        var enabled = await a.Post("/api/v1/auth/mfa/enable", new { code = Now(secret) });
        Assert.Equal(HttpStatusCode.OK, enabled.Status);
        var recovery = enabled.Data.GetProperty("recoveryCodes").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(10, recovery.Distinct().Count());
        var status = (await a.Get("/api/v1/auth/mfa")).Data;
        Assert.Equal((true, 10), (status.GetProperty("enabled").GetBoolean(), status.GetProperty("recoveryCodesLeft").GetInt32()));
        Assert.Equal(0, await RecoveryCodeInClearAsync(recovery[0]));   // only hashes are stored

        // lost phone, self-service: a recovery code signs in once (any case, with or without the dash)
        var rec = Anonymous();
        Assert.Equal(HttpStatusCode.OK, (await rec.Post("/api/v1/auth/login",
            new { tenantCode = t.Code, userName = "maker", password = TenantScenario.NewPassword, otpCode = recovery[0].Replace("-", "").ToLowerInvariant() })).Status);
        Assert.Equal("AUTH_MFA_FAILED", (await Anonymous().Post("/api/v1/auth/login",
            new { tenantCode = t.Code, userName = "maker", password = TenantScenario.NewPassword, otpCode = recovery[0] })).ErrorCode);
        Assert.Equal(9, (await a.Get("/api/v1/auth/mfa")).Data.GetProperty("recoveryCodesLeft").GetInt32());

        var u = Anonymous();
        Assert.Equal("AUTH_MFA_REQUIRED", (await u.Login(t.Code, "maker", TenantScenario.NewPassword)).ErrorCode);
        Assert.Equal("AUTH_INVALID_CREDENTIALS", (await u.Post("/api/v1/auth/login",
            new { tenantCode = t.Code, userName = "maker", password = "wrong-password", otpCode = Now(secret) })).ErrorCode);
        // the code used to enable is spent: the same step cannot sign in (replay); the next step can
        Assert.Equal("AUTH_MFA_FAILED", (await u.Post("/api/v1/auth/login",
            new { tenantCode = t.Code, userName = "maker", password = TenantScenario.NewPassword, otpCode = Now(secret) })).ErrorCode);
        var next = LandBase.Platform.Identity.Totp.Code(secret, LandBase.Platform.Identity.Totp.StepAt(DateTime.UtcNow) + 1);
        // new recovery codes need the password and a fresh code (the next step is accepted); the old ones stop working
        var regen = await a.Post("/api/v1/auth/mfa/recovery-codes", new { password = TenantScenario.NewPassword, code = next });
        Assert.Equal(HttpStatusCode.OK, regen.Status);
        Assert.Equal("AUTH_MFA_FAILED", (await Anonymous().Post("/api/v1/auth/login",
            new { tenantCode = t.Code, userName = "maker", password = TenantScenario.NewPassword, otpCode = recovery[1] })).ErrorCode);
        var fresh = regen.Data.GetProperty("recoveryCodes")[0].GetString();
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().Post("/api/v1/auth/login",
            new { tenantCode = t.Code, userName = "maker", password = TenantScenario.NewPassword, otpCode = fresh })).Status);

        // lost phone: an administrator resets it (ends the user's sessions); the user cannot reset their own
        var adminId = (await t.Admin.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        Assert.Equal("SOD_VIOLATION", (await t.Admin.Post($"/api/v1/core/users/{adminId}/mfa-reset")).ErrorCode);
        Assert.Equal(HttpStatusCode.OK, (await t.Admin.Post($"/api/v1/core/users/{t.MakerId}/mfa-reset")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.Get("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().Login(t.Code, "maker", TenantScenario.NewPassword)).Status);

        // forgotten password: the administrator sets a temporary one (policy checked); the user must change it, old sessions end
        var c = Anonymous();
        Assert.Equal(HttpStatusCode.OK, (await c.Login(t.Code, "maker", TenantScenario.NewPassword)).Status);
        var weak = await t.Admin.Post($"/api/v1/core/users/{t.MakerId}/password-reset", new { temporaryPassword = "short" });
        Assert.True(weak.ErrorCode == "VALIDATION_ERROR", weak.ToString());
        Assert.Equal("SOD_VIOLATION", (await t.Admin.Post($"/api/v1/core/users/{adminId}/password-reset", new { temporaryPassword = TenantScenario.Password })).ErrorCode);
        Assert.Equal(HttpStatusCode.OK, (await t.Admin.Post($"/api/v1/core/users/{t.MakerId}/password-reset", new { temporaryPassword = TenantScenario.Password })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Get("/api/v1/auth/me")).Status);
        Assert.Equal("AUTH_INVALID_CREDENTIALS", (await Anonymous().Login(t.Code, "maker", TenantScenario.NewPassword)).ErrorCode);
        var reset = Anonymous();
        Assert.True((await reset.Login(t.Code, "maker", TenantScenario.Password)).Data.GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal("PASSWORD_CHANGE_REQUIRED", (await reset.Get("/api/v1/core/rules/definitions")).ErrorCode);

        // colleague lookup: names only, at least two characters
        var found = await t.Admin.Get("/api/v1/core/user-directory?q=make");
        Assert.Contains(found.Data.EnumerateArray(), x => x.GetProperty("userName").GetString() == "maker");
        Assert.False(found.Data.EnumerateArray().First().TryGetProperty("email", out _));
        Assert.Equal(0, (await t.Admin.Get("/api/v1/core/user-directory?q=m")).Data.GetArrayLength());
        // names of saved choices by id (internal users only; junk ids ignored)
        var named = await t.Admin.Get($"/api/v1/core/user-directory?ids={t.MakerId},abc,999999999");
        Assert.Equal("maker", named.Data.EnumerateArray().Single().GetProperty("userName").GetString());
        Assert.False(named.Data.EnumerateArray().Single().TryGetProperty("email", out _));
    }

    private async Task<int> RecoveryCodeInClearAsync(string code)
    {
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(db.AdminDbConnectionString);
        return await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, "SELECT COUNT(*) FROM core.AppUser WHERE MfaRecoveryJson LIKE @p", new { p = "%" + code.Replace("-", "") + "%" });
    }

    private static string Now(byte[] secret) => LandBase.Platform.Identity.Totp.Code(secret, LandBase.Platform.Identity.Totp.StepAt(DateTime.UtcNow));

    private static byte[] FromBase32(string s)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in s)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return [.. bytes];
    }

    [SkippableFact]
    public async Task First_login_is_limited_to_changing_the_password()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var u = Anonymous();
        await u.Login(t.Code, "maker", TenantScenario.Password);
        Assert.Equal("PASSWORD_CHANGE_REQUIRED", (await u.Get("/api/v1/core/rules/definitions")).ErrorCode);
        Assert.Equal(HttpStatusCode.OK, (await u.Get("/api/v1/auth/me")).Status);
        var weak = await u.Post("/api/v1/auth/change-password", new { currentPassword = TenantScenario.Password, newPassword = "short" });
        Assert.Equal("VALIDATION_ERROR", weak.ErrorCode);
        await u.ChangePassword(TenantScenario.Password, TenantScenario.NewPassword);
        Assert.Equal(HttpStatusCode.OK, (await u.Get("/api/v1/core/rules/definitions")).Status);
    }

    [SkippableFact]
    public async Task Legal_entity_header_is_checked_against_memberships()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");
        maker.LegalEntityHeader = (t.LegalEntityId + 1000).ToString();
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", (await maker.Get("/api/v1/core/rules/definitions")).ErrorCode);
        maker.LegalEntityHeader = "ALL";
        Assert.Equal("LEGAL_ENTITY_FORBIDDEN", (await maker.Get("/api/v1/core/rules/definitions")).ErrorCode); // no group_view
        Assert.Equal("LEGAL_ENTITY_REQUIRED", (await maker.Post("/api/v1/core/rules/versions/1/submit")).ErrorCode);
        maker.LegalEntityHeader = t.LegalEntityId.ToString();
        Assert.Equal(HttpStatusCode.OK, (await maker.Get("/api/v1/core/rules/definitions")).Status);
    }

    [SkippableFact]
    public async Task Malformed_input_is_a_400_and_never_leaks_internals()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");
        var r = await maker.Send(HttpMethod.Post, "/api/v1/core/rules/versions", null, "{ not json");
        Assert.Equal((HttpStatusCode.BadRequest, "VALIDATION_ERROR"), (r.Status, r.ErrorCode));
        Assert.DoesNotContain("Exception", r.Body.ToString());
        var scope = await t.Admin.Post($"/api/v1/core/users/{t.MakerId}/role-assignments", new { roleId = t.MakerRoleId, scope = new { v = 1 } });
        Assert.Equal("VALIDATION_ERROR", scope.ErrorCode);
    }

    [SkippableFact]
    public async Task Permission_catalogue_is_synchronised_from_code()
    {
        Skip.IfNot(db.Available, Skip_);
        _ = Api.Services; // start the host
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        var codes = (await conn.QueryAsync<string>("SELECT PermissionCode FROM core.Permission")).ToHashSet();
        Assert.All(PlatformPermissions.All(), p => Assert.Contains(p.Code, codes));
        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT HumanOnly FROM core.Permission WHERE PermissionCode = 'core.rule.approve'"));
    }
}
