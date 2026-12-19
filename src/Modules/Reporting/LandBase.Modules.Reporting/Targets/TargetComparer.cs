using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting.Targets;

public sealed record TargetAchievementRowDto(string Period, DateOnly From, DateOnly To, decimal? Actual, TargetComparisonDto Comparison);
public sealed record TargetAchievementDto(string MetricCode, string MetricName, string Unit, string Definition, string PeriodType, long? ProjectId,
    IReadOnlyList<TargetAchievementRowDto> Rows, decimal? TotalActual, TargetComparisonDto Total);

/// <summary>
/// Approved target of a metric for a date range and scope, compared with an actual (ADR-102). Only whole-legal-entity or project targets are compared
/// (department / agency targets have no actual source in the dictionary yet). The range must be made of whole target periods – nothing is pro-rated.
/// Visible only with rpt.target.view; legal entities come from RLS / the working context.
/// </summary>
public sealed class TargetComparer(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects) : RepositoryBase(db)
{
    public bool CanView => permissions.Has(ReportingPermissions.TargetView);

    /// <param name="scope">The viewer's project scope of the actual: a legal-entity target is compared only when it reaches every project of the
    /// legal entities (scope "all", or a legal-entity / project list that contains them all); otherwise PARTIAL_SCOPE.</param>
    public async Task<TargetComparisonDto> CompareAsync(string metric, DateOnly? from, DateOnly? to, long? projectId, long? legalEntityId,
        ProjectAccess scope, decimal? actual)
    {
        if (from is not { } a || to is not { } b) return new TargetComparisonDto("NO_DATE_RANGE", metric, Actual: actual);
        var les = legalEntityId is { } le ? [le] : me.LegalEntityIds.ToList();
        if (projectId is null && !scope.All && !(await projects.ListProjectIdsAsync(les)).All(scope.Allows))
            return new TargetComparisonDto("PARTIAL_SCOPE", metric, Actual: actual, From: a, To: b);
        var lines = (await QueryAsync<(long LegalEntityId, DateTime PeriodStart, DateTime PeriodEnd, decimal TargetValue)>("""
            SELECT p.LegalEntityId, CAST(l.PeriodStart AS datetime2) AS PeriodStart, CAST(l.PeriodEnd AS datetime2) AS PeriodEnd, l.TargetValue
            FROM rpt.TargetLine l JOIN rpt.TargetPlan p ON p.Id = l.PlanId AND p.Status = 'APPROVED' AND p.IsDeleted = 0
            WHERE l.MetricCode = @metric AND l.DepartmentId IS NULL AND l.AgencyPartnerId IS NULL
              AND ((@projectId IS NULL AND l.ProjectId IS NULL) OR l.ProjectId = @projectId)
              AND p.LegalEntityId IN @les AND l.PeriodStart <= @b AND l.PeriodEnd >= @a;
            """, new { metric, projectId, les = les.DefaultIfEmpty(-1).ToArray(), a, b })).ToList();
        if (lines.Count == 0) return new TargetComparisonDto("NO_TARGET", metric, Actual: actual, From: a, To: b);
        if (lines.Any(l => DateOnly.FromDateTime(l.PeriodStart) < a || DateOnly.FromDateTime(l.PeriodEnd) > b))
            return new TargetComparisonDto("PERIOD_MISMATCH", metric, Actual: actual, From: a, To: b);
        var days = b.DayNumber - a.DayNumber + 1;
        var groups = projectId is null ? les.Select(x => (long?)x).ToList() : [null];
        foreach (var g in groups)
        {
            var own = lines.Where(l => g is null || l.LegalEntityId == g).ToList();
            if (own.Count == 0) return new TargetComparisonDto("PARTIAL_SCOPE", metric, Actual: actual, From: a, To: b);
            if (own.Sum(l => DateOnly.FromDateTime(l.PeriodEnd).DayNumber - DateOnly.FromDateTime(l.PeriodStart).DayNumber + 1) != days)
                return new TargetComparisonDto("PARTIAL_PERIOD", metric, Actual: actual, From: a, To: b);
        }
        var target = lines.Sum(l => l.TargetValue);
        if (actual is not { } act) return new TargetComparisonDto("NO_ACTUAL", metric, target, From: a, To: b);
        return new TargetComparisonDto("OK", metric, target, act, target == 0 ? null : Math.Round(act * 100m / target, 2), act - target, a, b);
    }
}

/// <summary>
/// "Vs target" for Report Studio (ADR-102): a dictionary metric period by period (month / quarter / year) with its approved target, achievement and
/// variance. The actual uses the same definition, permission and project scope as the executive dashboard (07); needs rpt.report.view,
/// rpt.target.view and the metric's source permission.
/// </summary>
public sealed class TargetAchievementService(IPermissionChecker permissions, IProjectAccess access, DashboardService dashboard, TargetComparer comparer)
{
    public async Task<TargetAchievementDto> GetAsync(string? metricCode, string? periodType, DateOnly? from, DateOnly? to, long? projectId,
        CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        permissions.Ensure(ReportingPermissions.TargetView);
        var code = (metricCode ?? "").Trim().ToUpperInvariant();
        if (!TargetService.Targetable.ContainsKey(code)) throw ValidationException.For("metric", "Chỉ số không có chỉ tiêu.");
        var pt = Input.OneOf(periodType, "periodType", TargetService.PeriodTypes);
        var a = Input.Required(from, "from");
        var b = Input.Required(to, "to");
        if (b < a) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        var metric = TargetService.MetricOf(code);
        permissions.Ensure(metric.Permission);
        var scope = await access.ForPermissionAsync(metric.Permission, ct);
        if (projectId is { } pid && !scope.Allows(pid)) throw new AccessDeniedException("PROJECT_FORBIDDEN", "Dự án ngoài phạm vi được xem.");
        var periods = TargetPeriods.Between(pt, a, b);
        if (periods.Count > 60) throw ValidationException.For("from", "Tối đa 60 kỳ.");
        var rows = new List<TargetAchievementRowDto>();
        foreach (var (s, e) in periods)
        {
            var actual = await dashboard.ValueAsync(metric, scope, projectId, s, e);
            rows.Add(new TargetAchievementRowDto(TargetPeriods.Label(pt, s), s, e, actual,
                await comparer.CompareAsync(code, s, e, projectId, null, scope, actual)));
        }
        var totalActual = rows.Sum(r => r.Actual ?? 0m);
        var total = await comparer.CompareAsync(code, periods[0].Start, periods[^1].End, projectId, null, scope, totalActual);
        return new TargetAchievementDto(code, metric.Name, metric.Unit, metric.Definition, pt, projectId, rows, totalActual, total);
    }
}
