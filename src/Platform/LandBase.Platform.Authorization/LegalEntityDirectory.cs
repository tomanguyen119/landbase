using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Authorization;

/// <summary>Legal entity facts printed on generated documents (ADR-085). No permission check: the caller checks its own; RLS keeps the tenant.</summary>
internal sealed class LegalEntityDirectory(IDbSession db) : RepositoryBase(db), ILegalEntityDirectory
{
    public Task<LegalEntityInfo?> GetAsync(long legalEntityId, CancellationToken ct = default) =>
        FirstAsync<LegalEntityInfo>("""
            SELECT Id, LegalEntityCode, LegalName, ShortName, TaxCode, EnterpriseRegNo, RegisteredAddress, LegalRepName, LegalRepTitle, HasForeignInvestment
            FROM core.LegalEntity WHERE Id = @legalEntityId AND IsDeleted = 0;
            """, new { legalEntityId });
}
