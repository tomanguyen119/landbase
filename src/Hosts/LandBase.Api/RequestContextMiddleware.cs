using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.Platform.Identity;
using LandBase.SharedKernel;
using Microsoft.AspNetCore.Authorization;

namespace LandBase.Api;

/// <summary>
/// Builds the request's security context after JWT validation (05 §1 L1–L3):
/// 1. the token's session is checked in the database (revoked / expired / security stamp changed / user locked ⇒ 401);
///    or, instead of a token, a partner API key in X-Api-Key (ADR-069) is checked (unknown / revoked / expired / account locked ⇒ 401);
/// 2. user-type gate: internal API only for INTERNAL users, portal routes only for their user type (USER_TYPE_FORBIDDEN);
/// 3. a user who must change the password can only reach /auth and /security (PASSWORD_CHANGE_REQUIRED);
/// 4. working legal entities from X-Legal-Entity-Id ∩ memberships (LEGAL_ENTITY_FORBIDDEN / LEGAL_ENTITY_REQUIRED);
/// 5. the data context (tenant, legal entities, user) is fixed for the request: every SQL connection carries it for RLS.
/// Endpoints are authenticated unless they explicitly allow anonymous access.
/// </summary>
internal sealed class RequestContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http, AuthService auth, CurrentUser currentUser, ScopedDataContextAccessor dataContext,
        DbSessionFactory sessions, IModuleRegistry registry, IClock clock)
    {
        var endpoint = http.GetEndpoint();
        if (endpoint is null) { await next(http); return; }
        var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;

        var path = http.Request.Path.Value ?? "";
        var isAccountRoute = path.StartsWith("/api/v1/auth", StringComparison.OrdinalIgnoreCase)
                             || path.StartsWith("/api/v1/security", StringComparison.OrdinalIgnoreCase);
        SessionPrincipal principal;
        if (http.Request.Headers.ContainsKey(ApiKeyFormat.HeaderName))
        {
            // Partner API key (ADR-069). Exactly one credential per request: a bearer token and a key together is refused (400).
            if (http.Request.Headers.ContainsKey("Authorization"))
                throw new PayloadRejectedException("AUTH_AMBIGUOUS_CREDENTIALS", "Chỉ dùng một loại xác thực: Authorization hoặc X-Api-Key, không dùng cả hai.",
                    StatusCodes.Status400BadRequest);
            principal = await auth.ValidateApiKeyAsync(http.Request.Headers[ApiKeyFormat.HeaderName].ToString(), http.RequestAborted)
                        ?? throw new UnauthorizedException("Khoá API không hợp lệ, đã bị thu hồi hoặc đã hết hạn.");
            // Keys reach the internal API only: never sign-in / account / security routes, never the external portals.
            if (isAccountRoute || PortalUserType(path) is not null)
                throw new AccessDeniedException("API_KEY_ROUTE_FORBIDDEN", "Khoá API không được dùng cho chức năng này.");
        }
        else if (http.User.Identity?.IsAuthenticated != true)
        {
            if (!anonymous) throw new UnauthorizedException();
            await next(http);
            return;
        }
        else principal = await ValidateAsync(http, auth) ?? throw new UnauthorizedException();
        GateUserType(path, isAccountRoute, principal.UserType);
        if (principal.MustChangePassword && !isAccountRoute)
            throw new AccessDeniedException("PASSWORD_CHANGE_REQUIRED", "Bạn phải đổi mật khẩu trước khi tiếp tục.");
        if (principal.MfaEnrollmentRequired && !isAccountRoute)
            throw new AccessDeniedException("MFA_ENROLLMENT_REQUIRED", "Vai trò của bạn bắt buộc xác thực hai bước. Hãy bật xác thực hai bước trước khi tiếp tục.");

        List<UserLegalEntity> memberships;
        await using (var db = sessions.Open(new DataContext { TenantId = principal.TenantId, UserId = principal.UserId, CorrelationId = "authz" }))
        {
            memberships = (await db.Connection.QueryAsync<UserLegalEntity>("""
                SELECT ule.LegalEntityId, ule.IsDefault
                FROM core.UserLegalEntity ule JOIN core.LegalEntity le ON le.Id = ule.LegalEntityId
                WHERE ule.UserId = @UserId AND le.IsDeleted = 0 AND le.Status = 'ACTIVE';
                """, new { principal.UserId })).ToList();
        }

        var isRead = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method);
        var header = http.Request.Headers[LegalEntityContext.HeaderName].ToString();
        // Portal users (ADR-043) see every legal entity they are linked to: their queries are already narrowed to their own customer / partner.
        var portal = principal.UserType is "CUSTOMER" or "AGENCY" or "VENDOR";
        var leCtx = portal && string.IsNullOrWhiteSpace(header) ? memberships.Select(m => m.LegalEntityId).Order().ToList()
            : LegalEntityContext.Resolve(header, isRead, memberships, () =>
        {
            var probe = new CurrentUser();
            probe.Set(Snapshot(principal, []));
            return new PermissionChecker(probe, registry, sessions, clock).Has(PlatformPermissions.LegalEntityGroupView);
        });

        currentUser.Set(Snapshot(principal, leCtx));
        dataContext.Set(DataContext.ForUser(principal.TenantId, principal.UserId, leCtx, http.TraceIdentifier));
        await next(http);
    }

    private static CurrentUser.Snapshot Snapshot(SessionPrincipal p, IReadOnlyList<long> les) =>
        new(p.TenantId, p.UserId, p.SessionId, p.UserType, p.IsTenantAdmin, p.StepUpUntil, les, p.CustomerId, p.PartnerId);

    private static async Task<SessionPrincipal?> ValidateAsync(HttpContext http, AuthService auth)
    {
        static long? L(string? v) => long.TryParse(v, out var x) ? x : null;
        var u = http.User;
        var tenantId = L(u.FindFirst(LandBaseClaims.TenantId)?.Value);
        var userId = L(u.FindFirst(LandBaseClaims.UserId)?.Value);
        var sessionId = L(u.FindFirst(LandBaseClaims.SessionId)?.Value);
        if (tenantId is null || userId is null || sessionId is null || !Guid.TryParse(u.FindFirst(LandBaseClaims.SecurityStamp)?.Value, out var stamp))
            return null;
        return await auth.ValidateSessionAsync(tenantId.Value, userId.Value, sessionId.Value, stamp, http.RequestAborted);
    }

    private static string? PortalUserType(string path) =>
        path.StartsWith("/api/v1/agency", StringComparison.OrdinalIgnoreCase) ? "AGENCY"
        : path.StartsWith("/api/v1/customer", StringComparison.OrdinalIgnoreCase) ? "CUSTOMER"
        : path.StartsWith("/api/v1/vendor", StringComparison.OrdinalIgnoreCase) ? "VENDOR"
        : null;

    private static void GateUserType(string path, bool isAccountRoute, string userType)
    {
        if (isAccountRoute) return;
        var required = PortalUserType(path) ?? "INTERNAL";
        // SYSTEM principals only come from partner API keys (sign-in refuses SYSTEM accounts): internal routes, permissions as granted (ADR-069).
        if (userType == "SYSTEM" && required == "INTERNAL") return;
        if (userType != required) throw new AccessDeniedException("USER_TYPE_FORBIDDEN", "Loại tài khoản của bạn không được dùng chức năng này.");
    }
}
