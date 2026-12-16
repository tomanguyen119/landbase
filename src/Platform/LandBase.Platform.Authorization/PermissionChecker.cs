using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

/// <summary>One active grant: a permission reached through a role assignment, with that assignment's scope.</summary>
public sealed record Grant(string PermissionCode, long AssignmentId, string ScopeJson);

/// <summary>
/// Perm(u, p) ⇔ Active(u) ∧ Gate(UserType(u), p) ∧ A_p(u) ≠ ∅   (05 §2).
/// Grants are read from the database once per request (no token claims, no cross-request cache yet), so revoking a role assignment
/// takes effect on the next request. Permission metadata (step-up, allowed user types, human-only) comes from code (the catalogue).
/// </summary>
public sealed class PermissionChecker(ICurrentUser user, IModuleRegistry registry, DbSessionFactory sessions, IClock clock) : IPermissionChecker, IGrantScopes
{
    private IReadOnlyList<Grant>? _grants;
    private Dictionary<string, PermissionDefinition>? _catalogue;

    public IReadOnlyList<Grant> Grants => _grants ??= LoadGrants();

    public bool Has(string permissionCode) => Decide(permissionCode) == Decision.Allowed;

    public void Ensure(string permissionCode)
    {
        switch (Decide(permissionCode))
        {
            case Decision.Allowed: return;
            case Decision.StepUpRequired: throw new StepUpRequiredException(permissionCode);
            default: throw new ForbiddenException();
        }
    }

    public IReadOnlyList<string> ScopesFor(string permissionCode)
    {
        if (Decide(permissionCode) == Decision.Denied) return [];
        var scopes = Grants.Where(g => g.PermissionCode == permissionCode).Select(g => g.ScopeJson).ToList();
        if (scopes.Count == 0) scopes.Add("""{"v":1,"all":true}"""); // implicit tenant-admin permission
        return scopes;
    }

    /// <summary>Permissions the user holds (ignoring step-up freshness) – for the UI (GET /auth/me). Never used to authorise.</summary>
    public IReadOnlyList<string> EffectivePermissions()
    {
        if (!user.IsAuthenticated) return [];
        var held = Grants.Select(g => g.PermissionCode).ToHashSet(StringComparer.Ordinal);
        return registry.Permissions
            .Where(p => Evaluate(p, user.UserType, user.IsTenantAdmin, held.Contains(p.Code), DateTime.MaxValue, clock.UtcNow) == Decision.Allowed)
            .Select(p => p.Code).Order(StringComparer.Ordinal).ToList();
    }

    internal enum Decision { Allowed, Denied, StepUpRequired }

    internal Decision Decide(string code)
    {
        if (!user.IsAuthenticated) return Decision.Denied;
        _catalogue ??= registry.Permissions.ToDictionary(p => p.Code, StringComparer.Ordinal);
        return Evaluate(_catalogue.GetValueOrDefault(code), user.UserType, user.IsTenantAdmin, Grants.Any(g => g.PermissionCode == code),
            user.StepUpUntil, clock.UtcNow);
    }

    /// <summary>Pure decision (unit-tested). Unknown permissions are denied (fail-closed).</summary>
    internal static Decision Evaluate(PermissionDefinition? p, string userType, bool isTenantAdmin, bool hasGrant, DateTime? stepUpUntil, DateTime utcNow)
    {
        if (p is null) return Decision.Denied;
        var allowedTypes = p.AllowedUserTypes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!allowedTypes.Contains(userType, StringComparer.Ordinal)) return Decision.Denied;
        if (p.HumanOnly && userType == "SYSTEM") return Decision.Denied;
        var granted = hasGrant || (isTenantAdmin && userType == "INTERNAL" && PlatformPermissions.TenantAdminImplicit.Contains(p.Code));
        if (!granted) return Decision.Denied;
        if (p.RequiresStepUp && !(stepUpUntil > utcNow)) return Decision.StepUpRequired;
        return Decision.Allowed;
    }

    private IReadOnlyList<Grant> LoadGrants()
    {
        if (!user.IsAuthenticated) return [];
        using var db = sessions.Open(new DataContext { TenantId = user.TenantId, UserId = user.UserId, CorrelationId = "authz" });
        return db.Connection.Query<Grant>("""
            SELECT p.PermissionCode, a.Id AS AssignmentId, a.ScopeJson
            FROM core.RoleAssignment a
            JOIN core.Role r ON r.Id = a.RoleId AND r.IsDeleted = 0
            JOIN core.RolePermission rp ON rp.RoleId = r.Id
            JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE a.UserId = @UserId AND a.IsDeleted = 0 AND a.Status = 'ACTIVE'
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @Today) AND (a.ValidTo IS NULL OR a.ValidTo >= @Today);
            """, new { user.UserId, Today = clock.BusinessToday }).ToList();
    }
}

/// <summary>Synchronises the permission catalogue declared in code into core.Permission (global, no tenant). Never deletes.</summary>
public sealed class PermissionRegistrar(IDbSession db, IModuleRegistry registry) : RepositoryBase(db)
{
    public async Task<int> SyncAsync(CancellationToken ct = default)
    {
        var count = 0;
        await Db.InTransactionAsync(async () =>
        {
            foreach (var p in registry.Permissions.OrderBy(x => x.Code, StringComparer.Ordinal))
            {
                count += await ExecAsync("""
                    MERGE core.Permission WITH (HOLDLOCK) AS t
                    USING (SELECT @Code AS PermissionCode) AS s ON t.PermissionCode = s.PermissionCode
                    WHEN MATCHED AND (t.ModuleCode <> @ModuleCode OR t.Risk <> @Risk OR t.RequiresStepUp <> @RequiresStepUp
                                      OR t.AllowedUserTypes <> @AllowedUserTypes OR t.HumanOnly <> @HumanOnly OR ISNULL(t.Description, N'') <> @Description)
                        THEN UPDATE SET ModuleCode = @ModuleCode, Risk = @Risk, RequiresStepUp = @RequiresStepUp, AllowedUserTypes = @AllowedUserTypes,
                                        HumanOnly = @HumanOnly, Description = @Description
                    WHEN NOT MATCHED THEN
                        INSERT (PermissionCode, ModuleCode, Risk, RequiresStepUp, AllowedUserTypes, HumanOnly, Description)
                        VALUES (@Code, @ModuleCode, @Risk, @RequiresStepUp, @AllowedUserTypes, @HumanOnly, @Description);
                    """, new { p.Code, p.ModuleCode, Risk = p.Risk.ToString().ToUpperInvariant(), p.RequiresStepUp, p.AllowedUserTypes, p.HumanOnly,
                               p.Description });
            }
        }, ct: ct);
        return count;
    }
}
