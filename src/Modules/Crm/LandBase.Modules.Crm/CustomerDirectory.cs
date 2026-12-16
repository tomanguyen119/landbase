using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Crm;

/// <summary>
/// <see cref="ICustomerDirectory"/> for other modules (M09). No permission check here: the caller checks its own permission; visibility is by
/// the legal entity of the caller's document (the customer must be linked to it – BQ-37), never by a global lookup.
/// </summary>
internal sealed class CustomerDirectory(IDbSession db, CustomerService customers, IBusinessRules rules) : RepositoryBase(db), ICustomerDirectory
{
    public Task<CustomerSaleInfo?> GetAsync(long customerId, long legalEntityId, CancellationToken ct = default) =>
        FirstAsync<CustomerSaleInfo>("""
            SELECT c.Id, c.CustomerCode, c.FullName, c.CustomerType, c.IsForeigner, c.SegmentCode, c.Status, c.OwnerUserId, c.OwnerAgencyPartnerId,
                   c.ProtectedUntil,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM crm.CustomerIdentity i WHERE i.CustomerId = c.Id) THEN 1 ELSE 0 END AS bit) AS HasIdentity,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM crm.CustomerIdentity i WHERE i.CustomerId = c.Id AND i.VerifiedAt IS NOT NULL)
                        THEN 1 ELSE 0 END AS bit) AS HasVerifiedIdentity
            FROM crm.Customer c
            WHERE c.Id = @customerId AND c.IsDeleted = 0
              AND EXISTS (SELECT 1 FROM crm.CustomerEntityLink l WHERE l.CustomerId = c.Id AND l.LegalEntityId = @legalEntityId);
            """, new { customerId, legalEntityId });

    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> customerIds, CancellationToken ct = default)
    {
        if (customerIds.Count == 0) return new Dictionary<long, string>();
        var ids = customerIds.Distinct().ToArray();
        return (await QueryAsync<(long Id, string FullName)>("SELECT Id, FullName FROM crm.Customer WHERE Id IN @ids;", new { ids }))
            .ToDictionary(x => x.Id, x => x.FullName);
    }

    public async Task RequireConsentAsync(long customerId, long legalEntityId, string action, DateOnly date, string? entityType = null,
        long? entityId = null, CancellationToken ct = default)
    {
        var policy = await ConsentPolicy.RequireAsync(rules, legalEntityId, date, ct);
        var granted = await customers.ActivePurposesAsync(customerId);
        policy.RequireGranted(action, granted);
        if (entityType is not null && entityId is { } id)
            await rules.RecordEvaluationAsync(policy.Rule, entityType, id, JsonSerializer.Serialize(new { customerId, action }),
                JsonSerializer.Serialize(new { result = "GRANTED", purposes = policy.Purposes.Where(p => p.RequiredFor.Contains(action)).Select(p => p.Code) }), ct);
    }

    public Task LinkProjectAsync(long customerId, long projectId, long legalEntityId, string reason, CancellationToken ct = default) =>
        customers.LinkProjectAsync(customerId, projectId, legalEntityId, reason);
}
