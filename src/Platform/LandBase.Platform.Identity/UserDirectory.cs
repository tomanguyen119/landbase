using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Identity;

/// <summary>Tenant-filtered lookups on core.AppUser for other modules (it runs on the caller's session and transaction).</summary>
public sealed class UserDirectory(IDbSession db, IDataContextAccessor ctx) : RepositoryBase(db), IUserDirectory
{
    public Task<string?> GetUserTypeAsync(long userId, CancellationToken ct = default) =>
        FirstAsync<string?>("SELECT UserType FROM core.AppUser WHERE Id = @TargetUserId AND TenantId = @TenantId AND IsDeleted = 0",
            new { TargetUserId = userId, ctx.Current.TenantId });

    public async Task<IReadOnlyList<DirectoryUser>> GetUsersAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0) return [];
        return (await QueryAsync<DirectoryUser>("""
            SELECT Id, UserName, FullName, UserType, IsTenantAdmin,
                   CAST(CASE WHEN Status = 'ACTIVE' AND IsLocked = 0 THEN 1 ELSE 0 END AS bit) AS IsActive
            FROM core.AppUser WHERE Id IN @Ids AND TenantId = @TenantId AND IsDeleted = 0;
            """, new { Ids = userIds.Distinct().ToArray(), ctx.Current.TenantId })).ToList();
    }

    public async Task<IReadOnlyDictionary<long, string>> GetActiveEmailsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0) return new Dictionary<long, string>();
        return (await QueryAsync<(long Id, string Email)>("""
            SELECT Id, Email FROM core.AppUser
            WHERE Id IN @Ids AND TenantId = @TenantId AND IsDeleted = 0 AND Status = 'ACTIVE' AND IsLocked = 0 AND UserType <> 'SYSTEM' AND Email <> ''
              AND NotifyByEmail = 1;
            """, new { Ids = userIds.Distinct().ToArray(), ctx.Current.TenantId })).ToDictionary(r => r.Id, r => r.Email);
    }

    public async Task<bool> HasPortalAccountAsync(long customerId, CancellationToken ct = default) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @TenantId AND CustomerId = @customerId;",
            new { ctx.Current.TenantId, customerId }) > 0;

    public async Task<IReadOnlyList<long>> PortalAccountCreatorsAsync(string userType, long partnerId, CancellationToken ct = default) =>
        (await QueryAsync<long>("""
            SELECT DISTINCT CreatedBy FROM core.AppUser
            WHERE TenantId = @TenantId AND UserType = @userType AND PartnerId = @partnerId AND CreatedBy IS NOT NULL;
            """, new { ctx.Current.TenantId, userType, partnerId })).ToList();

    public async Task<IReadOnlyList<long>> ListTenantAdminsAsync(CancellationToken ct = default) =>
        (await QueryAsync<long>("""
            SELECT Id FROM core.AppUser
            WHERE TenantId = @TenantId AND IsDeleted = 0 AND IsTenantAdmin = 1 AND UserType = 'INTERNAL' AND Status = 'ACTIVE' AND IsLocked = 0;
            """, new { ctx.Current.TenantId })).ToList();

    /// <summary>
    /// Colleagues to pick from (e.g. as the delegate of one's approvals): active internal users whose name or user name contains the text,
    /// at most 20, name only. Needs at least two characters so the whole staff list is never dumped.
    /// </summary>
    public async Task<IReadOnlyList<DirectoryUser>> SearchInternalAsync(string? text, CancellationToken ct = default)
    {
        text = text?.Trim();
        if (text is null || text.Length < 2) return [];
        var like = "%" + text.Replace("[", "[[]", StringComparison.Ordinal).Replace("%", "[%]", StringComparison.Ordinal).Replace("_", "[_]", StringComparison.Ordinal) + "%";
        return (await QueryAsync<DirectoryUser>("""
            SELECT TOP (20) Id, UserName, FullName, UserType, IsTenantAdmin, CAST(1 AS bit) AS IsActive
            FROM core.AppUser
            WHERE TenantId = @TenantId AND IsDeleted = 0 AND UserType = 'INTERNAL' AND Status = 'ACTIVE' AND IsLocked = 0
              AND (FullName LIKE @like OR UserName LIKE @like)
            ORDER BY FullName;
            """, new { ctx.Current.TenantId, like })).ToList();
    }

    /// <summary>
    /// Names of the given internal users (at most 50 ids, name only) – to show a saved choice such as an automation recipient by name (ADR-084).
    /// Inactive users are included so a saved reference still reads; other user types are never returned.
    /// </summary>
    public async Task<IReadOnlyList<DirectoryUser>> NamesInternalAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Where(x => x > 0).Distinct().Take(50).ToArray();
        if (ids.Length == 0) return [];
        return (await QueryAsync<DirectoryUser>("""
            SELECT Id, UserName, FullName, UserType, IsTenantAdmin, CAST(CASE WHEN Status = 'ACTIVE' AND IsLocked = 0 THEN 1 ELSE 0 END AS bit) AS IsActive
            FROM core.AppUser
            WHERE Id IN @ids AND TenantId = @TenantId AND IsDeleted = 0 AND UserType = 'INTERNAL'
            ORDER BY FullName;
            """, new { ids, ctx.Current.TenantId })).ToList();
    }
}
