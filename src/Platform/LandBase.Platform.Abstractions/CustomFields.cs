namespace LandBase.Platform.Abstractions;

/// <summary>Entity types of the first slice (ADR-079). A module adds another by registering an <see cref="ICustomFieldEntityAccess"/>.</summary>
public static class CustomFieldEntityTypes
{
    public const string Project = "PROJECT";
    public const string Property = "PROPERTY";
    public const string Customer = "CUSTOMER";
    public const string Lead = "LEAD";
    public const string Contract = "CONTRACT";
}

/// <summary>Scopes a definition may be limited to (when the entity type supports them).</summary>
public static class CustomFieldScopes
{
    public const string Project = "PROJECT";
    public const string PropertyType = "PROPERTY_TYPE";
}

/// <summary>
/// What the owning module says about one of its records for the custom-field service: it exists and is visible to the actor (else the
/// module throws NOT_FOUND), the audit name, its legal entity / project / property type (for definition scopes) and whether the actor may edit it.
/// </summary>
/// <param name="Signed">The record is a signed contract (ADR-096): fields declared lockAfterSign (merged into the contract text) can no longer
/// change – an amendment (phụ lục) does that.</param>
public sealed record CustomFieldEntityContext(string AuditEntityName, long? LegalEntityId, long? ProjectId, long? PropertyTypeId, bool CanEdit,
    bool Signed = false);

/// <summary>
/// Registered by the module that owns an entity type (DI, one per type). The platform custom-field service never reads module tables: it asks
/// this adapter, which applies the module's own view / edit permissions and data scope (L4–L5) before any value is read or written.
/// </summary>
public interface ICustomFieldEntityAccess
{
    /// <summary>Upper-case code, e.g. PROPERTY.</summary>
    string EntityType { get; }
    /// <summary>Vietnamese label for the administration screen.</summary>
    string Label { get; }
    /// <summary>Permission that lets a user see records of this type (needed to list the definitions used by list filters).</summary>
    string ViewPermission { get; }
    /// <summary>Subset of <see cref="CustomFieldScopes"/> the entity can be limited by.</summary>
    IReadOnlyCollection<string> SupportedScopes { get; }
    /// <summary>
    /// Resolves the record for the current actor. View: requires the module's view permission and scope (NOT_FOUND otherwise).
    /// <paramref name="forEdit"/>: additionally requires the module's edit permission and scope (FORBIDDEN / NOT_FOUND otherwise).
    /// </summary>
    Task<CustomFieldEntityContext> ResolveAsync(long entityId, bool forEdit, CancellationToken ct = default);
}

/// <summary>One list filter on a custom field: equality (or "any of" for SELECT, "contains" for TEXT) and/or a range for NUMBER / MONEY / DATE.
/// <paramref name="Empty"/> (ADR-096, <c>cf.CODE.empty=true</c>): records with NO stored value ("Chưa nhập") – distinct from BOOLEAN "false",
/// which matches only a stored "Không".</summary>
public sealed record CustomFieldFilter(string FieldCode, string? Value, string? Min = null, string? Max = null, bool Empty = false);

/// <summary>Filters a module's list by custom-field values (ADR-079). The module still applies its own visibility to the ids returned.</summary>
public interface ICustomFieldQuery
{
    /// <summary>
    /// The matching entities as a JSON object <c>{"in":[ids]|null,"out":[ids]}</c> for the module's own query (no cross-schema join): "in" = ids
    /// holding values that match every value filter (null when there is none), "out" = ids holding a value of a field filtered as empty. Use
    /// <see cref="CustomFieldFilterSql.Where"/>. Unknown or inactive codes are a validation error; a sensitive field needs the sensitive-view permission.
    /// </summary>
    Task<string> MatchingIdsJsonAsync(string entityType, IReadOnlyList<CustomFieldFilter> filters, CancellationToken ct = default);
}

/// <summary>The SQL predicate of a custom-field filter result (ADR-096): inside the module's own query, so its scope still applies.</summary>
public static class CustomFieldFilterSql
{
    /// <param name="idColumn">e.g. <c>p.Id</c>.</param>
    /// <param name="parameter">e.g. <c>@CfIds</c> holding <see cref="ICustomFieldQuery.MatchingIdsJsonAsync"/>.</param>
    public static string Where(string idColumn, string parameter) =>
        $"(({SqlCompat.JsonQuery(parameter, "$.in")} IS NULL OR {idColumn} IN (SELECT CAST([value] AS bigint) FROM {SqlCompat.OpenJson(parameter, "$.in")} j)) " +
        $"AND {idColumn} NOT IN (SELECT CAST([value] AS bigint) FROM {SqlCompat.OpenJson(parameter, "$.out")} j))";
}

public static class CustomFieldFilterParser
{
    public const string Prefix = "cf.";
    public const int MaxFilters = 10;

    /// <summary>Query parameters <c>cf.CODE=value</c>, <c>cf.CODE.min=</c>, <c>cf.CODE.max=</c> → filters (other parameters ignored).</summary>
    public static IReadOnlyList<CustomFieldFilter> Parse(IEnumerable<KeyValuePair<string, string?>> query)
    {
        var byCode = new Dictionary<string, (string? Value, string? Min, string? Max, bool Empty)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, raw) in query)
        {
            if (!key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(raw)) continue;
            var rest = key[Prefix.Length..];
            var part = "";
            if (rest.EndsWith(".min", StringComparison.OrdinalIgnoreCase)) { part = "min"; rest = rest[..^4]; }
            else if (rest.EndsWith(".empty", StringComparison.OrdinalIgnoreCase)) { part = "empty"; rest = rest[..^6]; }
            else if (rest.EndsWith(".max", StringComparison.OrdinalIgnoreCase)) { part = "max"; rest = rest[..^4]; }
            var code = rest.Trim().ToUpperInvariant();
            if (code.Length == 0) continue;
            var cur = byCode.TryGetValue(code, out var c) ? c : default;
            var value = raw.Trim();
            cur = part switch
            {
                "min" => cur with { Min = value }, "max" => cur with { Max = value },
                "empty" => cur with { Empty = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1" },
                _ => cur with { Value = value },
            };
            byCode[code] = cur;
        }
        if (byCode.Count > MaxFilters)
            throw LandBase.SharedKernel.ValidationException.For("cf", $"Tối đa {MaxFilters} điều kiện lọc theo trường tùy chỉnh.");
        return byCode.Where(kv => kv.Value.Empty || kv.Value.Value is not null || kv.Value.Min is not null || kv.Value.Max is not null)
            .Select(kv => new CustomFieldFilter(kv.Key, kv.Value.Value, kv.Value.Min, kv.Value.Max, kv.Value.Empty)).ToList();
    }
}
