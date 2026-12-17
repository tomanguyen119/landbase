using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

public sealed record InstallmentListQuery(long? ProjectId, string? Status, bool OverdueOnly = false, DateOnly? DueTo = null, int Page = 1, int PageSize = 50);

public sealed record InstallmentAgingDto(long Id, long TransactionId, string? TransactionNo, long ProjectId, string ScheduleNo, string ScheduleKind, short SeqNo,
    string InstallmentName, string Component, DateOnly? DueDate, short GraceDays, decimal AmountDue, decimal AmountPaid, decimal Outstanding, string Status,
    int DaysPastDue);

public sealed record InstallmentAgingTotals(long Count, decimal Outstanding, decimal OverdueOutstanding);

public sealed record InstallmentAgingPage(IReadOnlyList<InstallmentAgingDto> Items, int Page, int PageSize, long Total, InstallmentAgingTotals Totals);

/// <summary>
/// Receivables by installment (03 §3.8, ADR-021): open installments of current, active schedules in the user's project scope, oldest due first,
/// with days past the due date. Read only; late interest and dunning are later slices (BQ-18, BQ-68).
/// </summary>
public sealed class InstallmentQueries(IDbSession db, IPermissionChecker permissions, IProjectAccess access, ISalesTransactionDirectory deals, IClock clock)
    : RepositoryBase(db)
{
    public static readonly string[] OpenStatuses = ["NOT_DUE", "DUE", "PARTIALLY_PAID", "OVERDUE"];

    public async Task<InstallmentAgingPage> ListAsync(InstallmentListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ScheduleView);
        var scope = await access.ForPermissionAsync(CollectionPermissions.ScheduleView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var today = clock.BusinessToday;
        var p = new
        {
            q.ProjectId, status = Input.OptionalOneOf(q.Status, "status", OpenStatuses), q.OverdueOnly, q.DueTo, today, all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string from = """
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE i.IsDeleted = 0 AND s.IsDeleted = 0 AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND i.Status IN ('NOT_DUE','DUE','PARTIALLY_PAID','OVERDUE')
              AND (@all = 1 OR i.ProjectId IN @projectIds) AND (@ProjectId IS NULL OR i.ProjectId = @ProjectId) AND (@status IS NULL OR i.Status = @status)
              AND (@OverdueOnly = 0 OR i.Status = 'OVERDUE') AND (@DueTo IS NULL OR i.DueDate <= @DueTo)
            """;
        var totals = await FirstAsync<InstallmentAgingTotals>($"""
            SELECT COUNT_BIG(*) AS Count, ISNULL(SUM(i.AmountDue - i.AmountPaid - i.AmountWaived), 0) AS Outstanding,
                   ISNULL(SUM(CASE WHEN i.Status = 'OVERDUE' THEN i.AmountDue - i.AmountPaid - i.AmountWaived ELSE 0 END), 0) AS OverdueOutstanding
            {from};
            """, p) ?? new InstallmentAgingTotals(0, 0, 0);
        var items = (await QueryAsync<InstallmentAgingDto>($"""
            SELECT i.Id, i.TransactionId, CAST(NULL AS nvarchar(30)) AS TransactionNo, i.ProjectId, s.ScheduleNo, s.ScheduleKind, i.SeqNo, i.InstallmentName,
                   i.Component, i.DueDate, i.GraceDays, i.AmountDue, i.AmountPaid, i.AmountDue - i.AmountPaid - i.AmountWaived AS Outstanding, i.Status,
                   CASE WHEN i.DueDate IS NOT NULL AND i.DueDate < @today THEN DATEDIFF(DAY, i.DueDate, @today) ELSE 0 END AS DaysPastDue
            {from}
            ORDER BY CASE WHEN i.DueDate IS NULL THEN 1 ELSE 0 END, i.DueDate, i.TransactionId, i.SeqNo
            OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, p)).ToList();
        var numbers = await deals.NumbersAsync(items.Select(x => x.TransactionId).Distinct().ToList(), ct);
        items = items.Select(x => x with { TransactionNo = numbers.TryGetValue(x.TransactionId, out var n) ? n : null }).ToList();
        return new InstallmentAgingPage(items, page, size, totals.Count, totals);
    }
}
