using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

/// <summary>
/// Reverse permission query (05 §3.4): which active internal users hold a permission on a whole legal entity. Runs on the caller's session
/// (tenant isolation by RLS). Only ACTIVE, currently valid assignments count – a role assignment still waiting for approval grants nothing.
/// </summary>
public sealed class PermissionDirectory(IDbSession db, IUserDirectory users, IClock clock) : RepositoryBase(db), IPermissionDirectory
{
    public async Task<IReadOnlySet<long>> UsersHoldingAsync(string permissionCode, long? legalEntityId, IReadOnlyCollection<long>? candidates,
        CancellationToken ct = default)
    {
        if (candidates is { Count: 0 }) return new HashSet<long>();
        var filter = candidates is null ? "" : "AND a.UserId IN @Candidates";
        var rows = await QueryAsync<(long UserId, string ScopeJson)>($"""
            SELECT a.UserId, a.ScopeJson
            FROM core.RoleAssignment a
            JOIN core.Role r ON r.Id = a.RoleId AND r.IsDeleted = 0
            JOIN core.RolePermission rp ON rp.RoleId = r.Id
            JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE p.PermissionCode = @Code AND a.IsDeleted = 0 AND a.Status = 'ACTIVE'
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @Today) AND (a.ValidTo IS NULL OR a.ValidTo >= @Today) {filter};
            """, new { Code = permissionCode, Today = clock.BusinessToday, Candidates = candidates?.Distinct().ToArray() });

        var holders = new HashSet<long>();
        foreach (var (userId, scopeJson) in rows)
            if (ScopeDocument.Parse(scopeJson).CoversWholeLegalEntity(legalEntityId)) holders.Add(userId);

        if (PlatformPermissions.TenantAdminImplicit.Contains(permissionCode))
            foreach (var admin in await users.ListTenantAdminsAsync(ct))
                if (candidates is null || candidates.Contains(admin)) holders.Add(admin);

        if (holders.Count == 0) return holders;
        var active = await users.GetUsersAsync(holders, ct);
        return active.Where(u => u.IsActive && u.UserType == "INTERNAL").Select(u => u.Id).ToHashSet();
    }
}
