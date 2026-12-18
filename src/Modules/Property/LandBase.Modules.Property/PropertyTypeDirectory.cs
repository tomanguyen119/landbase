using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Property;

/// <summary>Type codes of properties (row-level security applies). Used by the agency commission engine (ADR-076).</summary>
public sealed class PropertyTypeDirectory(IDbSession db) : RepositoryBase(db), IPropertyTypeDirectory
{
    public async Task<IReadOnlyDictionary<long, string>> TypeCodesAsync(IReadOnlyCollection<long> propertyIds, CancellationToken ct = default)
    {
        if (propertyIds.Count == 0) return new Dictionary<long, string>();
        return (await QueryAsync<(long Id, string Code)>("""
            SELECT p.Id, t.TypeCode FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId WHERE p.Id IN @ids;
            """, new { ids = propertyIds.Distinct().ToArray() })).ToDictionary(x => x.Id, x => x.Code);
    }
}
