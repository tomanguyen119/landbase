using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

public sealed record SalesFunnelQuery(long? ProjectId, DateOnly? From, DateOnly? To);
public sealed record SalesFunnelStage(string Code, string Name, int Count);
public sealed record SalesFunnelRates(decimal? LeadToQualifiedPct, decimal? LeadToCustomerPct, decimal? OpportunityWinPct, decimal? HoldToDepositPct,
    decimal? DepositToContractPct);
public sealed record SalesPersonFigures(long SalesUserId, int Holds, int Deposits, int ContractsSigned, int Cancelled, decimal DepositedValue);
public sealed record SalesFunnelDto(long? ProjectId, DateOnly From, DateOnly To, IReadOnlyList<SalesFunnelStage> Stages, SalesFunnelRates Rates,
    int HoldsReleasedOrExpired, int Cancelled, decimal DepositedValue, IReadOnlyList<SalesPersonFigures> BySalesPerson, string Basis);

/// <summary>
/// ADR-116 (A05 audit): the sales funnel of a period – leads, qualified, converted, opportunities, site visits, holds, deposits, contracts signed –
/// with conversion rates and figures per sales person (KPI). Event counts: each number counts what happened in the period (a lead created, a hold
/// placed, a deposit created, a contract signed), not a cohort followed through. Project scope of sal.report.view; CRM numbers come from M08 through
/// <see cref="ICrmFunnelSource"/>. Values are the total price of the accepted quotation of each deposit (VND), never money received (that is M12).
/// </summary>
public sealed class SalesFunnelService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, IClock clock, ICrmFunnelSource? crm = null)
    : RepositoryBase(db)
{
    public const string Basis = "EVENTS_IN_PERIOD";

    public async Task<SalesFunnelDto> GetAsync(SalesFunnelQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.ReportView);
        var to = q.To ?? clock.BusinessToday;
        var from = q.From ?? new DateOnly(to.Year, to.Month, 1);
        if (from > to) throw ValidationException.For("from", "Từ ngày phải trước đến ngày.");
        if (to.DayNumber - from.DayNumber > 366) throw ValidationException.For("to", "Tối đa 366 ngày.");
        var scope = await access.ForPermissionAsync(SalesPermissions.ReportView, ct);
        if (q.ProjectId is { } pid && !scope.Allows(pid)) throw new NotFoundException("Dự án", pid);
        IReadOnlyCollection<long>? projectIds = q.ProjectId is { } one ? [one] : scope.All ? null : scope.ProjectIds;
        var start = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), SystemClock.VietnamTimeZone);
        var end = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), SystemClock.VietnamTimeZone);
        var p = new { all = projectIds is null, ids = (projectIds ?? []).DefaultIfEmpty(-1).ToArray(), start, end };

        var people = (await QueryAsync<SalesPersonFigures>("""
            WITH ev AS (
                SELECT t.SalesUserId, 'HOLD' AS Kind, CAST(0 AS decimal(19,4)) AS Value
                FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId
                WHERE h.IsDeleted = 0 AND h.HeldAt >= @start AND h.HeldAt < @end AND (@all = 1 OR t.ProjectId IN @ids)
                UNION ALL
                SELECT t.SalesUserId, 'DEPOSIT', ISNULL(q.TotalPrice, 0)
                FROM sal.Deposit d JOIN sal.[Transaction] t ON t.Id = d.TransactionId LEFT JOIN sal.Quotation q ON q.Id = d.QuotationId
                WHERE d.IsDeleted = 0 AND d.CreatedAt >= @start AND d.CreatedAt < @end AND (@all = 1 OR t.ProjectId IN @ids)
                UNION ALL
                SELECT t.SalesUserId, CASE WHEN x.ToStatus = 'CONTRACT_SIGNED' THEN 'CONTRACT' ELSE 'CANCEL' END, 0
                FROM sal.TransactionStatusHistory x JOIN sal.[Transaction] t ON t.Id = x.TransactionId
                WHERE x.ToStatus IN ('CONTRACT_SIGNED', 'CANCELLED', 'TERMINATED')
                  AND x.CreatedAt >= @start AND x.CreatedAt < @end AND (@all = 1 OR t.ProjectId IN @ids))
            SELECT SalesUserId,
                   SUM(CASE WHEN Kind = 'HOLD' THEN 1 ELSE 0 END) AS Holds, SUM(CASE WHEN Kind = 'DEPOSIT' THEN 1 ELSE 0 END) AS Deposits,
                   SUM(CASE WHEN Kind = 'CONTRACT' THEN 1 ELSE 0 END) AS ContractsSigned, SUM(CASE WHEN Kind = 'CANCEL' THEN 1 ELSE 0 END) AS Cancelled,
                   CAST(SUM(Value) AS decimal(19,4)) AS DepositedValue
            FROM ev GROUP BY SalesUserId ORDER BY SalesUserId;
            """, p)).ToList();
        var releasedOrExpired = await ScalarAsync<int>("""
            SELECT COUNT(*) FROM sal.TransactionStatusHistory x JOIN sal.[Transaction] t ON t.Id = x.TransactionId
            WHERE x.FromStatus = 'HOLD' AND x.ToStatus IN ('RELEASED', 'EXPIRED') AND x.CreatedAt >= @start AND x.CreatedAt < @end
              AND (@all = 1 OR t.ProjectId IN @ids);
            """, p);
        var c = crm is null ? new CrmFunnelCounts(0, 0, 0, 0, 0, 0, 0, 0) : await crm.CountsAsync(projectIds, from, to, ct);
        int holds = people.Sum(x => x.Holds), deposits = people.Sum(x => x.Deposits), contracts = people.Sum(x => x.ContractsSigned);
        var stages = new List<SalesFunnelStage>
        {
            new("LEAD", "Lead mới", c.Leads), new("QUALIFIED", "Lead đạt", c.LeadsQualified), new("CONVERTED", "Lead thành khách hàng", c.LeadsConverted),
            new("OPPORTUNITY", "Cơ hội mới", c.Opportunities), new("SITE_VISIT", "Lượt xem nhà / dự án", c.SiteVisits), new("HOLD", "Giữ chỗ", holds),
            new("DEPOSIT", "Đặt cọc", deposits), new("CONTRACT", "Ký hợp đồng mua bán", contracts),
        };
        var rates = new SalesFunnelRates(Pct(c.LeadsQualified, c.Leads), Pct(c.LeadsConverted, c.Leads),
            Pct(c.OpportunitiesWon, c.OpportunitiesWon + c.OpportunitiesLost), Pct(deposits, holds), Pct(contracts, deposits));
        return new SalesFunnelDto(q.ProjectId, from, to, stages, rates, releasedOrExpired, people.Sum(x => x.Cancelled), people.Sum(x => x.DepositedValue),
            people, Basis);
    }

    /// <summary>Share in per cent, two decimals; null when nothing to divide by.</summary>
    internal static decimal? Pct(int part, int whole) => whole <= 0 ? null : Math.Round(100m * part / whole, 2, MidpointRounding.AwayFromZero);
}
