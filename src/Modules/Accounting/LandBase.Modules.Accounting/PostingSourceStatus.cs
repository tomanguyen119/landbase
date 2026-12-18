using LandBase.Modules.Accounting.Contracts;
using LandBase.Platform.Data;
using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Accounting;

/// <summary>
/// ADR-080: tells a source module whether its documents already have a live (not cancelled) journal entry and whether an ACTIVE posting rule
/// covers their (source type, variant) – same matching as the automatic drafts: exact variant first, then the rule without variant.
/// </summary>
internal sealed class PostingSourceStatus(IDbSession db) : RepositoryBase(db), IPostingSourceStatus
{
    public async Task<IReadOnlyList<PostingSourceState>> StatesAsync(long legalEntityId,
        IReadOnlyCollection<(string SourceType, string Variant, long SourceId)> sources, CancellationToken ct = default)
    {
        if (sources.Count == 0) return [];
        var types = sources.Select(s => s.SourceType).Distinct().ToArray();
        var rules = (await QueryAsync<(string SourceType, string? Variant)>("""
            SELECT SourceType, Variant FROM gl.PostingRule
            WHERE LegalEntityId = @legalEntityId AND Status = 'ACTIVE' AND IsDeleted = 0 AND SourceType IN @types;
            """, new { legalEntityId, types })).ToList();
        var ids = sources.Select(s => s.SourceId).Distinct().ToArray();
        var entries = (await QueryAsync<(string SourceType, long SourceId, string EntryNo, string Status)>("""
            SELECT SourceType, SourceId, EntryNo, Status FROM gl.JournalEntry
            WHERE LegalEntityId = @legalEntityId AND SourceType IN @types AND SourceId IN @ids AND Status <> 'CANCELLED' AND IsDeleted = 0;
            """, new { legalEntityId, types, ids })).ToDictionary(e => (e.SourceType, e.SourceId));
        return sources.Select(s =>
        {
            var found = entries.TryGetValue((s.SourceType, s.SourceId), out var e);
            var rule = rules.Any(r => r.SourceType == s.SourceType && (r.Variant == s.Variant || r.Variant is null));
            return new PostingSourceState(s.SourceType, s.SourceId, s.Variant, found ? e.EntryNo : null, found ? e.Status : null, rule);
        }).ToList();
    }
}
