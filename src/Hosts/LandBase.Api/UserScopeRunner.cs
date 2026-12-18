using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>
/// Runs background work as one internal user (ADR-078) with the same security context a request of that user would get from
/// <see cref="RequestContextMiddleware"/>: active internal user only, working legal entities = the default membership (all memberships for a
/// holder of core.legalentity.group_view), permissions and project scopes read from the database for that user. No session, no step-up.
/// </summary>
internal sealed class UserScopeRunner(IServiceScopeFactory scopes, DbSessionFactory sessions, IModuleRegistry registry, IClock clock) : IUserScopeRunner
{
    public async Task<IReadOnlyList<long>> ActiveTenantsAsync(CancellationToken ct = default)
    {
        await using var db = sessions.Open(DataContext.System(null, "user-scope"));
        return (await db.Connection.QueryAsync<long>(new CommandDefinition("SELECT Id FROM core.Tenant WHERE Status = 'ACTIVE';", cancellationToken: ct))).ToList();
    }

    public async Task<UserScopeOutcome<T>> RunAsUserAsync<T>(long tenantId, long userId, string correlationId, Func<IServiceProvider, Task<T>> work,
        CancellationToken ct = default)
    {
        var user = await SystemScopes.ForTenantAsync(scopes, tenantId, correlationId, async sp =>
            (await sp.GetRequiredService<IUserDirectory>().GetUsersAsync([userId], ct)).FirstOrDefault());
        if (user is null) return new(false, "USER_NOT_FOUND", default);
        if (user.UserType != "INTERNAL") return new(false, "NOT_INTERNAL_USER", default);
        if (!user.IsActive) return new(false, "USER_INACTIVE", default);

        List<UserLegalEntity> memberships;
        await using (var db = sessions.Open(new DataContext { TenantId = tenantId, UserId = userId, CorrelationId = "authz" }))
        {
            memberships = (await db.Connection.QueryAsync<UserLegalEntity>(new CommandDefinition("""
                SELECT ule.LegalEntityId, ule.IsDefault
                FROM core.UserLegalEntity ule JOIN core.LegalEntity le ON le.Id = ule.LegalEntityId
                WHERE ule.UserId = @userId AND le.IsDeleted = 0 AND le.Status = 'ACTIVE';
                """, new { userId }, cancellationToken: ct))).ToList();
        }
        CurrentUser.Snapshot Snapshot(IReadOnlyList<long> les) => new(tenantId, userId, 0, user.UserType, user.IsTenantAdmin, null, les);
        var probe = new CurrentUser();
        probe.Set(Snapshot([]));
        var les = new PermissionChecker(probe, registry, sessions, clock).Has(PlatformPermissions.LegalEntityGroupView)
            ? memberships.Select(m => m.LegalEntityId).Order().ToList()
            : LegalEntityContext.Resolve(null, true, memberships, () => false);

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentUser>().Set(Snapshot(les));
        scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.ForUser(tenantId, userId, les, correlationId));
        return new(true, null, await work(scope.ServiceProvider));
    }
}
