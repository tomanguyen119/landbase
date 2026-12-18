using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary>
/// Party data for generated documents (ADR-085). Personal data is decrypted only for a caller holding crm.customer.pii.view (checked here too,
/// with its step-up) and every use is audited on the customer (which document source, which kinds – never the values).
/// </summary>
internal sealed class CustomerDocumentData(IDbSession db, IPermissionChecker permissions, IPiiProtector pii, IAuditLog audit) : RepositoryBase(db),
    ICustomerDocumentData
{
    public async Task<IReadOnlyList<CustomerDocumentParty>> PartiesAsync(IReadOnlyCollection<long> customerIds, long legalEntityId, bool includePii,
        string sourceEntity, long sourceId, CancellationToken ct = default)
    {
        if (customerIds.Count == 0) return [];
        if (includePii) permissions.Ensure(CrmPermissions.PiiView);
        var ids = customerIds.Distinct().ToArray();
        var customers = (await QueryAsync<(long Id, string CustomerCode, string FullName, string CustomerType, bool IsForeigner, string? NationalityCode,
                byte[]? DateOfBirthEnc)>("""
            SELECT c.Id, c.CustomerCode, c.FullName, c.CustomerType, c.IsForeigner, c.NationalityCode, c.DateOfBirthEnc
            FROM crm.Customer c
            WHERE c.Id IN @ids AND c.IsDeleted = 0
              AND EXISTS (SELECT 1 FROM crm.CustomerEntityLink l WHERE l.CustomerId = c.Id AND l.LegalEntityId = @legalEntityId);
            """, new { ids, legalEntityId })).ToDictionary(c => c.Id);
        if (!includePii)
            return ids.Where(customers.ContainsKey).Select(id => customers[id])
                .Select(c => new CustomerDocumentParty(c.Id, c.CustomerCode, c.FullName, c.CustomerType, c.IsForeigner, c.NationalityCode, null)).ToList();

        var visible = customers.Keys.ToArray();
        var identities = (await QueryAsync<(long CustomerId, string IdType, byte[] IdNumberEnc, DateTime? IssuedDate, string? IssuedPlace)>("""
            SELECT CustomerId, IdType, IdNumberEnc, IssuedDate, IssuedPlace FROM crm.CustomerIdentity
            WHERE CustomerId IN @visible ORDER BY IsPrimary DESC, CASE WHEN VerifiedAt IS NULL THEN 1 ELSE 0 END, Id;
            """, new { visible })).GroupBy(x => x.CustomerId).ToDictionary(g => g.Key, g => g.First());
        var contacts = (await QueryAsync<(long CustomerId, string Channel, string? AddressType, byte[] ValueEnc)>("""
            SELECT CustomerId, Channel, AddressType, ValueEnc FROM crm.CustomerContactPoint
            WHERE CustomerId IN @visible AND IsActive = 1 AND Channel IN ('PHONE', 'EMAIL', 'ADDRESS')
            ORDER BY IsPrimary DESC, CASE WHEN AddressType = 'PERMANENT' THEN 0 ELSE 1 END, Id;
            """, new { visible })).ToLookup(x => (x.CustomerId, x.Channel));
        var result = new List<CustomerDocumentParty>();
        foreach (var id in ids.Where(customers.ContainsKey))
        {
            var c = customers[id];
            identities.TryGetValue(id, out var identity);
            string? Contact(string channel) => contacts[(id, channel)].Select(x => pii.Decrypt(x.ValueEnc, PiiPurpose.ForChannel(channel))).FirstOrDefault();
            var data = new CustomerDocumentPii(identity == default ? null : identity.IdType,
                identity == default ? null : pii.Decrypt(identity.IdNumberEnc, PiiPurpose.IdNumber),
                identity.IssuedDate is { } d ? DateOnly.FromDateTime(d) : null, identity == default ? null : identity.IssuedPlace,
                c.DateOfBirthEnc is { } dob ? PiiValues.DecryptDateOfBirth(pii, dob) : null, Contact("ADDRESS"), Contact("PHONE"), Contact("EMAIL"));
            await audit.WriteAsync("PII_USED_IN_DOCUMENT", CustomerService.Entity, id, after: new { sourceEntity, sourceId,
                kinds = new[] { "IDENTITY", "DATE_OF_BIRTH", "ADDRESS", "PHONE", "EMAIL" } }, legalEntityId: legalEntityId, ct: ct);
            result.Add(new CustomerDocumentParty(c.Id, c.CustomerCode, c.FullName, c.CustomerType, c.IsForeigner, c.NationalityCode, data));
        }
        return result;
    }
}
