using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Formulas;

/// <summary>
/// <see cref="IFormulaDirectory"/> (ADR-092): what a module may reference by code. A formula is visible to a scope when one of its non-expired
/// versions has no scope or the scope's legal entity / project; the approved version is the one the engine would pick on the date.
/// </summary>
internal sealed class FormulaDirectory(IDbSession db, FormulaStore store) : RepositoryBase(db), IFormulaDirectory
{
    public async Task<FormulaReference?> FindAsync(string code, long legalEntityId, long? projectId, DateOnly asOf, CancellationToken ct = default)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        return (await ReadAsync(null, c, legalEntityId, projectId, asOf)).FirstOrDefault();
    }

    public Task<IReadOnlyList<FormulaReference>> ListAsync(string groupCode, long legalEntityId, long? projectId, DateOnly asOf, CancellationToken ct = default) =>
        ReadAsync((groupCode ?? "").Trim().ToUpperInvariant(), null, legalEntityId, projectId, asOf, activeOnly: true);

    private async Task<IReadOnlyList<FormulaReference>> ReadAsync(string? group, string? code, long legalEntityId, long? projectId, DateOnly asOf,
        bool activeOnly = false)
    {
        var rows = (await QueryAsync<(string FormulaCode, string Name, string GroupCode, string ResultType, bool IsActive)>("""
            SELECT f.FormulaCode, f.Name, f.GroupCode, f.ResultType, f.IsActive FROM core.Formula f
            WHERE f.IsDeleted = 0 AND (@group IS NULL OR f.GroupCode = @group) AND (@code IS NULL OR f.FormulaCode = @code)
              AND (@activeOnly = 0 OR f.IsActive = 1)
              AND EXISTS (SELECT 1 FROM core.FormulaVersion v WHERE v.FormulaId = f.Id AND v.IsDeleted = 0 AND v.Status <> 'EXPIRED'
                          AND (v.ScopeLegalEntityId IS NULL OR v.ScopeLegalEntityId = @legalEntityId)
                          AND (v.ScopeProjectId IS NULL OR v.ScopeProjectId = @projectId))
            ORDER BY f.FormulaCode;
            """, new { group, code, activeOnly, legalEntityId, projectId })).ToList();
        var result = new List<FormulaReference>();
        foreach (var r in rows)
        {
            var approved = (await store.CandidatesAsync(r.FormulaCode, asOf, legalEntityId, projectId)).FirstOrDefault();
            result.Add(new FormulaReference(r.FormulaCode, r.Name, r.GroupCode, r.ResultType, r.IsActive, approved?.VersionNo));
        }
        return result;
    }
}
