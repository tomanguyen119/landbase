using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Agency;

/// <summary>
/// Whether an agency may sell a unit (used by M09 before an AGENCY hold): partner ACTIVE, an ACTIVE contract of the unit's project in force on the
/// date, and an ACTIVE allocation of the unit (directly or through its subdivision) in force on the date.
/// </summary>
public sealed class AgencyDirectory(IDbSession db, IPropertySalesDirectory properties) : RepositoryBase(db), IAgencyDirectory
{
    public Task<string?> PartnerStatusAsync(long partnerId, CancellationToken ct = default) =>
        FirstAsync<string>("SELECT Status FROM agy.AgencyPartner WHERE Id = @partnerId AND IsDeleted = 0;", new { partnerId });

    public async Task<AgencySaleCheck> CheckSaleAsync(long partnerId, long propertyId, DateOnly onDate, CancellationToken ct = default)
    {
        var partner = await FirstAsync<string?>("SELECT Status FROM agy.AgencyPartner WHERE Id = @partnerId AND IsDeleted = 0;", new { partnerId });
        if (partner is null) return new(false, "AGY_PARTNER_NOT_FOUND", "Đối tác đại lý không tồn tại.", null, null);
        if (partner != "ACTIVE") return new(false, "AGY_PARTNER_NOT_ACTIVE", "Đối tác đại lý không ở trạng thái hoạt động.", null, null);
        var p = await properties.GetAsync(propertyId, ct);
        if (p is null) return new(false, "AGY_NOT_ALLOCATED", "Căn chưa được phân giỏ cho đại lý.", null, null);
        var c = await FirstAsync<(long Id, short? MaxActiveHolds)>("""
            SELECT TOP (1) c.Id, c.MaxActiveHolds
            FROM agy.AgencyContract c
            WHERE c.ProjectId = @ProjectId AND c.PartnerId = @partnerId AND c.Status = 'ACTIVE' AND c.IsDeleted = 0 AND @onDate BETWEEN c.ValidFrom AND c.ValidTo;
            """, new { partnerId, p.ProjectId, onDate });
        if (c == default) return new(false, "AGY_NO_ACTIVE_CONTRACT", "Đại lý không có hợp đồng phân phối đang hiệu lực cho dự án.", null, null);
        var allocated = await ScalarAsync<int>("""
            SELECT COUNT(*) FROM agy.DistributionAllocation a
            WHERE a.ContractId = @Id AND a.Status = 'ACTIVE' AND (a.PropertyId = @propertyId OR a.SubdivisionId = @SubdivisionId)
              AND @onDate >= a.ValidFrom AND (a.ValidTo IS NULL OR @onDate <= a.ValidTo);
            """, new { propertyId, p.SubdivisionId, c.Id, onDate });
        return allocated == 0
            ? new(false, "AGY_NOT_ALLOCATED", "Căn chưa được phân giỏ cho đại lý.", c.Id, c.MaxActiveHolds)
            : new(true, null, null, c.Id, c.MaxActiveHolds);
    }

    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> partnerIds, CancellationToken ct = default) =>
        partnerIds.Count == 0
            ? new Dictionary<long, string>()
            : (await QueryAsync<(long Id, string Name)>("SELECT Id, PartnerName FROM agy.AgencyPartner WHERE Id IN @partnerIds;", new { partnerIds }))
                .ToDictionary(x => x.Id, x => x.Name);

    public async Task<IReadOnlyDictionary<long, string>> CodesAsync(IReadOnlyCollection<long> partnerIds, CancellationToken ct = default) =>
        partnerIds.Count == 0
            ? new Dictionary<long, string>()
            : (await QueryAsync<(long Id, string Code)>("SELECT Id, PartnerCode FROM agy.AgencyPartner WHERE Id IN @partnerIds;", new { partnerIds }))
                .ToDictionary(x => x.Id, x => x.Code);
}
