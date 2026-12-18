using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Sales;

public sealed record PortalTransactionDto(long Id, string TransactionNo, long ProjectId, long PropertyId, string? PropertyCode, string Status,
    bool IsActive, string PartyRole, decimal? OwnershipPct, DateTime StatusChangedAt);

/// <summary>
/// Customer portal (ADR-043): the deals the signed-in customer is a current party of. The customer comes from the user's own record
/// (<see cref="PortalAccess"/>), never from the request; no internal fields (sales user, channel, agency, prices before contract).
/// </summary>
public sealed class CustomerPortalSales(IDbSession db, ICurrentUser me, IPropertySalesDirectory properties) : RepositoryBase(db)
{
    public async Task<IReadOnlyList<PortalTransactionDto>> TransactionsAsync(CancellationToken ct = default)
    {
        var customerId = PortalAccess.Customer(me);
        var rows = (await QueryAsync<PortalTransactionDto>("""
            SELECT t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, CAST(NULL AS nvarchar(50)) AS PropertyCode, t.Status, t.IsActive,
                   x.PartyRole, x.OwnershipPct, t.StatusChangedAt
            FROM sal.[Transaction] t JOIN sal.TransactionParty x ON x.TransactionId = t.Id
            WHERE x.CustomerId = @customerId AND x.ValidTo IS NULL AND t.IsDeleted = 0 AND t.Status <> 'QUEUED'
            ORDER BY t.Id DESC;
            """, new { customerId })).ToList();
        var codes = await properties.CodesAsync(rows.Select(r => r.PropertyId).Distinct().ToList(), ct);
        return rows.Select(r => r with { PropertyCode = codes.GetValueOrDefault(r.PropertyId) }).ToList();
    }
}

public sealed record PortalAgencyDealDto(long Id, string TransactionNo, long ProjectId, long PropertyId, string? PropertyCode, long PrimaryCustomerId,
    string? CustomerName, string Status, bool IsActive, DateTime StatusChangedAt, DateTime CreatedAt);

/// <summary>
/// Agency portal (ADR-044): the deals sold through the signed-in agency (channel AGENCY, its partner). Customer name only – no identity
/// documents or contact details; no prices, deposits or internal notes.
/// </summary>
public sealed class AgencyPortalSales(IDbSession db, ICurrentUser me, IPropertySalesDirectory properties, Crm.Contracts.ICustomerDirectory customers)
    : RepositoryBase(db)
{
    public async Task<IReadOnlyList<PortalAgencyDealDto>> TransactionsAsync(CancellationToken ct = default)
    {
        var partnerId = PortalAccess.Agency(me);
        var rows = (await QueryAsync<PortalAgencyDealDto>("""
            SELECT TOP (500) t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, CAST(NULL AS nvarchar(50)) AS PropertyCode, t.PrimaryCustomerId,
                   CAST(NULL AS nvarchar(255)) AS CustomerName, t.Status, t.IsActive, t.StatusChangedAt, t.CreatedAt
            FROM sal.[Transaction] t
            WHERE t.SalesChannel = 'AGENCY' AND t.AgencyPartnerId = @partnerId AND t.IsDeleted = 0
            ORDER BY t.Id DESC;
            """, new { partnerId })).ToList();
        var codes = await properties.CodesAsync(rows.Select(r => r.PropertyId).Distinct().ToList(), ct);
        var names = await customers.NamesAsync(rows.Select(r => r.PrimaryCustomerId).Distinct().ToList(), ct);
        return rows.Select(r => r with { PropertyCode = codes.GetValueOrDefault(r.PropertyId), CustomerName = names.GetValueOrDefault(r.PrimaryCustomerId) })
            .ToList();
    }
}
