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

/// <summary>One month of plan vs actual (ADR-097). A null pair = the caller may not see that source.</summary>
public sealed record PlanActualMonthDto(string Month, decimal? PlannedIn, decimal? ActualIn, decimal? PlannedOut, decimal? ActualOut);
/// <summary>Actual payments of the period by cost code (null code = not given on the payment request).</summary>
public sealed record ActualByCostCodeDto(string? CostCode, decimal ActualOut);
/// <summary>
/// Plan vs actual cash flow (ADR-097) by month: plan = rpt.vw_CashPlan (installments by due date, committed purchase orders incl. VAT by expected
/// date + payment term days – ADR-052 sources, full amounts not what is left); actual = rpt.vw_CashActual (confirmed receipts, payments, reversals).
/// Plan inflow needs col.schedule.view, plan outflow pur.request.view, actuals fin.cash.view. Filters: legal entity, project, cost code (actual
/// outflow only: the plan has no cost code on the inflow side).
/// </summary>
public sealed record PlanActualDto(DateOnly From, DateOnly To, long? LegalEntityId, long? ProjectId, string? CostCode, IReadOnlyList<PlanActualMonthDto> Months,
    IReadOnlyList<ActualByCostCodeDto> ActualByCostCode, bool PlanInVisible, bool PlanOutVisible, bool ActualVisible);

public sealed class CashFlowService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, IClock clock) : RepositoryBase(db)
{
    private const string Col = "col.schedule.view", Pur = "pur.request.view", Cash = "fin.cash.view";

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

    public async Task<PlanActualDto> PlanActualAsync(DateOnly? from, DateOnly? to, long? legalEntityId, long? projectId, string? costCode,
        CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.DashboardView);
        var today = clock.BusinessToday;
        var start = from is { } f ? new DateOnly(f.Year, f.Month, 1) : new DateOnly(today.Year, 1, 1);
        var endMonth = to is { } t ? new DateOnly(t.Year, t.Month, 1) : new DateOnly(today.Year, today.Month, 1).AddMonths(2);
        if (endMonth < start) throw ValidationException.For("to", "Đến tháng phải sau từ tháng.");
        if ((endMonth.Year - start.Year) * 12 + endMonth.Month - start.Month >= 36) throw ValidationException.For("to", "Tối đa 36 tháng.");
        var end = endMonth.AddMonths(1);
        var code = string.IsNullOrWhiteSpace(costCode) ? null : costCode.Trim().ToUpperInvariant();
        // The view, date column and direction come from constants here (never from the request); {0} is the project scope filter.
        static string Sql(string view, string date, string direction, bool withCode) =>
            "SELECT CONVERT(char(7), " + date + ", 126) AS Bucket, SUM(v.Amount) AS Amount FROM " + view + " v" +
            " WHERE v.Direction = '" + direction + "' AND " + date + " >= @start AND " + date + " < @end AND (@le IS NULL OR v.LegalEntityId = @le)" +
            (withCode ? " AND (@code IS NULL OR v.CostCode = @code)" : "") + " {0}" +
            " GROUP BY CONVERT(char(7), " + date + ", 126);";
        var p = new { le = legalEntityId, code };
        var planIn = await SeriesAsync(Col, projectId, Sql("rpt.vw_CashPlan", "v.PlanDate", "IN", false), start, end, ct, p);
        var planOut = code is null ? await SeriesAsync(Pur, projectId, Sql("rpt.vw_CashPlan", "v.PlanDate", "OUT", false), start, end, ct, p) : null;
        var actualIn = code is null ? await SeriesAsync(Cash, projectId, Sql("rpt.vw_CashActual", "v.ActualDate", "IN", false), start, end, ct, p) : null;
        var actualOut = await SeriesAsync(Cash, projectId, Sql("rpt.vw_CashActual", "v.ActualDate", "OUT", true), start, end, ct, p);
        if (code is not null) planIn = null;

        var byCode = new List<ActualByCostCodeDto>();
        if (actualOut is not null)
        {
            var scope = await access.ForPermissionAsync(Cash, ct);
            byCode = (await QueryAsync<ActualByCostCodeDto>("""
                SELECT v.CostCode, SUM(v.Amount) AS ActualOut FROM rpt.vw_CashActual v
                WHERE v.Direction = 'OUT' AND v.ActualDate >= @start AND v.ActualDate < @end AND (@le IS NULL OR v.LegalEntityId = @le)
                  AND (@code IS NULL OR v.CostCode = @code) AND (@all = 1 OR v.ProjectId IN @ids) AND (@projectId IS NULL OR v.ProjectId = @projectId)
                GROUP BY v.CostCode ORDER BY SUM(v.Amount) DESC;
                """, new { start, end, le = legalEntityId, code, all = scope.All, ids = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId })).ToList();
        }
        var months = new List<PlanActualMonthDto>();
        for (var m = start; m < end; m = m.AddMonths(1))
        {
            var key = m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
            months.Add(new PlanActualMonthDto(key, planIn is null ? null : planIn.GetValueOrDefault(key), actualIn is null ? null : actualIn.GetValueOrDefault(key),
                planOut is null ? null : planOut.GetValueOrDefault(key), actualOut is null ? null : actualOut.GetValueOrDefault(key)));
        }
        return new PlanActualDto(start, end.AddDays(-1), legalEntityId, projectId, code, months, byCode, planIn is not null, planOut is not null,
            actualOut is not null);
    }

    /// <summary>Amounts by bucket within the caller's project scope for the source permission; null when the permission or the project is not granted.</summary>
    private async Task<Dictionary<string, decimal>?> SeriesAsync(string permission, long? projectId, string sql, DateOnly start, DateOnly end, CancellationToken ct,
        object? extra = null)
    {
        if (!permissions.Has(permission)) return null;
        var scope = await access.ForPermissionAsync(permission, ct);
        if (projectId is { } pid && !scope.Allows(pid)) return null;
        var rows = await QueryAsync<(string Bucket, decimal Amount)>(string.Format(System.Globalization.CultureInfo.InvariantCulture, sql,
            "AND (@all = 1 OR v.ProjectId IN @ids) AND (@projectId IS NULL OR v.ProjectId = @projectId)"),
            Params(new { start, end, all = scope.All, ids = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId }, extra));
        return rows.ToDictionary(r => r.Bucket.Trim(), r => r.Amount);
    }

    private static Dapper.DynamicParameters Params(object first, object? extra)
    {
        var d = new Dapper.DynamicParameters(first);
        if (extra is not null) d.AddDynamicParams(extra);
        return d;
    }
}
