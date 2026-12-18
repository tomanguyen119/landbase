namespace LandBase.Platform.Abstractions;

/// <summary>A role or department a layout can be shared with (ADR-096): id, code, display name.</summary>
public sealed record AudienceOption(long Id, string Code, string Name);

/// <summary>
/// Who a user is for targeted sharing (dashboards shared with people, roles or departments – ADR-096). Roles come from the identity / access
/// tables (Platform.Authorization), departments from HR (M02) – modules never read those tables. A shared layout still shows each viewer only
/// the data of their own permissions and scope.
/// </summary>
public interface IUserAudience
{
    /// <summary>Roles of the user's ACTIVE, currently valid role assignments in the current tenant.</summary>
    Task<IReadOnlyList<long>> RoleIdsAsync(long userId, CancellationToken ct = default);

    /// <summary>Departments of the user's ACTIVE employee profile (empty without HR).</summary>
    Task<IReadOnlyList<long>> DepartmentIdsAsync(long userId, CancellationToken ct = default);

    /// <summary>Roles of the tenant (not deleted), for the share picker.</summary>
    Task<IReadOnlyList<AudienceOption>> RolesAsync(CancellationToken ct = default);

    /// <summary>Active departments of the tenant, for the share picker (empty without HR).</summary>
    Task<IReadOnlyList<AudienceOption>> DepartmentsAsync(CancellationToken ct = default);
}

/// <summary>Departments of the organisation chart (implemented by M02 HR; none when HR is not registered).</summary>
public interface IDepartmentDirectory
{
    Task<IReadOnlyList<long>> DepartmentIdsOfAsync(long userId, CancellationToken ct = default);
    Task<IReadOnlyList<AudienceOption>> ActiveDepartmentsAsync(CancellationToken ct = default);
}

public sealed class NoDepartmentDirectory : IDepartmentDirectory
{
    public Task<IReadOnlyList<long>> DepartmentIdsOfAsync(long userId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<long>>([]);
    public Task<IReadOnlyList<AudienceOption>> ActiveDepartmentsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AudienceOption>>([]);
}
