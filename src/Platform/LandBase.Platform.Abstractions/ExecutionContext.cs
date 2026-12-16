namespace LandBase.Platform.Abstractions;

/// <summary>
/// Who is acting, for which tenant and legal entities. Written to SQL Server SESSION_CONTEXT (read-only) on every connection
/// so row-level security can enforce tenant / legal-entity isolation (05-AUTHORIZATION §4.1).
/// </summary>
public sealed record DataContext
{
    public long? TenantId { get; init; }
    public long? UserId { get; init; }
    /// <summary>Legal entities whose rows the actor may see for this unit of work (LE_ctx). Empty ⇒ no business row is visible.</summary>
    public IReadOnlyList<long> LegalEntityIds { get; init; } = [];
    /// <summary>Cross-tenant infrastructure work only (Worker login that is a member of landbase_system). The API never sets it.</summary>
    public bool IsSystem { get; init; }
    public string? CorrelationId { get; init; }

    public static DataContext ForUser(long tenantId, long userId, IEnumerable<long> legalEntityIds, string? correlationId = null) =>
        new() { TenantId = tenantId, UserId = userId, LegalEntityIds = Normalize(legalEntityIds), CorrelationId = correlationId };

    public static DataContext System(long? tenantId = null, string? correlationId = null) =>
        new() { TenantId = tenantId, IsSystem = true, CorrelationId = correlationId };

    /// <summary>Comma-separated, sorted, distinct, no spaces – the exact format the RLS predicate expects.</summary>
    public string LegalEntityIdsCsv => string.Join(',', LegalEntityIds);

    /// <summary>Value equality including the legal-entity list (a record compares list references by default).</summary>
    public bool Equals(DataContext? other) =>
        other is not null && TenantId == other.TenantId && UserId == other.UserId && IsSystem == other.IsSystem
        && CorrelationId == other.CorrelationId && LegalEntityIds.SequenceEqual(other.LegalEntityIds);

    public override int GetHashCode() => HashCode.Combine(TenantId, UserId, IsSystem, CorrelationId, LegalEntityIdsCsv);

    private static IReadOnlyList<long> Normalize(IEnumerable<long> ids)
    {
        var list = ids.Where(i => i > 0).Distinct().Order().ToList();
        if (list.Count > 400) throw new InvalidOperationException("Too many legal entities in one data context (max 400).");
        return list;
    }
}

/// <summary>Provides the data context of the current request / job.</summary>
public interface IDataContextAccessor
{
    DataContext Current { get; }
}

/// <summary>Mutable holder for one scope (request or job). Set once, before the first database access.</summary>
public sealed class ScopedDataContextAccessor : IDataContextAccessor
{
    private DataContext? _current;

    public DataContext Current => _current ?? new DataContext();

    public void Set(DataContext context)
    {
        if (_current is not null && _current != context)
            throw new InvalidOperationException("The data context of a scope cannot be changed once set (open a new scope).");
        _current = context;
    }
}
