using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Identity;

/// <summary>Tenant-filtered lookups on core.AppUser for other modules (it runs on the caller's session and transaction).</summary>
public sealed class UserDirectory(IDbSession db, IDataContextAccessor ctx) : RepositoryBase(db), IUserDirectory
{
    public Task<string?> GetUserTypeAsync(long userId, CancellationToken ct = default) =>
        FirstAsync<string?>("SELECT UserType FROM core.AppUser WHERE Id = @TargetUserId AND TenantId = @TenantId AND IsDeleted = 0",
            new { TargetUserId = userId, ctx.Current.TenantId });
}
