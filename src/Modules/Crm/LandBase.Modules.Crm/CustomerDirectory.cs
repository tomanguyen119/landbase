using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Crm;

/// <summary>
/// <see cref="ICustomerDirectory"/> for other modules (M09). No permission check here: the caller checks its own permission; visibility is by
/// the legal entity of the caller's document (the customer must be linked to it – BQ-37), never by a global lookup.
/// </summary>
internal sealed class CustomerDirectory(IDbSession db, CustomerService customers, IBusinessRules rules, IPiiProtector pii, CustomerProtectionService protection)
    : RepositoryBase(db), ICustomerDirectory
{
    /// <summary>LD-006 (<see cref="ICustomerProtection"/>).</summary>
    public Task<bool> CanTransactAsync(long customerId, long sellerUserId, long? agencyPartnerId, CancellationToken ct = default) =>
        protection.CanTransactAsync(customerId, sellerUserId, agencyPartnerId, ct);

    public async Task<string?> ContactPhoneAsync(long customerId, long legalEntityId, CancellationToken ct = default)
    {
        var cp = await FirstAsync<(string Channel, byte[] ValueEnc)>("""
            SELECT TOP (1) cp.Channel, cp.ValueEnc
            FROM crm.CustomerContactPoint cp JOIN crm.Customer c ON c.Id = cp.CustomerId
            WHERE cp.CustomerId = @customerId AND cp.IsActive = 1 AND cp.Channel IN ('PHONE', 'ZALO') AND c.IsDeleted = 0 AND c.Status = 'ACTIVE'
              AND EXISTS (SELECT 1 FROM crm.CustomerEntityLink l WHERE l.CustomerId = c.Id AND l.LegalEntityId = @legalEntityId)
            ORDER BY CASE cp.Channel WHEN 'PHONE' THEN 0 ELSE 1 END, cp.IsPrimary DESC, cp.Id;
            """, new { customerId, legalEntityId });
        return cp == default ? null : pii.Decrypt(cp.ValueEnc, PiiPurpose.ForChannel(cp.Channel));
    }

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
