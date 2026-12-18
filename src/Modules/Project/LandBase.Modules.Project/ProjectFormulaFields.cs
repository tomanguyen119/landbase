using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Project;

/// <summary>
/// System fields the formula engine may read from M04 (ADR-091, ADR-093): the locality of the project, so a tenant can write conditions by
/// locality such as IF(PROVINCE_CODE = "01", …). Codes follow the administrative unit list (two tiers since 01/7/2025: province, commune);
/// the province name (short form, e.g. "Hà Nội") is the one in force on the formula's calculation date (ADR-094). Callers pass EntityRefs {"PROJECT": projectId}. Reads go through the caller's
/// row-level security; the list is fixed here – a tenant binds a variable to one of these keys, never writes SQL.
/// </summary>
internal sealed class ProjectFormulaFields(IDbSession db, IAdministrativeUnits adminUnits, IClock clock) : RepositoryBase(db), IFormulaFieldSource
{
    public const string Project = "PROJECT";

    public IReadOnlyList<FormulaSystemField> Fields { get; } =
    [
        new($"{Project}.PROVINCE_CODE", Project, "Mã tỉnh / thành phố của dự án (danh mục đơn vị hành chính)", "STRING", null, "M04"),
        new($"{Project}.PROVINCE_NAME", Project, "Tên tỉnh / thành phố của dự án", "STRING", null, "M04"),
        new($"{Project}.COMMUNE_CODE", Project, "Mã xã / phường / đặc khu của dự án", "STRING", null, "M04"),
        // ADR-094 (BQ-204): names as in force on the calculation date
        new($"{Project}.COMMUNE_NAME", Project, "Tên xã / phường / đặc khu của dự án (theo ngày tính)", "STRING", null, "M04"),
    ];

    public Task<IReadOnlyDictionary<string, object?>> ResolveAsync(string entityType, long entityId, IReadOnlyCollection<string> keys,
        CancellationToken ct = default) => ResolveAsync(entityType, entityId, keys, clock.BusinessToday, ct);

    /// <summary>ADR-094 (BQ-204): the name of the province is the one in force on the formula's calculation date (a contract signed before and
    /// after a renaming must carry the name of its own date), not today's.</summary>
    public async Task<IReadOnlyDictionary<string, object?>> ResolveAsync(string entityType, long entityId, IReadOnlyCollection<string> keys, DateOnly asOf,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (entityType != Project) return result;
        var p = await FirstAsync<(string ProvinceCode, string? WardCode)?>(
            "SELECT ProvinceCode, WardCode FROM prj.Project WHERE Id = @entityId AND IsDeleted = 0;", new { entityId });
        if (p is null) return result;
        foreach (var k in keys)
        {
            if (k == $"{Project}.PROVINCE_CODE") result[k] = p.Value.ProvinceCode;
            else if (k == $"{Project}.COMMUNE_CODE") result[k] = p.Value.WardCode;
            else if (k == $"{Project}.PROVINCE_NAME")
                result[k] = (await adminUnits.FindAsync(AdminUnitLevels.Province, [p.Value.ProvinceCode], asOf, ct)).GetValueOrDefault(p.Value.ProvinceCode)?.Name;
            else if (k == $"{Project}.COMMUNE_NAME")
                result[k] = p.Value.WardCode is { } w ? (await adminUnits.FindAsync(AdminUnitLevels.Commune, [w], asOf, ct)).GetValueOrDefault(w)?.Name : null;
        }
        return result;
    }
}
