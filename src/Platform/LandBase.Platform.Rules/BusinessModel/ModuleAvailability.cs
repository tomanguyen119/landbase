using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Rules.BusinessModel;

/// <summary>
/// LD-031: reads core.BusinessModuleSetting of the current tenant (RLS) once per request scope and answers whether a module is on. A module with no
/// row is on (the default); core modules and keys outside the catalogue are always on.
/// </summary>
public sealed class ModuleAvailability(IDbSession db) : RepositoryBase(db), IModuleAvailability
{
    private HashSet<string>? _disabled;

    public async Task<bool> IsEnabledAsync(string moduleKey, CancellationToken ct = default)
    {
        if (BusinessModelCatalogue.Module(moduleKey) is not { IsCore: false }) return true;
        _disabled ??= (await QueryAsync<string>("SELECT ModuleKey FROM core.BusinessModuleSetting WHERE IsEnabled = 0 AND IsDeleted = 0;"))
            .ToHashSet(StringComparer.Ordinal);
        return !_disabled.Contains(moduleKey);
    }

    public async Task EnsureCanCreateAsync(string moduleKey, CancellationToken ct = default)
    {
        if (!await IsEnabledAsync(moduleKey, ct))
            throw new ModuleDisabledException(moduleKey, BusinessModelCatalogue.Module(moduleKey)!.Name);
    }
}
