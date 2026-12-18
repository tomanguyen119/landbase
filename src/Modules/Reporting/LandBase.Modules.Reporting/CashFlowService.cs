using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting;

/// <summary>One month of the outlook. Null when the caller may not see that source.</summary>
public sealed record CashFlowMonthDto(string Month, decimal? ExpectedInflow, decimal? CommittedOutflow, decimal? Net);
/// <summary>
/// Expected cash flow (M18, ADR-052): <c>Overdue*</c> = due / expected before the current month and still open; months from the current one.
/// Inflow = customer installments still outstanding by due date (needs col.schedule.view); outflow = purchase orders issued but not yet
/// received, ex-VAT, by expected delivery date (needs pur.request.view) – not a supplier payment schedule (BQ-159). No assumption is added:
/// no collection rate, no payment terms.
/// </summary>
public sealed record CashFlowDto(DateOnly AsOf, long? ProjectId, decimal? OverdueInflow, decimal? OverdueOutflow, IReadOnlyList<CashFlowMonthDto> Months,
    bool InflowVisible, bool OutflowVisible);

public sealed class CashFlowService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, IClock clock) : RepositoryBase(db)
{
    private const string Col = "col.schedule.view", Pur = "pur.request.view";

    public async Task<CashFlowDto> GetAsync(long? projectId, int? months, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.DashboardView);
        var n = months ?? 12;
        if (n is < 1 or > 36) throw ValidationException.For("months", "1 – 36 tháng.");
        var today = clock.BusinessToday;
        var start = new DateOnly(today.Year, today.Month, 1);
        var end = start.AddMonths(n);

        var inflow = await SeriesAsync(Col, projectId, """
            SELECT CASE WHEN v.DueDate < @start THEN 'OVERDUE' ELSE CONVERT(char(7), v.DueDate, 126) END AS Bucket, SUM(v.OutstandingAmount) AS Amount
            FROM rpt.vw_Installment v
            WHERE v.Status IN ('NOT_DUE','DUE','PARTIALLY_PAID','OVERDUE') AND v.OutstandingAmount > 0 AND v.DueDate < @end {0}
            GROUP BY CASE WHEN v.DueDate < @start THEN 'OVERDUE' ELSE CONVERT(char(7), v.DueDate, 126) END;
            """, start, end, ct);
        var outflow = await SeriesAsync(Pur, projectId, """
            SELECT CASE WHEN v.ExpectedDate < @start THEN 'OVERDUE' ELSE CONVERT(char(7), v.ExpectedDate, 126) END AS Bucket, SUM(v.RemainingAmount) AS Amount
            FROM rpt.vw_PurchaseCommitment v
            WHERE v.ExpectedDate < @end {0}
            GROUP BY CASE WHEN v.ExpectedDate < @start THEN 'OVERDUE' ELSE CONVERT(char(7), v.ExpectedDate, 126) END;
            """, start, end, ct);

        var list = new List<CashFlowMonthDto>();
        for (var m = start; m < end; m = m.AddMonths(1))
        {
            var key = m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
            decimal? i = inflow is null ? null : inflow.GetValueOrDefault(key), o = outflow is null ? null : outflow.GetValueOrDefault(key);
            list.Add(new CashFlowMonthDto(key, i, o, i is null || o is null ? null : i - o));
        }
        return new CashFlowDto(today, projectId, inflow?.GetValueOrDefault("OVERDUE"), outflow?.GetValueOrDefault("OVERDUE"), list, inflow is not null, outflow is not null);
    }

    /// <summary>Amounts by bucket within the caller's project scope for the source permission; null when the permission or the project is not granted.</summary>
    private async Task<Dictionary<string, decimal>?> SeriesAsync(string permission, long? projectId, string sql, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (!permissions.Has(permission)) return null;
        var scope = await access.ForPermissionAsync(permission, ct);
        if (projectId is { } pid && !scope.Allows(pid)) return null;
        var rows = await QueryAsync<(string Bucket, decimal Amount)>(string.Format(System.Globalization.CultureInfo.InvariantCulture, sql,
            "AND (@all = 1 OR v.ProjectId IN @ids) AND (@projectId IS NULL OR v.ProjectId = @projectId)"),
            new { start, end, all = scope.All, ids = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId });
        return rows.ToDictionary(r => r.Bucket.Trim(), r => r.Amount);
    }
}
