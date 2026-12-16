using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Identity;
using LandBase.Platform.Rules;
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

    public sealed record LoginBody(string TenantCode, string UserName, string Password);
    public sealed record TokenResponse(string AccessToken, DateTime ExpiresAt, bool MustChangePassword);
    public sealed record ChangePasswordBody(string CurrentPassword, string NewPassword);
    public sealed record StepUpBody(string Password);
    public sealed record MeResponse(long UserId, long TenantId, string UserType, bool IsTenantAdmin, IReadOnlyList<long> WorkingLegalEntityIds,
        IReadOnlyList<string> Permissions, DateTime? StepUpUntil);

    public static void Map(WebApplication app)
    {
        var auth = app.MapGroup("/api/v1/auth");
        auth.MapPost("/login", async (LoginBody body, HttpContext http, AuthService svc) =>
        {
            var t = await svc.LoginAsync(new LoginRequest(body.TenantCode ?? "", body.UserName ?? "", body.Password ?? "",
                http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString()), http.RequestAborted);
            SetRefreshCookie(http, t);
            return Envelope.Ok(http, new TokenResponse(t.AccessToken, t.AccessTokenExpiresAt, t.MustChangePassword));
        }).AllowAnonymous().RequireRateLimiting("auth");

        auth.MapPost("/refresh", async (HttpContext http, AuthService svc) =>
        {
            var t = await svc.RefreshAsync(http.Request.Cookies[RefreshCookie] ?? "", http.RequestAborted);
            SetRefreshCookie(http, t);
            return Envelope.Ok(http, new TokenResponse(t.AccessToken, t.AccessTokenExpiresAt, t.MustChangePassword));
        }).AllowAnonymous().RequireRateLimiting("auth");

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

    public static void Map(WebApplication app)
    {
        var core = app.MapGroup("/api/v1/core");
        core.MapGet("/legal-entities", async (HttpContext http, AccessAdministration a) => Envelope.Ok(http, await a.ListLegalEntitiesAsync()));
        core.MapPost("/legal-entities", async (CreateLegalEntityRequest body, HttpContext http, AccessAdministration a) =>
        {
            var id = await a.CreateLegalEntityAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/legal-entities/{id}", new { id });
        });
        core.MapGet("/me/legal-entities", (HttpContext http, ICurrentUser me) => Envelope.Ok(http, me.LegalEntityIds));

        core.MapGet("/users", async (HttpContext http, UserAdministration u) => Envelope.Ok(http, await u.ListAsync()));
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

        core.MapGet("/permissions", (HttpContext http, AccessAdministration a) => Envelope.Ok(http, a.ListPermissions()));
        core.MapGet("/roles", async (HttpContext http, AccessAdministration a) => Envelope.Ok(http, await a.ListRolesAsync()));
        core.MapPost("/roles", async (CreateRoleRequest body, HttpContext http, AccessAdministration a) =>
        {
            var id = await a.CreateRoleAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/roles/{id}", new { id });
        });
        core.MapGet("/users/{id:long}/role-assignments", async (long id, HttpContext http, AccessAdministration a) =>
            Envelope.Ok(http, await a.ListAssignmentsAsync(id)));
        core.MapPost("/users/{id:long}/role-assignments", async (long id, AssignBody body, HttpContext http, AccessAdministration a) =>
        {
            var aid = await a.AssignRoleAsync(id, new AssignRoleRequest(body.RoleId, body.Scope.GetRawText(), body.ValidFrom, body.ValidTo), http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/users/{id}/role-assignments/{aid}", new { id = aid });
        });
        core.MapDelete("/users/{id:long}/role-assignments/{aid:long}", async (long id, long aid, HttpContext http, AccessAdministration a) =>
        {
            await a.RevokeAssignmentAsync(id, aid, http.RequestAborted);
            return Envelope.Ok(http, new { id = aid, revoked = true });
        });
    }

    public sealed record AssignBody(long RoleId, JsonElement Scope, DateOnly? ValidFrom, DateOnly? ValidTo);
}

/// <summary>/api/v1/core/rules – Business Rule Registry (06 §3.3).</summary>
internal static class RuleEndpoints
{
    public sealed record CreateVersionBody(string RuleCode, long? ScopeLegalEntityId, long? ScopeProjectId, long? ScopePropertyTypeId,
        string? ScopeTransactionKind, JsonElement Value, string? LegalReference, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? ChangeNote);
    public sealed record RejectBody(string Reason);
    public sealed record PreviewBody(string RuleCode, long? LegalEntityId, long? ProjectId, long? PropertyTypeId, string? TransactionKind, DateOnly BusinessDate);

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
        r.MapPost("/versions/{id:long}/approve", async (long id, HttpContext http, RuleAdministration a) =>
        {
            await a.ApproveAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = RuleStatus.Approved });
        });
        r.MapPost("/versions/{id:long}/reject", async (long id, RejectBody body, HttpContext http, RuleAdministration a) =>
        {
            await a.RejectAsync(id, body.Reason, http.RequestAborted);
            return Envelope.Ok(http, new { id, status = RuleStatus.Rejected });
        });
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
    }
}
