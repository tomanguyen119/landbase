using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;

namespace LandBase.Modules.Agency.Commission;

/// <summary>One agency deal with everything the commission engine needs: M09 facts, the property type (M06) and the principal money collected (M12).</summary>
public sealed record AgencyDeal(AgencyDealFacts Facts, string? PropertyType, IReadOnlyList<CollectedMoney> Collections);

/// <summary>Where the commission engine reads deals from (other modules' Contracts only; row-level security applies).</summary>
public interface IAgencyDealSource
{
    Task<IReadOnlyList<AgencyDeal>> DealsAsync(long? partnerId, CancellationToken ct = default);
}

public sealed class AgencyDealSource(IAgencySalesFeed sales, IPropertyTypeDirectory types, ICollectionQuery collection) : IAgencyDealSource
{
    public async Task<IReadOnlyList<AgencyDeal>> DealsAsync(long? partnerId, CancellationToken ct = default)
    {
        var facts = await sales.AgencyDealsAsync(partnerId, ct);
        if (facts.Count == 0) return [];
        var typeCodes = await types.TypeCodesAsync(facts.Select(f => f.PropertyId).Distinct().ToList(), ct);
        var money = (await collection.PrincipalCollectionsAsync(facts.Select(f => f.TransactionId).ToList(), ct)).ToLookup(m => m.TransactionId);
        return facts.Select(f => new AgencyDeal(f, typeCodes.GetValueOrDefault(f.PropertyId), money[f.TransactionId].ToList())).ToList();
    }
}
