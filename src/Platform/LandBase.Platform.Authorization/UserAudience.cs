using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

/// <summary>Roles from core.RoleAssignment (ACTIVE, valid today – a pending assignment grants nothing), departments from HR (ADR-096).</summary>
public sealed class UserAudience(IDbSession db, IClock clock, IDepartmentDirectory departments) : RepositoryBase(db), IUserAudience
{
    public async Task<IReadOnlyList<long>> RoleIdsAsync(long userId, CancellationToken ct = default) =>
        (await QueryAsync<long>("""
            SELECT DISTINCT a.RoleId FROM core.RoleAssignment a JOIN core.Role r ON r.Id = a.RoleId AND r.IsDeleted = 0
            WHERE a.UserId = @userId AND a.IsDeleted = 0 AND a.Status = 'ACTIVE'
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today) AND (a.ValidTo IS NULL OR a.ValidTo >= @today);
            """, new { userId, today = clock.BusinessToday })).ToList();

    public Task<IReadOnlyList<long>> DepartmentIdsAsync(long userId, CancellationToken ct = default) => departments.DepartmentIdsOfAsync(userId, ct);

    public async Task<IReadOnlyList<AudienceOption>> RolesAsync(CancellationToken ct = default) =>
        (await QueryAsync<AudienceOption>("SELECT Id, RoleCode AS Code, RoleName AS Name FROM core.Role WHERE IsDeleted = 0 ORDER BY RoleName;")).ToList();

    public Task<IReadOnlyList<AudienceOption>> DepartmentsAsync(CancellationToken ct = default) => departments.ActiveDepartmentsAsync(ct);
}
