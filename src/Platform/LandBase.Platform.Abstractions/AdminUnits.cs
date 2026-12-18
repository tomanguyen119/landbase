namespace LandBase.Platform.Abstractions;

/// <summary>
/// One version of a Vietnamese administrative unit (ADR-093): two tiers since 01/7/2025 – province level (TINH, THANH_PHO_TRUNG_UONG) and
/// commune level (XA, PHUONG, DAC_KHU) belonging to a province. National reference data shared by every tenant (core.AdminUnit).
/// </summary>
/// <param name="Level">PROVINCE or COMMUNE.</param>
/// <param name="IsCurrent">In force on the date asked; otherwise this is the latest version of a code that is no longer in force (mã cũ).</param>
public sealed record AdminUnitView(string Level, string Code, string Name, string FullName, string UnitType, string? ParentCode,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, bool IsCurrent);

/// <summary>
/// The address codes stored on a record, checked against the list in force (for display – never throws).
/// <see cref="Status"/>: NONE (no code), VALID, or INVALID with <see cref="Problem"/> PROVINCE_UNKNOWN, PROVINCE_SUPERSEDED, COMMUNE_UNKNOWN,
/// COMMUNE_SUPERSEDED or COMMUNE_NOT_IN_PROVINCE. Old records keep their codes ("mã cũ / không hợp lệ") until someone edits them.
/// </summary>
public sealed record AdminAddressCheck(string Status, AdminUnitView? Province, AdminUnitView? Commune, string? Problem)
{
    public static readonly AdminAddressCheck None = new("NONE", null, null, null);
}

/// <summary>Read side of the administrative units for modules (no permission: public national data).</summary>
public interface IAdministrativeUnits
{
    /// <summary>
    /// The version of each code in force on <paramref name="asOf"/> (default: today in Vietnam), or – for a code no longer in force – its
    /// latest version with IsCurrent = false. Unknown codes are absent.
    /// </summary>
    Task<IReadOnlyDictionary<string, AdminUnitView>> FindAsync(string level, IEnumerable<string> codes, DateOnly? asOf = null,
        CancellationToken ct = default);

    /// <summary>Checks several (province, commune) pairs at once (list pages).</summary>
    Task<IReadOnlyList<AdminAddressCheck>> CheckAsync(IReadOnlyList<(string? ProvinceCode, string? CommuneCode)> addresses, DateOnly? asOf = null,
        CancellationToken ct = default);

    /// <summary>
    /// For NEW or EDITED entry: the province must be in force (when given or required) and the commune in force and inside that province.
    /// Returns the trimmed codes and the units; VALIDATION_ERROR on the field otherwise.
    /// </summary>
    Task<(AdminUnitView? Province, AdminUnitView? Commune)> RequireAsync(string? provinceCode, string? communeCode, bool provinceRequired,
        string provinceField, string communeField, DateOnly? asOf = null, CancellationToken ct = default);
}

public static class AdminUnitLevels
{
    public const string Province = "PROVINCE";
    public const string Commune = "COMMUNE";

    /// <summary>Pure check of one pair against already loaded units (see <see cref="AdminAddressCheck"/>).</summary>
    public static AdminAddressCheck Check(string? provinceCode, string? communeCode, IReadOnlyDictionary<string, AdminUnitView> provinces,
        IReadOnlyDictionary<string, AdminUnitView> communes)
    {
        var p = string.IsNullOrWhiteSpace(provinceCode) ? null : provinceCode.Trim();
        var c = string.IsNullOrWhiteSpace(communeCode) ? null : communeCode.Trim();
        if (p is null && c is null) return AdminAddressCheck.None;
        var province = p is null ? null : provinces.GetValueOrDefault(p);
        var commune = c is null ? null : communes.GetValueOrDefault(c);
        string? problem = null;
        if (p is not null && province is null) problem = "PROVINCE_UNKNOWN";
        else if (province is { IsCurrent: false }) problem = "PROVINCE_SUPERSEDED";
        else if (c is not null && commune is null) problem = "COMMUNE_UNKNOWN";
        else if (commune is { IsCurrent: false }) problem = "COMMUNE_SUPERSEDED";
        else if (commune is not null && commune.ParentCode != p) problem = "COMMUNE_NOT_IN_PROVINCE";
        return new AdminAddressCheck(problem is null ? "VALID" : "INVALID", province, commune, problem);
    }
}

/// <summary>
/// How the system is installed (ADR-094, BQ-203), configuration section "Deployment". SINGLE_CUSTOMER (default): one customer's own install – its
/// administrators (core.adminunit.import) maintain the national administrative-unit list. MULTI_TENANT_SAAS: the list is shared by every customer,
/// so only the operator tenant (<see cref="OperatorTenantCode"/>) may import it; other tenants only read it.
/// </summary>
public sealed record DeploymentOptions
{
    public const string Section = "Deployment";
    public const string SingleCustomer = "SINGLE_CUSTOMER";
    public const string MultiTenantSaas = "MULTI_TENANT_SAAS";

    public string Mode { get; init; } = SingleCustomer;
    /// <summary>MULTI_TENANT_SAAS: the TenantCode (core.Tenant) of the operator. Empty = nobody may import.</summary>
    public string? OperatorTenantCode { get; init; }

    public bool IsMultiTenantSaas => string.Equals(Mode?.Trim(), MultiTenantSaas, StringComparison.OrdinalIgnoreCase);
}
