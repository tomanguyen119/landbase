using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Handover;

public sealed record PortalHandoverDto(long Id, long TransactionId, long PropertyId, string? PropertyCode, short AttemptNo, string Status,
    DateTime? AppointmentAt, string? AppointmentLocation, DateTime? NoticeSentAt, DateTime? ActualHandoverAt, int OpenDefects);

/// <summary>
/// Customer portal (ADR-043): handovers of the signed-in customer's deals. The appointment is shown only once the notice was sent (an
/// appointment still being arranged is internal), and the status is the one the developer recorded – the portal never marks a handover.
/// </summary>
public sealed class CustomerPortalHandover(IDbSession db, ICurrentUser me, ISalesTransactionDirectory deals, IPropertySalesDirectory properties)
    : RepositoryBase(db)
{
    public async Task<IReadOnlyList<PortalHandoverDto>> HandoversAsync(CancellationToken ct = default)
    {
        var ids = await deals.CustomerTransactionIdsAsync(PortalAccess.Customer(me), ct);
        if (ids.Count == 0) return [];
        var rows = (await QueryAsync<PortalHandoverDto>("""
            SELECT i.Id, i.TransactionId, i.PropertyId, CAST(NULL AS nvarchar(50)) AS PropertyCode, i.AttemptNo, i.Status,
                   CASE WHEN i.NoticeSentAt IS NULL THEN NULL ELSE i.AppointmentAt END AS AppointmentAt,
                   CASE WHEN i.NoticeSentAt IS NULL THEN NULL ELSE i.AppointmentLocation END AS AppointmentLocation,
                   i.NoticeSentAt, i.ActualHandoverAt, d.OpenDefects
            FROM hdo.HandoverItem i
            OUTER APPLY (SELECT COUNT(*) AS OpenDefects FROM hdo.Defect x
                         WHERE x.ItemId = i.Id AND x.IsDeleted = 0 AND x.Status NOT IN ('CLOSED', 'CANCELLED')) d
            WHERE i.TransactionId IN @ids AND i.IsDeleted = 0
            ORDER BY i.Id DESC;
            """, new { ids })).ToList();
        var codes = await properties.CodesAsync(rows.Select(r => r.PropertyId).Distinct().ToList(), ct);
        return rows.Select(r => r with { PropertyCode = codes.GetValueOrDefault(r.PropertyId) }).ToList();
    }
}
