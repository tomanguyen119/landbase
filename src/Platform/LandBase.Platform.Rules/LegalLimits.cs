using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Rules;

/// <summary>
/// Reads core.LegalLimit (ADR-095): national limits with effective dates, seeded and changed only by migration (the runtime login cannot write).
/// Values are cached for the request scope.
/// </summary>
public sealed class LegalLimitService(IDbSession db) : RepositoryBase(db), ILegalLimits
{
    private Dictionary<string, List<LegalLimitValue>>? cache;

    private async Task<List<LegalLimitValue>> AllAsync(string code)
    {
        cache ??= (await QueryAsync<LegalLimitValue>("""
            SELECT LimitCode, LimitName, ValuePct, EffectiveFrom, EffectiveTo, LegalReference FROM core.LegalLimit ORDER BY LimitCode, EffectiveFrom;
            """)).GroupBy(l => l.LimitCode).ToDictionary(g => g.Key, g => g.ToList());
        return cache.GetValueOrDefault(code) ?? [];
    }

    public async Task<LegalLimitValue?> OnAsync(string limitCode, DateOnly date, CancellationToken ct = default) =>
        (await AllAsync(limitCode)).LastOrDefault(l => l.EffectiveFrom <= date && (l.EffectiveTo is null || l.EffectiveTo >= date));

    public async Task<IReadOnlyList<LegalLimitValue>> OverlappingAsync(string limitCode, DateOnly from, DateOnly? to, CancellationToken ct = default) =>
        (await AllAsync(limitCode)).Where(l => l.EffectiveFrom <= (to ?? DateOnly.MaxValue) && (l.EffectiveTo ?? DateOnly.MaxValue) >= from).ToList();
}
