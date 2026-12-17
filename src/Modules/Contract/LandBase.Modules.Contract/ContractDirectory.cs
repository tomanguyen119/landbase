using LandBase.Modules.Contract.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Contract;

public sealed class ContractDirectory(IDbSession db) : RepositoryBase(db), IContractDirectory
{
    public Task<ContractInfo?> GetAsync(long contractId, CancellationToken ct = default) =>
        FirstAsync<ContractInfo>("""
            SELECT Id, ContractNo, LegalEntityId, TransactionId, ProjectId, PropertyId, Status, ContractValueIncVat, SignedDate, EffectiveDate, SignedVerifiedAt
            FROM ctr.Contract WHERE Id = @contractId AND IsDeleted = 0;
            """, new { contractId });
}
