namespace LandBase.Platform.Abstractions;

/// <summary>A system item seeded into every tenant the first time the catalogue type is used there (ADR-082).</summary>
public sealed record CatalogueSeedItem(string Code, string Label, int SortOrder, string? ParentCode = null, string? ColorHex = null);

/// <summary>
/// A business list that tenants may customise without changing what the system does (ADR-082): lead sources, activity types, ticket
/// sub-categories… Declared in code by the owning module and synchronised into core.CatalogueType; the items are per tenant
/// (core.CatalogueItem). Lists whose codes drive system logic (status machines, payment states, property statuses) are NOT catalogues.
/// </summary>
/// <param name="AllowCustomItems">Tenants may add their own top-level items.</param>
/// <param name="AllowChildren">Two levels: tenants may add child items under a top-level item (e.g. ticket sub-categories).</param>
/// <param name="AllowColor">Items may carry a display colour (#RRGGBB).</param>
/// <param name="SystemItemsLocked">System items drive logic somewhere: they can be relabelled and reordered but never deactivated.</param>
public sealed record CatalogueTypeDefinition(string TypeCode, string OwnerModule, string Name, string Description, bool AllowCustomItems,
    bool AllowChildren, bool AllowColor, IReadOnlyList<CatalogueSeedItem> Seeds, bool SystemItemsLocked = false)
{
    public static bool IsValidCode(string code) => System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z][A-Z0-9_]{0,49}$");
}

/// <summary>One item of a tenant's catalogue. <see cref="IsSystem"/>: seeded by the system (or from data that existed before the list became a
/// catalogue) – never deleted, only relabelled / reordered / deactivated. <see cref="IsUsed"/>: some record has stored the code.</summary>
public sealed record CatalogueItemView(long Id, string TypeCode, string Code, string Label, int SortOrder, bool IsActive, string? ParentCode,
    string? ColorHex, bool IsSystem, bool IsUsed, string RowVersion);

/// <summary>
/// Read side of the tenant catalogues for the modules (no permission: the labels of a business list are not sensitive; the caller checks its
/// own permission for what it stores).
/// </summary>
public interface ICatalogue
{
    /// <summary>Items of the current tenant, ordered (top level first, then children). Inactive ones only when asked (history display).</summary>
    Task<IReadOnlyList<CatalogueItemView>> ItemsAsync(string typeCode, bool includeInactive = false, CancellationToken ct = default);

    /// <summary>
    /// For NEW entry: the code must be an active item of the type (and, with <paramref name="parentCode"/>, a child of that top-level item, which
    /// must be active too). Returns the normalised code and marks the item as used (it can no longer be deleted). VALIDATION_ERROR on
    /// <paramref name="field"/> otherwise. Callers do not re-check an unchanged stored value, so deactivated items stay valid on old records.
    /// </summary>
    Task<string> RequireAsync(string typeCode, string? code, string field, string? parentCode = null, CancellationToken ct = default);
}
