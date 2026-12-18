using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency;

public sealed record PortalAgencyContractDto(long Id, string ContractNo, long ProjectId, DateOnly ValidFrom, DateOnly ValidTo, short? MaxActiveHolds,
    string Status, bool InForce);
public sealed record PortalUnitDto(long PropertyId, string PropertyCode, long ProjectId, long SubdivisionId, string SalesStatus, bool Available,
    string ContractNo, bool IsExclusive);

/// <summary>
/// Agency portal (ADR-044): the distribution contracts of the signed-in agency's partner (approved ones only – drafts stay internal) and the
/// units allocated to its contracts that are in force today (nothing while the partner is suspended), with their sales status. No commission terms, prices or other agencies' data.
/// </summary>
public sealed class AgencyPortal(IDbSession db, ICurrentUser me, IPropertySalesDirectory properties, IClock clock) : RepositoryBase(db)
{
    public async Task<IReadOnlyList<PortalAgencyContractDto>> ContractsAsync(CancellationToken ct = default)
    {
        var partnerId = PortalAccess.Agency(me);
        return (await QueryAsync<PortalAgencyContractDto>("""
            SELECT Id, ContractNo, ProjectId, ValidFrom, ValidTo, MaxActiveHolds, Status,
                   CAST(CASE WHEN Status = 'ACTIVE' AND @today BETWEEN ValidFrom AND ValidTo THEN 1 ELSE 0 END AS bit) AS InForce
            FROM agy.AgencyContract
            WHERE PartnerId = @partnerId AND IsDeleted = 0 AND Status IN ('ACTIVE', 'SUSPENDED', 'EXPIRED', 'TERMINATED')
            ORDER BY ValidFrom DESC, Id DESC;
            """, new { partnerId, today = clock.BusinessToday })).ToList();
    }

    public async Task<IReadOnlyList<PortalUnitDto>> UnitsAsync(CancellationToken ct = default)
    {
        var partnerId = PortalAccess.Agency(me);
        var allocations = (await QueryAsync<(string ContractNo, long? PropertyId, long? SubdivisionId, bool IsExclusive)>("""
            SELECT c.ContractNo, a.PropertyId, a.SubdivisionId, a.IsExclusive
            FROM agy.DistributionAllocation a JOIN agy.AgencyContract c ON c.Id = a.ContractId
                 JOIN agy.AgencyPartner p ON p.Id = c.PartnerId AND p.Status = 'ACTIVE'
            WHERE c.PartnerId = @partnerId AND c.IsDeleted = 0 AND c.Status = 'ACTIVE' AND @today BETWEEN c.ValidFrom AND c.ValidTo
              AND a.Status = 'ACTIVE' AND @today >= a.ValidFrom AND (a.ValidTo IS NULL OR @today <= a.ValidTo);
            """, new { partnerId, today = clock.BusinessToday })).ToList();
        if (allocations.Count == 0) return [];
        var units = await properties.UnitsAsync(allocations.Where(a => a.PropertyId is not null).Select(a => a.PropertyId!.Value).ToList(),
            allocations.Where(a => a.SubdivisionId is not null).Select(a => a.SubdivisionId!.Value).ToList(), ct);
        return units.Select(u =>
        {
            // a unit named on its own wins over its subdivision; exclusive wins over shared
            var a = allocations.Where(x => x.PropertyId == u.Id || x.SubdivisionId == u.SubdivisionId)
                .OrderByDescending(x => x.PropertyId == u.Id).ThenByDescending(x => x.IsExclusive).First();
            return new PortalUnitDto(u.Id, u.PropertyCode, u.ProjectId, u.SubdivisionId, u.SalesStatus, u.SalesStatus == "AVAILABLE", a.ContractNo,
                a.IsExclusive);
        }).ToList();
    }
}
