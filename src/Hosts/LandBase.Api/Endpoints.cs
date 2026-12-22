using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI;
using LandBase.Platform.AI.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Documents;
using LandBase.Platform.Identity;
using LandBase.Platform.Notifications;
using LandBase.Platform.Rules;
using LandBase.Platform.Workflow;
using LandBase.SharedKernel;

namespace LandBase.Api;

internal static class Envelope
{
    public static IResult Ok<T>(HttpContext http, T data) => Results.Ok(ApiResponse<T>.Ok(data, http.TraceIdentifier));
    public static IResult Created<T>(HttpContext http, string location, T data) => Results.Created(location, ApiResponse<T>.Ok(data, http.TraceIdentifier));
}

/// <summary>/api/v1/auth and /api/v1/security (06 §3.1). The refresh token travels only in an HttpOnly, Secure, SameSite=Strict cookie.</summary>
internal static class AuthEndpoints
{
    public const string RefreshCookie = "lb_rt";
    private const string CookiePath = "/api/v1/auth";

    public sealed record PreferencesBody(bool? NotifyByEmail);
    public sealed record LoginBody(string TenantCode, string UserName, string Password, string? OtpCode = null);
    public sealed record ForgotPasswordBody(string? TenantCode, string? UserName);
    public sealed record ResetWithTokenBody(string? TenantCode, string? Token, string? NewPassword);
    public sealed record MfaCodeBody(string Code);
    public sealed record MfaDisableBody(string Password, string Code);
    public sealed record TokenResponse(string AccessToken, DateTime ExpiresAt, bool MustChangePassword);
    public sealed record ChangePasswordBody(string CurrentPassword, string NewPassword);
    public sealed record StepUpBody(string Password);
    public sealed record SignInOptionsResponse(bool TenantCodeRequired, string? TenantName, bool QrLoginEnabled);
    public sealed record QrStartBody(string? TenantCode);
    public sealed record QrPollBody(string? PollSecret);
    public sealed record QrCodeBody(string? Code);
    public sealed record QrApproveBody(string? Code, int? MatchNumber);
    public sealed record QrStartResponse(string Code, string PollSecret, int MatchNumber, DateTime ExpiresAt, int ExpiresInSeconds);
    public sealed record QrPollResponse(string Status, TokenResponse? Login);
    public sealed record MeResponse(long UserId, long TenantId, string UserType, bool IsTenantAdmin, IReadOnlyList<long> WorkingLegalEntityIds,
        IReadOnlyList<string> Permissions, DateTime? StepUpUntil);

    public static void Map(WebApplication app)
    {
        var auth = app.MapGroup("/api/v1/auth");
        auth.MapPost("/login", async (LoginBody body, HttpContext http, AuthService svc) =>
        {
            var t = await svc.LoginAsync(new LoginRequest(body.TenantCode ?? "", body.UserName ?? "", body.Password ?? "",
                http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(), body.OtpCode), http.RequestAborted);
            SetRefreshCookie(http, t);
            return Envelope.Ok(http, new TokenResponse(t.AccessToken, t.AccessTokenExpiresAt, t.MustChangePassword));
        }).AllowAnonymous().RequireRateLimiting("auth");

        auth.MapPost("/refresh", async (HttpContext http, AuthService svc) =>
        {
            var t = await svc.RefreshAsync(http.Request.Cookies[RefreshCookie] ?? "", http.RequestAborted);
            SetRefreshCookie(http, t);
            return Envelope.Ok(http, new TokenResponse(t.AccessToken, t.AccessTokenExpiresAt, t.MustChangePassword));
        }).AllowAnonymous().RequireRateLimiting("auth");

        // Self-service password reset (ADR-055): same answer whether or not the account exists.
        auth.MapPost("/password/forgot", async (ForgotPasswordBody body, HttpContext http, AuthService svc) =>
        {
            await svc.ForgotPasswordAsync(body.TenantCode ?? "", body.UserName ?? "", http.Connection.RemoteIpAddress?.ToString(), http.RequestAborted);
            return Envelope.Ok(http, new { accepted = true });
        }).AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/password/reset", async (ResetWithTokenBody body, HttpContext http, AuthService svc) =>
        {
            await svc.ResetPasswordWithTokenAsync(body.TenantCode ?? "", body.Token ?? "", body.NewPassword ?? "", http.RequestAborted);
            return Envelope.Ok(http, new { reset = true });
        }).AllowAnonymous().RequireRateLimiting("auth");

        // ADR-128: what the anonymous sign-in screen needs to know about this address (tenant field shown or not, the tenant's display name).
        auth.MapGet("/options", async (HttpContext http, AuthService svc) =>
        {
            var (required, name) = await svc.SignInOptionsAsync(http.RequestAborted);
            return Envelope.Ok(http, new SignInOptionsResponse(required, name, true));
        }).AllowAnonymous().RequireRateLimiting("auth-poll");

        // ADR-128: QR sign-in. Computer side (anonymous): start shows a code in a QR, poll (with the secret only this browser holds) collects the
        // session once a signed-in phone approved; the refresh token is set as a cookie exactly like a password sign-in.
        auth.MapPost("/qr/start", async (QrStartBody? body, HttpContext http, AuthService svc) =>
        {
            var r = await svc.QrStartAsync(body?.TenantCode, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(),
                http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            return Envelope.Ok(http, new QrStartResponse(r.Code, r.PollSecret, r.MatchNumber, r.ExpiresAt, r.ExpiresInSeconds));
        }).AllowAnonymous().RequireRateLimiting("qr-start");
        auth.MapPost("/qr/poll", async (QrPollBody body, HttpContext http, AuthService svc) =>
        {
            var r = await svc.QrPollAsync(body.PollSecret, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(),
                http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            if (r.Tokens is not { } t) return Envelope.Ok(http, new QrPollResponse(r.Status, null));
            SetRefreshCookie(http, t);
            return Envelope.Ok(http, new QrPollResponse(r.Status, new TokenResponse(t.AccessToken, t.AccessTokenExpiresAt, t.MustChangePassword)));
        }).AllowAnonymous().RequireRateLimiting("auth-poll");
        auth.MapPost("/qr/cancel", async (QrPollBody body, HttpContext http, AuthService svc) =>
            Envelope.Ok(http, new { status = await svc.QrCancelAsync(body.PollSecret, http.RequestAborted) })).AllowAnonymous().RequireRateLimiting("auth-poll");
        // Phone side (signed in): open the request, then approve with the number shown on the computer, or refuse it.
        auth.MapPost("/qr/scan", async (QrCodeBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
            Envelope.Ok(http, await svc.QrScanAsync(Principal(me), body.Code, http.RequestAborted))).RequireRateLimiting("auth");
        auth.MapPost("/qr/approve", async (QrApproveBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            if (body.MatchNumber is not { } n) throw ValidationException.For("matchNumber", "Chọn số hiển thị trên máy tính.");
            await svc.QrApproveAsync(Principal(me), body.Code, n, http.RequestAborted);
            return Envelope.Ok(http, new { approved = true });
        }).RequireRateLimiting("auth");
        auth.MapPost("/qr/reject", async (QrCodeBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            await svc.QrRejectAsync(Principal(me), body.Code, http.RequestAborted);
            return Envelope.Ok(http, new { rejected = true });
        }).RequireRateLimiting("auth");

        auth.MapPost("/logout", async (HttpContext http, AuthService svc) =>
        {
            await svc.LogoutAsync(http.Request.Cookies[RefreshCookie], http.RequestAborted);
            http.Response.Cookies.Delete(RefreshCookie, new CookieOptions { Path = CookiePath, Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict });
            return Envelope.Ok(http, new { loggedOut = true });
        }).AllowAnonymous();

        auth.MapGet("/me", (HttpContext http, ICurrentUser me, PermissionChecker checker) =>
            Envelope.Ok(http, new MeResponse(me.UserId, me.TenantId, me.UserType, me.IsTenantAdmin, me.LegalEntityIds, checker.EffectivePermissions(),
                me.StepUpUntil)));

        auth.MapPost("/change-password", async (ChangePasswordBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            var t = await svc.ChangePasswordAsync(Principal(me), body.CurrentPassword ?? "", body.NewPassword ?? "", http.RequestAborted);
            return Envelope.Ok(http, new TokenResponse(t.AccessToken, t.AccessTokenExpiresAt, false));
        });

        // Own preferences (ADR-062): notification e-mails on / off.
        auth.MapGet("/preferences", async (HttpContext http, AuthService svc, ICurrentUser me) =>
            Envelope.Ok(http, new { notifyByEmail = await svc.NotifyByEmailAsync(Principal(me), http.RequestAborted) }));
        auth.MapPut("/preferences", async (PreferencesBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            if (body.NotifyByEmail is not { } v) throw ValidationException.For("notifyByEmail", "Bắt buộc.");
            await svc.SetNotifyByEmailAsync(Principal(me), v, http.RequestAborted);
            return Envelope.Ok(http, new { notifyByEmail = v });
        });

        // Two-step sign-in with an authenticator app (TOTP, ADR-047): setup needs the password, enabling needs a current code.
        auth.MapGet("/mfa", async (HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            var (enabled, left) = await svc.MfaStatusAsync(Principal(me), http.RequestAborted);
            var required = await svc.MfaRequiredByRoleAsync(me.TenantId, me.UserId);
            return Envelope.Ok(http, new { enabled, recoveryCodesLeft = left, required });
        });
        auth.MapPost("/mfa/setup", async (StepUpBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
            Envelope.Ok(http, await svc.MfaSetupAsync(Principal(me), body.Password ?? "", http.RequestAborted))).RequireRateLimiting("auth");
        auth.MapPost("/mfa/enable", async (MfaCodeBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            var codes = await svc.MfaEnableAsync(Principal(me), body.Code ?? "", http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            return Envelope.Ok(http, new { enabled = true, recoveryCodes = codes });
        }).RequireRateLimiting("auth");
        // New one-time recovery codes; the old ones stop working (ADR-054). Shown once, never cached.
        auth.MapPost("/mfa/recovery-codes", async (MfaDisableBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            var codes = await svc.MfaRegenerateRecoveryCodesAsync(Principal(me), body.Password ?? "", body.Code ?? "", http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            return Envelope.Ok(http, new { recoveryCodes = codes });
        }).RequireRateLimiting("auth");
        auth.MapPost("/mfa/disable", async (MfaDisableBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
        {
            await svc.MfaDisableAsync(Principal(me), body.Password ?? "", body.Code ?? "", http.RequestAborted);
            return Envelope.Ok(http, new { enabled = false });
        }).RequireRateLimiting("auth");

        app.MapPost("/api/v1/security/step-up", async (StepUpBody body, HttpContext http, AuthService svc, ICurrentUser me) =>
            Envelope.Ok(http, new { until = await svc.StepUpAsync(Principal(me), body.Password ?? "", http.RequestAborted) }))
            .RequireRateLimiting("auth");
    }

    private static SessionPrincipal Principal(ICurrentUser me) =>
        new(me.TenantId, me.UserId, me.SessionId, me.UserType, me.IsTenantAdmin, false, me.StepUpUntil);

    private static void SetRefreshCookie(HttpContext http, IssuedTokens t)
    {
        if (t.RefreshToken is null) return;
        http.Response.Cookies.Append(RefreshCookie, t.RefreshToken, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = CookiePath, Expires = t.RefreshTokenExpiresAt, IsEssential = true,
        });
    }
}

/// <summary>/api/v1/core – organisation and access administration (06 §3.2).</summary>
internal static class CoreEndpoints
{
    public sealed record LockBody(bool Locked);
    public sealed record ResetPasswordBody(string TemporaryPassword);
    public sealed record RoleMfaBody(bool RequiresMfa);

    public static void Map(WebApplication app)
    {
        var core = app.MapGroup("/api/v1/core");
        core.MapGet("/legal-entities", async (HttpContext http, AccessAdministration a) => Envelope.Ok(http, await a.ListLegalEntitiesAsync()));
        core.MapPost("/legal-entities", async (CreateLegalEntityRequest body, HttpContext http, AccessAdministration a) =>
        {
            var id = await a.CreateLegalEntityAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/legal-entities/{id}", new { id });
        });
        // ADR-103: edit a legal entity (core.legalentity.manage: critical, fresh step-up; RowVersion; audited before/after).
        core.MapGet("/legal-entities/{id:long}", async (long id, HttpContext http, AccessAdministration a) => Envelope.Ok(http, await a.GetLegalEntityAsync(id)));
        core.MapPut("/legal-entities/{id:long}", async (long id, UpdateLegalEntityRequest body, HttpContext http, AccessAdministration a) =>
            Envelope.Ok(http, await a.UpdateLegalEntityAsync(id, body, http.RequestAborted)));
        // ADR-103: read-only activity log (core.audit.view).
        core.MapGet("/audit-log", async (DateOnly? from, DateOnly? to, long? userId, string? entityName, long? entityId, string? action,
            int? page, int? pageSize, HttpContext http, AuditLogViewer v) =>
            Envelope.Ok(http, await v.ListAsync(new AuditLogQuery(from, to, userId, entityName, entityId, action, page ?? 1, pageSize ?? 50),
                http.RequestAborted)));
        core.MapGet("/audit-log/{id:long}", async (long id, HttpContext http, AuditLogViewer v) => Envelope.Ok(http, await v.GetAsync(id, http.RequestAborted)));
        core.MapGet("/me/legal-entities", async (HttpContext http, AccessAdministration a) => Envelope.Ok(http, await a.MyLegalEntitiesAsync()));

        core.MapGet("/users", async (HttpContext http, UserAdministration u) => Envelope.Ok(http, await u.ListAsync()));
        // Colleague lookup (name only) for any internal user, e.g. to choose the delegate of one's approvals.
        // ?ids=1,2 returns the names of saved choices (internal users only, at most 50).
        core.MapGet("/user-directory", async (string? q, string? ids, HttpContext http, UserDirectory d) =>
            Envelope.Ok(http, (ids is null ? await d.SearchInternalAsync(q, http.RequestAborted)
                    : await d.NamesInternalAsync(ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(x => long.TryParse(x, out var v) ? v : 0).ToArray(), http.RequestAborted))
                .Select(u => new { u.Id, u.UserName, u.FullName })));
        core.MapPost("/users", async (CreateUserRequest body, HttpContext http, UserAdministration u) =>
        {
            var id = await u.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/users/{id}", new { id });
        });
        core.MapPost("/users/{id:long}/lock", async (long id, LockBody body, HttpContext http, UserAdministration u) =>
        {
            await u.SetLockedAsync(id, body.Locked, http.RequestAborted);
            return Envelope.Ok(http, new { id, body.Locked });
        });
        core.MapPost("/users/{id:long}/password-reset", async (long id, ResetPasswordBody body, HttpContext http, UserAdministration u) =>
        {
            await u.ResetPasswordAsync(id, body.TemporaryPassword ?? "", http.RequestAborted);
            return Envelope.Ok(http, new { id, mustChangePassword = true });
        });
        // A user's legal entities (L3 of 05 §1: X-Legal-Entity-Id must be one of them). Without this a user created before a legal entity existed –
        // e.g. the administrators made by LandBase.Migrator – could never work in it. Never on oneself (SoD); grants no permission by itself.
        core.MapGet("/users/{id:long}/legal-entities", async (long id, HttpContext http, UserAdministration u) =>
            Envelope.Ok(http, await u.ListLegalEntitiesAsync(id, http.RequestAborted)));
        core.MapPut("/users/{id:long}/legal-entities", async (long id, UserLegalEntitiesRequest body, HttpContext http, UserAdministration u) =>
            Envelope.Ok(http, await u.SetLegalEntitiesAsync(id, body, http.RequestAborted)));
        core.MapPost("/users/{id:long}/mfa-reset", async (long id, HttpContext http, UserAdministration u) =>
        {
            await u.ResetMfaAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, mfaEnabled = false });
        });

        core.MapGet("/permissions", (HttpContext http, AccessAdministration a) => Envelope.Ok(http, a.ListPermissions()));
        core.MapGet("/roles", async (HttpContext http, AccessAdministration a) => Envelope.Ok(http, await a.ListRolesAsync()));
        // ADR-058: mark a role as "requires two-step sign-in" (core.role.manage, which needs a fresh step-up).
        core.MapPut("/roles/{id:long}/mfa-requirement", async (long id, RoleMfaBody body, HttpContext http, AccessAdministration a) =>
        {
            await a.SetRoleMfaRequirementAsync(id, body.RequiresMfa, http.RequestAborted);
            return Envelope.Ok(http, new { id, body.RequiresMfa });
        });
        core.MapPost("/roles", async (CreateRoleRequest body, HttpContext http, AccessAdministration a) =>
        {
            var id = await a.CreateRoleAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/roles/{id}", new { id });
        });
        core.MapPut("/roles/{id:long}", async (long id, UpdateRoleRequest body, HttpContext http, AccessAdministration a) =>
        {
            await a.UpdateRoleAsync(id, body, http.RequestAborted);
            return Envelope.Ok(http, new { id });
        });
        core.MapGet("/users/{id:long}/role-assignments", async (long id, HttpContext http, AccessAdministration a) =>
            Envelope.Ok(http, await a.ListAssignmentsAsync(id)));
        core.MapPost("/users/{id:long}/role-assignments", async (long id, AssignBody body, HttpContext http, AccessAdministration a) =>
        {
            var r = await a.AssignRoleAsync(id, new AssignRoleRequest(body.RoleId, body.Scope.GetRawText(), body.ValidFrom, body.ValidTo), http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/users/{id}/role-assignments/{r.Id}", r);
        });
        core.MapDelete("/users/{id:long}/role-assignments/{aid:long}", async (long id, long aid, HttpContext http, AccessAdministration a) =>
        {
            await a.RevokeAssignmentAsync(id, aid, http.RequestAborted);
            return Envelope.Ok(http, new { id = aid, revoked = true });
        });
        // Partner API keys (ADR-069): the key is in the create answer only. Roles of the service account use /users/{serviceUserId}/role-assignments.
        core.MapGet("/api-clients", async (HttpContext http, ApiClientAdministration a) => Envelope.Ok(http, await a.ListAsync()));
        core.MapPost("/api-clients", async (CreateApiClientRequest body, HttpContext http, ApiClientAdministration a) =>
        {
            var r = await a.CreateAsync(body, http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            return Envelope.Created(http, $"/api/v1/core/api-clients/{r.Id}", r);
        });
        core.MapPost("/api-clients/{id:long}/revoke", async (long id, HttpContext http, ApiClientAdministration a) =>
        {
            await a.RevokeAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = "REVOKED" });
        });
        core.MapGet("/signing-authorities", async (long? userId, string? status, HttpContext http, SigningAuthorityService a) =>
            Envelope.Ok(http, await a.ListAsync(userId, status, http.RequestAborted)));
        core.MapGet("/signing-authorities/{id:long}", async (long id, HttpContext http, SigningAuthorityService a) =>
            Envelope.Ok(http, await a.GetAsync(id, http.RequestAborted)));
        core.MapPost("/signing-authorities", async (SigningAuthorityRequest body, HttpContext http, SigningAuthorityService a) =>
        {
            var r = await a.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/signing-authorities/{r.Id}", r);
        });
        core.MapPost("/signing-authorities/{id:long}/approve", async (long id, HttpContext http, SigningAuthorityService a) =>
            Envelope.Ok(http, await a.ApproveAsync(id, http.RequestAborted)));
        core.MapPost("/signing-authorities/{id:long}/revoke", async (long id, SigningAuthorityAction body, HttpContext http, SigningAuthorityService a) =>
            Envelope.Ok(http, await a.RevokeAsync(id, body, http.RequestAborted)));
    }

    public sealed record AssignBody(long RoleId, JsonElement Scope, DateOnly? ValidFrom, DateOnly? ValidTo);
}

/// <summary>/api/v1/core/rules – Business Rule Registry (06 §3.3).</summary>
internal static class RuleEndpoints
{
    public sealed record CreateVersionBody(string RuleCode, long? ScopeLegalEntityId, long? ScopeProjectId, long? ScopePropertyTypeId,
        string? ScopeTransactionKind, JsonElement Value, string? LegalReference, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? ChangeNote);
    public sealed record RejectBody(string Reason);
    public sealed record ApproveBody(string? Comment);
    public sealed record PreviewBody(string RuleCode, long? LegalEntityId, long? ProjectId, long? PropertyTypeId, string? TransactionKind, DateOnly BusinessDate);
    /// <summary>LD-060 simulation: input sets typed by the person and / or the last N live evaluations of the point (read-only).</summary>
    public sealed record SimulateBody(List<Dictionary<string, JsonElement>>? Inputs, int? LastN, long? LegalEntityId, long? ProjectId,
        long? PropertyTypeId, string? TransactionKind, DateOnly? BusinessDate);

    public static void Map(WebApplication app)
    {
        var r = app.MapGroup("/api/v1/core/rules");
        r.MapGet("/definitions", async (string? category, string? ownerModule, HttpContext http, RuleQueries q) =>
            Envelope.Ok(http, await q.DefinitionsAsync(category, ownerModule)));
        r.MapGet("/definitions/{ruleCode}", async (string ruleCode, HttpContext http, RuleQueries q) =>
        {
            var def = (await q.DefinitionsAsync(null, null)).FirstOrDefault(d => d.RuleCode == ruleCode)
                      ?? throw new NotFoundException("Quy tắc", ruleCode);
            return Envelope.Ok(http, new { definition = def, versions = await q.VersionsAsync(new RuleVersionFilter(ruleCode, null, null, null, null)) });
        });
        r.MapGet("/versions", async (string? ruleCode, string? status, long? scopeLegalEntityId, long? scopeProjectId, DateOnly? effectiveOn,
            HttpContext http, RuleQueries q) =>
            Envelope.Ok(http, await q.VersionsAsync(new RuleVersionFilter(ruleCode, status, scopeLegalEntityId, scopeProjectId, effectiveOn))));
        r.MapGet("/versions/{id:long}", async (long id, HttpContext http, RuleQueries q) => Envelope.Ok(http, await q.VersionAsync(id)));
        r.MapPost("/versions", async (CreateVersionBody b, HttpContext http, RuleAdministration admin) =>
        {
            if (b.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) throw ValidationException.For("value", "Bắt buộc nhập giá trị quy tắc.");
            var id = await admin.CreateDraftAsync(new CreateRuleVersionRequest(b.RuleCode,
                new RuleScope(b.ScopeLegalEntityId, b.ScopeProjectId, b.ScopePropertyTypeId, b.ScopeTransactionKind), b.Value.GetRawText(),
                b.EffectiveFrom, b.EffectiveTo, b.LegalReference, b.ChangeNote), http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/rules/versions/{id}", new { id });
        });
        r.MapPost("/versions/{id:long}/submit", async (long id, HttpContext http, RuleAdministration a) =>
        {
            await a.SubmitAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = RuleStatus.PendingApproval });
        });
        // Shortcuts for the caller's pending workflow task on the version (06 §1.8); status stays PENDING_APPROVAL while levels remain.
        r.MapPost("/versions/{id:long}/approve", async (long id, ApproveBody? body, HttpContext http, RuleAdministration a) =>
            Envelope.Ok(http, new { id, status = await a.ApproveAsync(id, body?.Comment, http.RequestAborted) }));
        r.MapPost("/versions/{id:long}/reject", async (long id, RejectBody body, HttpContext http, RuleAdministration a) =>
            Envelope.Ok(http, new { id, status = await a.RejectAsync(id, body.Reason, http.RequestAborted) }));
        r.MapPost("/versions/{id:long}/retire", async (long id, HttpContext http, RuleAdministration a) =>
        {
            await a.RetireAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = RuleStatus.Retired });
        });
        r.MapPost("/evaluate-preview", async (PreviewBody b, HttpContext http, RuleQueries q) =>
            Envelope.Ok(http, await q.PreviewAsync(b.RuleCode, new RuleScope(b.LegalEntityId, b.ProjectId, b.PropertyTypeId, b.TransactionKind),
                b.BusinessDate, http.RequestAborted)));
        r.MapGet("/coverage", async (long? legalEntityId, long? projectId, DateOnly? onDate, HttpContext http, RuleQueries q, IClock clock) =>
            Envelope.Ok(http, await q.CoverageGapsAsync(new RuleScope(legalEntityId, projectId), onDate ?? clock.BusinessToday, http.RequestAborted)));
        r.MapGet("/evaluations", async (string entityType, long entityId, HttpContext http, RuleQueries q) =>
            Envelope.Ok(http, await q.EvaluationsAsync(entityType, entityId)));

        // Business Rule Engine (LD-060, ADR-123): extension points, simulation of a rule set version, append-only evaluation log.
        r.MapGet("/extension-points", (HttpContext http, LandBase.Platform.Rules.Engine.RuleEngineAdministration a) => Envelope.Ok(http, a.ExtensionPoints()));
        r.MapPost("/versions/{id:long}/simulate", async (long id, SimulateBody b, HttpContext http, LandBase.Platform.Rules.Engine.RuleEngineAdministration a) =>
        {
            var inputs = b.Inputs?.Select(i => (IReadOnlyDictionary<string, object?>)i.ToDictionary(kv => kv.Key,
                kv => LandBase.Platform.Rules.Engine.RuleEngineAdministration.Value(kv.Value), StringComparer.OrdinalIgnoreCase)).ToList();
            var scope = b.LegalEntityId is null && b.ProjectId is null && b.PropertyTypeId is null && b.TransactionKind is null ? null
                : new RuleScope(b.LegalEntityId, b.ProjectId, b.PropertyTypeId, b.TransactionKind);
            return Envelope.Ok(http, await a.SimulateVersionAsync(id, new LandBase.Platform.Rules.Engine.RuleSimulationRequest(inputs, b.LastN, scope,
                b.BusinessDate), http.RequestAborted));
        });
        r.MapGet("/engine-evaluations", async (string? extensionPoint, long? versionId, string? mode, int? top, HttpContext http,
            LandBase.Platform.Rules.Engine.RuleEngineAdministration a) =>
            Envelope.Ok(http, await a.EvaluationsAsync(extensionPoint, versionId, mode, top ?? 100)));
    }
}

/// <summary>/api/v1/wf – approval engine (06 §3.4).</summary>
internal static class WorkflowEndpoints
{
    public sealed record ReassignBody(long ToUserId, string? Reason);
    public sealed record ActBody(string Action, string? Comment, long? DelegateToUserId, string? RowVersion);
    public sealed record CancelBody(string? Comment);

    public static void Map(WebApplication app)
    {
        var wf = app.MapGroup("/api/v1/wf");
        wf.MapGet("/document-types", (HttpContext http, WorkflowAdministration a) => Envelope.Ok(http, a.DocumentTypes()));
        wf.MapGet("/definitions", async (string? documentType, bool? includeInactive, HttpContext http, WorkflowAdministration a) =>
            Envelope.Ok(http, await a.ListDefinitionsAsync(documentType, includeInactive ?? false)));
        wf.MapGet("/definitions/{id:long}", async (long id, HttpContext http, WorkflowAdministration a) => Envelope.Ok(http, await a.GetDefinitionAsync(id)));
        wf.MapPost("/definitions", async (DefinitionInput body, HttpContext http, WorkflowAdministration a) =>
        {
            var id = await a.SaveDefinitionAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/wf/definitions/{id}", new { id });
        });
        wf.MapPost("/definitions/{id:long}/deactivate", async (long id, HttpContext http, WorkflowAdministration a) =>
        {
            await a.DeactivateDefinitionAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, isActive = false });
        });

        wf.MapGet("/tasks", async (string? box, string? documentType, int? page, int? pageSize, HttpContext http, WorkflowQueries q) =>
            Envelope.Ok(http, await q.MyTasksAsync(box, documentType, page ?? 1, pageSize ?? 20)));
        wf.MapPost("/tasks/{taskId:long}/act", async (long taskId, ActBody body, HttpContext http, WorkflowEngine engine, WorkflowQueries q) =>
        {
            var instanceId = await engine.ActAsync(taskId, new WorkflowActRequest(body.Action, body.Comment, body.DelegateToUserId, body.RowVersion),
                http.RequestAborted);
            return Envelope.Ok(http, await q.GetInstanceAsync(instanceId, http.RequestAborted));
        });
        wf.MapPost("/tasks/{taskId:long}/reassign", async (long taskId, ReassignBody body, HttpContext http, WorkflowEngine engine) =>
            Envelope.Ok(http, new { id = await engine.ReassignTaskAsync(taskId, body.ToUserId, body.Reason, http.RequestAborted) }));
        wf.MapGet("/instances/{id:long}", async (long id, HttpContext http, WorkflowQueries q) => Envelope.Ok(http, await q.GetInstanceAsync(id)));
        wf.MapPost("/instances/{id:long}/cancel", async (long id, CancelBody? body, HttpContext http, WorkflowEngine engine) =>
        {
            await engine.CancelAsync(id, body?.Comment, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = "CANCELLED" });
        });
        wf.MapGet("/documents/{documentType}/{documentId:long}", async (string documentType, long documentId, HttpContext http, WorkflowQueries q) =>
            Envelope.Ok(http, await q.GetLatestForDocumentAsync(documentType, documentId, http.RequestAborted)));

        wf.MapGet("/delegations", async (string? box, HttpContext http, WorkflowAdministration a) =>
            Envelope.Ok(http, await a.ListDelegationsAsync(string.Equals(box, "all", StringComparison.OrdinalIgnoreCase))));
        wf.MapPost("/delegations", async (DelegationInput body, HttpContext http, WorkflowAdministration a) =>
        {
            var id = await a.CreateDelegationAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/wf/delegations/{id}", new { id });
        });
        wf.MapPost("/delegations/{id:long}/cancel", async (long id, HttpContext http, WorkflowAdministration a) =>
        {
            await a.CancelDelegationAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = "CANCELLED" });
        });
    }
}

/// <summary>/api/v1/me/notifications – the caller's in-app notifications.</summary>
internal static class NotificationEndpoints
{
    public static void Map(WebApplication app)
    {
        var n = app.MapGroup("/api/v1/me/notifications");
        n.MapGet("", async (bool? unreadOnly, int? take, HttpContext http, NotificationInbox inbox) =>
        {
            var (items, unread) = await inbox.ListAsync(unreadOnly ?? false, take ?? 50);
            return Envelope.Ok(http, new { items, unread });
        });
        n.MapPost("/{id:long}/read", async (long id, HttpContext http, NotificationInbox inbox) =>
        {
            await inbox.MarkReadAsync(id);
            return Envelope.Ok(http, new { id, read = true });
        });
        n.MapPost("/read-all", async (HttpContext http, NotificationInbox inbox) => Envelope.Ok(http, new { updated = await inbox.MarkAllReadAsync() }));
        NotificationStreamEndpoint.Map(n); // ADR-071: Server-Sent Events
    }
}

/// <summary>/api/v1/doc (06 §3.4). Uploads are multipart/form-data (field "file" + metadata fields); downloads only through signed links.</summary>
internal static class DocumentEndpoints
{
    public static void Map(WebApplication app, DocumentOptions options)
    {
        var d = app.MapGroup("/api/v1/doc");
        var bodyLimit = new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(options.MaxFileBytes + 1024 * 1024);

        d.MapGet("/documents", async (string? category, string? search, int? page, int? pageSize, HttpContext http, DocumentService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new DocumentListQuery(category, search, page ?? 1, pageSize ?? 50))));

        d.MapGet("/documents/{id:long}", async (long id, HttpContext http, DocumentService svc) => Envelope.Ok(http, await svc.GetAsync(id)));

        d.MapPost("/documents", async (HttpContext http, DocumentService svc) =>
        {
            var (form, file) = await ReadFormAsync(http);
            var doc = await svc.UploadAsync(new UploadRequest(form["title"].ToString(), form["category"].ToString(),
                form["confidentiality"].ToString(), NullIfEmpty(form["description"]), NullIfEmpty(form["changeNote"])),
                new FileUpload(file.FileName, file.Length, file.OpenReadStream()), http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/doc/documents/{doc.Id}", doc);
        }).DisableAntiforgery().WithMetadata(bodyLimit);

        d.MapPost("/documents/{id:long}/versions", async (long id, HttpContext http, DocumentService svc) =>
        {
            var (form, file) = await ReadFormAsync(http);
            var doc = await svc.AddVersionAsync(id, new FileUpload(file.FileName, file.Length, file.OpenReadStream()), NullIfEmpty(form["changeNote"]),
                http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/doc/documents/{doc.Id}", doc);
        }).DisableAntiforgery().WithMetadata(bodyLimit);

        d.MapGet("/documents/{id:long}/download-url", async (long id, int? version, HttpContext http, DocumentService svc) =>
            Envelope.Ok(http, await svc.IssueDownloadLinkAsync(id, version, http.RequestAborted)));

        // The signed link is the credential (5 minutes, bound to the user it was issued to); no bearer token, nothing cached.
        d.MapGet("/files/{token}", async (string token, HttpContext http, DocumentDownloads downloads) =>
        {
            var f = await downloads.OpenAsync(token, http.TraceIdentifier, http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            return Results.File(f.Content, f.ContentType, f.FileName, enableRangeProcessing: false);
        }).AllowAnonymous();

        // External share links (ADR-070): doc.document.share (sensitive, step-up); the token is in the creation response only.
        d.MapGet("/documents/{id:long}/share-links", async (long id, HttpContext http, DocumentService svc) =>
            Envelope.Ok(http, await svc.ListShareLinksAsync(id)));
        d.MapPost("/documents/{id:long}/share-links", async (long id, ShareLinkBody b, HttpContext http, DocumentService svc) =>
        {
            var link = await svc.CreateShareLinkAsync(id, new ShareLinkRequest(b.VersionNo, b.ExpiresInHours, b.MaxDownloads, b.Note), http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store"; // the token is shown once: never cached, never replayed by the idempotency store
            return Envelope.Created(http, $"/api/v1/doc/documents/{id}/share-links", link);
        });
        d.MapPost("/share-links/{linkId:long}/revoke", async (long linkId, HttpContext http, DocumentService svc) =>
            Envelope.Ok(http, await svc.RevokeShareLinkAsync(linkId, http.RequestAborted)));

        // Anonymous download through a share link: 404 for anything not servable (never says why), rate-limited per IP, nothing cached.
        app.MapGet(DocumentService.PublicSharePath + "{token}", async (string token, HttpContext http, PublicDocumentShares shares) =>
        {
            var f = await shares.OpenAsync(token, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(),
                http.TraceIdentifier, http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            return Results.File(f.Content, f.ContentType, f.FileName, enableRangeProcessing: false);
        }).AllowAnonymous().RequireRateLimiting("public-share");
    }

    public sealed record ShareLinkBody(int? VersionNo, int? ExpiresInHours, int? MaxDownloads, string? Note);

    private static string? NullIfEmpty(Microsoft.Extensions.Primitives.StringValues v) => string.IsNullOrWhiteSpace(v) ? null : v.ToString().Trim();

    private static async Task<(IFormCollection Form, IFormFile File)> ReadFormAsync(HttpContext http)
    {
        if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi tệp bằng multipart/form-data.");
        var form = await http.Request.ReadFormAsync(http.RequestAborted);
        if (form.Files.Count != 1 || form.Files[0].Name != "file") throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
        return (form, form.Files[0]);
    }
}

/// <summary>/api/v1/ai – assistant (read / suggest) and AI administration (06 §3.9, 09).</summary>
internal static class AiEndpoints
{
    public sealed record ContextBody(string Type, long Id);
    public sealed record ChatBody(long? ConversationId, string Message, ContextBody? Context, string? Channel, string? Agent);
    public sealed record EnabledBody(bool Enabled, string? Reason);
    public sealed record StatusBody(string Status);

    public static void Map(WebApplication app)
    {
        var ai = app.MapGroup("/api/v1/ai");

        // Non-streaming in slice 1; the reply says which tools were used and whether a fallback model answered.
        ai.MapPost("/chat", async (ChatBody b, HttpContext http, ChatService chat) =>
            Envelope.Ok(http, await chat.SendAsync(new ChatRequest(b.ConversationId, b.Message,
                b.Context is null ? null : new AiEntityRef(b.Context.Type, b.Context.Id), b.Channel, b.Agent), http.TraceIdentifier, http.RequestAborted)));
        // Whether AI drafts (ADR-072) can run for the caller now: screens hide the "draft" buttons otherwise. No reason is given.
        ai.MapGet("/drafts/availability", async (HttpContext http, IAiDrafter drafter) =>
            Envelope.Ok(http, new { available = await drafter.IsAvailableAsync(DataClass.Confidential, http.RequestAborted) }));
        ai.MapGet("/conversations", async (HttpContext http, ChatService chat) => Envelope.Ok(http, await chat.ListConversationsAsync()));
        ai.MapGet("/conversations/{id:long}/messages", async (long id, HttpContext http, ChatService chat) =>
            Envelope.Ok(http, await chat.MessagesAsync(id)));

        var admin = ai.MapGroup("/admin");
        admin.MapGet("/settings", async (HttpContext http, AiAdministration a) => Envelope.Ok(http, await a.GetSettingAsync()));
        admin.MapPut("/settings", async (EnabledBody b, HttpContext http, AiAdministration a) =>
            Envelope.Ok(http, await a.SetEnabledAsync(b.Enabled, b.Reason, http.RequestAborted)));
        admin.MapGet("/providers", async (HttpContext http, AiAdministration a) => Envelope.Ok(http, await a.ListProvidersAsync()));
        admin.MapPost("/providers", async (ProviderRequest b, HttpContext http, AiAdministration a) =>
        {
            var id = await a.CreateProviderAsync(b, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ai/admin/providers/{id}", new { id });
        });
        admin.MapGet("/models", async (HttpContext http, AiAdministration a) => Envelope.Ok(http, await a.ListModelsAsync()));
        admin.MapPost("/models", async (ModelRequest b, HttpContext http, AiAdministration a) =>
        {
            var id = await a.CreateModelAsync(b, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ai/admin/models/{id}", new { id });
        });
        admin.MapPut("/models/{id:long}/status", async (long id, StatusBody b, HttpContext http, AiAdministration a) =>
        {
            await a.SetModelStatusAsync(id, b.Status, http.RequestAborted);
            return Envelope.Ok(http, new { id, b.Status });
        });
        admin.MapGet("/profiles", async (HttpContext http, AiAdministration a) => Envelope.Ok(http, await a.ListProfilesAsync()));
        admin.MapPut("/profiles", async (ProfileRequest b, HttpContext http, AiAdministration a) =>
            Envelope.Ok(http, new { id = await a.SaveProfileAsync(b, http.RequestAborted) }));
        admin.MapGet("/budgets", async (HttpContext http, AiAdministration a) => Envelope.Ok(http, await a.ListBudgetsAsync()));
        admin.MapPut("/budgets", async (BudgetRequest b, HttpContext http, AiAdministration a) =>
            Envelope.Ok(http, await a.SetBudgetAsync(b, http.RequestAborted)));
        admin.MapGet("/usage", async (string periodMonth, HttpContext http, AiAdministration a) => Envelope.Ok(http, await a.UsageAsync(periodMonth)));
        // ADR-099: usage and cost by agent / user / legal entity / feature / model / day, with filters.
        admin.MapGet("/usage/report", async (string? periodMonth, string? groupBy, string? agentCode, long? userId, long? legalEntityId, string? feature,
            HttpContext http, AiAdministration a) =>
            Envelope.Ok(http, await a.UsageReportAsync(new UsageReportQuery(periodMonth, groupBy, agentCode, userId, legalEntityId, feature))));

        // ADR-099: agent definitions / prompts, versioned. Changing them needs ai.prompt.manage (critical, step-up).
        admin.MapGet("/agents", async (HttpContext http, AgentPromptAdministration a) => Envelope.Ok(http, await a.ListAsync()));
        admin.MapGet("/agents/tools", (HttpContext http, AgentPromptAdministration a) => Envelope.Ok(http, a.ToolOptions()));
        admin.MapGet("/agents/{code}/versions", async (string code, HttpContext http, AgentPromptAdministration a) =>
            Envelope.Ok(http, await a.VersionsAsync(code)));
        admin.MapPost("/agents/{code}/drafts", async (string code, AgentPromptRequest b, HttpContext http, AgentPromptAdministration a) =>
        {
            var d = await a.CreateDraftAsync(code, b, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ai/admin/agent-prompts/{d.Id}", d);
        });
        admin.MapPut("/agent-prompts/{id:long}", async (long id, AgentPromptRequest b, HttpContext http, AgentPromptAdministration a) =>
            Envelope.Ok(http, await a.UpdateDraftAsync(id, b, http.RequestAborted)));
        admin.MapPost("/agent-prompts/{id:long}/confirm", async (long id, HttpContext http, AgentPromptAdministration a) =>
            Envelope.Ok(http, await a.ConfirmAsync(id, http.RequestAborted)));
        admin.MapPost("/agent-prompts/{id:long}/discard", async (long id, HttpContext http, AgentPromptAdministration a) =>
        {
            await a.DiscardDraftAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, discarded = true });
        });
        admin.MapGet("/data-policies", async (HttpContext http, AiAdministration a) => Envelope.Ok(http, await a.ListDataPoliciesAsync()));
        admin.MapPost("/data-policies", async (DataPolicyRequest b, HttpContext http, AiAdministration a) =>
        {
            var p = await a.CreateDataPolicyAsync(b, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ai/admin/data-policies/{p.Id}", p);
        });
        // ADR-100: AI evaluation runs – recorded by the eval runner, latest scores per agent and failed cases for the admin screen.
        admin.MapPost("/eval-runs", async (EvalRunRequest b, HttpContext http, AiEvaluation e) =>
        {
            var run = await e.RecordAsync(b, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ai/admin/eval-runs/{run.Run.Id}", run);
        });
        admin.MapGet("/eval-runs", async (string? mode, HttpContext http, AiEvaluation e) => Envelope.Ok(http, await e.ListAsync(mode)));
        admin.MapGet("/eval-runs/latest", async (string? mode, HttpContext http, AiEvaluation e) => Envelope.Ok(http, await e.LatestAsync(mode)));
        admin.MapGet("/eval-runs/{id:long}", async (long id, HttpContext http, AiEvaluation e) => Envelope.Ok(http, await e.GetAsync(id)));
        // Approval goes through the workflow inbox (/api/v1/wf/tasks/{id}/act) like every other approval.
        admin.MapPost("/data-policies/{id:long}/submit", async (long id, HttpContext http, AiAdministration a) =>
        {
            await a.SubmitDataPolicyAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = "PENDING_APPROVAL" });
        });
    }
}
