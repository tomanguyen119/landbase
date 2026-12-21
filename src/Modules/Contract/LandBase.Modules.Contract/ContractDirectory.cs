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

/// <summary><see cref="IContractPortfolio"/>: main sale contracts of a project as of a day (signed on or before it). RLS applies.</summary>
public sealed class ContractPortfolioQuery(IDbSession db) : RepositoryBase(db), IContractPortfolio
{
    public async Task<ContractPortfolio> ForProjectAsync(long projectId, DateOnly asOf, CancellationToken ct = default) =>
        await FirstAsync<ContractPortfolio>("""
            SELECT ISNULL(SUM(CASE WHEN s.Signed = 1 THEN 1 ELSE 0 END), 0) AS SignedCount,
                   ISNULL(SUM(CASE WHEN s.Signed = 1 THEN c.ContractValueExVat ELSE 0 END), 0) AS SignedValueExVat,
                   ISNULL(SUM(CASE WHEN s.Signed = 1 THEN c.VatAmount ELSE 0 END), 0) AS SignedVatAmount,
                   ISNULL(SUM(CASE WHEN s.Signed = 1 THEN c.ContractValueIncVat ELSE 0 END), 0) AS SignedValueIncVat,
                   ISNULL(SUM(CASE WHEN s.Signed = 1 THEN c.MaintenanceFee ELSE 0 END), 0) AS SignedMaintenanceFee,
                   ISNULL(SUM(CASE WHEN c.Status IN ('DRAFT','CHECKING','LEGAL_REVIEW','PENDING_APPROVAL','APPROVED','SENT_FOR_SIGNING') THEN 1 ELSE 0 END), 0)
                       AS InProgressCount,
                   ISNULL(SUM(CASE WHEN c.Status IN ('DRAFT','CHECKING','LEGAL_REVIEW','PENDING_APPROVAL','APPROVED','SENT_FOR_SIGNING')
                                   THEN c.ContractValueIncVat ELSE 0 END), 0) AS InProgressValueIncVat,
                   ISNULL(SUM(CASE WHEN c.Status IN ('LIQUIDATED','TERMINATED') THEN 1 ELSE 0 END), 0) AS EndedCount
            FROM ctr.Contract c
            CROSS APPLY (SELECT CASE WHEN c.Status = 'SIGNED' AND c.SignedDate <= @asOf THEN 1 ELSE 0 END AS Signed) s
            WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND c.Direction = 'SALE'
              AND c.ContractKind IN ('SALE_APARTMENT', 'SALE_HOUSE', 'LAND_USE_TRANSFER');
            """, new { projectId, asOf }) ?? new ContractPortfolio(0, 0, 0, 0, 0, 0, 0, 0);
}
