using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Budget.Contracts;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Accounting.Finance;

/// <summary>Main sale contracts signed and in force – a legal commitment, not revenue.</summary>
public sealed record PositionContracts(int SignedCount, decimal SignedValueExVat, decimal SignedVatAmount, decimal SignedValueIncVat,
    decimal SignedMaintenanceFee, int InProgressCount, decimal InProgressValueIncVat, int EndedCount);

/// <summary>Customer receivables of the current schedules (what the customers still owe), by due date. Scheduled = Collected + Waived + Outstanding.</summary>
public sealed record PositionReceivables(int Schedules, decimal Scheduled, decimal Collected, decimal Waived, decimal Outstanding, decimal NotDue,
    decimal NoDueDate, decimal DueInGrace, decimal Overdue, decimal MaintenanceFeeOutstanding);

/// <summary>Money received from customers (confirmed receipts): allocated to installments, of which deposits, and still waiting for allocation.</summary>
public sealed record PositionCashIn(int ConfirmedReceipts, decimal Confirmed, decimal Allocated, decimal DepositAllocated, decimal Unallocated,
    int PendingReceipts, decimal Pending);

/// <summary>
/// Accounting revenue = credit − debit of POSTED journal lines of the project on accounts the accountants declared as REVENUE. Drafts and
/// submitted entries are shown apart and never counted. <see cref="RevenueAccounts"/> = 0: no revenue account declared for the legal entity.
/// </summary>
public sealed record PositionRevenue(decimal Recognised, decimal NotPostedYet, int RevenueAccounts, int PostedEntries);

/// <summary>
/// Costs: approved budget, purchase commitment (issued orders before VAT, ADR-032 / ADR-040 definition), value received, money paid to suppliers
/// and contractors (payments PAID, reversed excluded), customer refunds paid. Remaining budget = budget − committed (the M18 definition).
/// Null parts = the caller may not see that source.
/// </summary>
public sealed record PositionCosts(long? BudgetId, short? BudgetVersionNo, decimal? Budget, decimal? Committed, decimal? Received, decimal? RemainingBudget,
    decimal? PaidToSuppliers, decimal? CustomerRefundsPaid);

/// <summary>
/// Project finance position (A06 audit, ADR-117): the figures a real-estate developer must never mix, side by side and each from its own source –
/// contract value (M11), customer receivables (M12 schedules), money received (M12 receipts), accounting revenue (M17 ledger, posted only), costs
/// (M18 budget, M15 commitment, M17 payments). Nothing is derived from another layer: a deposit or a signed contract never shows up as revenue.
/// A part is null when the caller lacks its source permission or that permission does not reach the project.
/// </summary>
public sealed record ProjectFinancePositionDto(long ProjectId, long LegalEntityId, string ProjectCode, string ProjectName, DateOnly AsOf,
    PositionContracts? Contracts, PositionReceivables? Receivables, PositionCashIn? CashIn, PositionRevenue? Revenue, PositionCosts? Costs,
    IReadOnlyList<string> NotAvailable, int HiddenCount);

/// <summary>Read-only. Permission rpt.dashboard.view (like the plan-vs-actual cash flow) plus each part's source permission and project scope.</summary>
public sealed class ProjectFinancePositionService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IContractPortfolio contracts, ICollectionPosition collection, IBudgetPosition budgets, IProcurementCommitments commitments, IClock clock)
    : RepositoryBase(db)
{
    public const string ViewPermission = "rpt.dashboard.view";

    /// <summary>What the system does not compute (yet) – said plainly instead of an estimate (BQ-23, BQ-26, BQ-27).</summary>
    public static readonly string[] NotComputed =
    [
        "Giá vốn và lợi nhuận dự án: chưa có giá vốn hàng bán / trích trước giá vốn (BQ-26) – không tính lợi nhuận từ giá trị hợp đồng hay tiền thu.",
        "Doanh thu kế toán chỉ lấy từ bút toán đã ghi sổ trên tài khoản loại Doanh thu; thời điểm ghi nhận do Kế toán trưởng quyết định (BQ-27).",
        "Vốn chủ sở hữu / vốn vay / lãi vay vốn hóa của dự án: chưa có phân hệ nguồn vốn (BQ-23).",
    ];

    public async Task<ProjectFinancePositionDto> GetAsync(long projectId, DateOnly? asOf, CancellationToken ct = default)
    {
        permissions.Ensure(ViewPermission);
        var day = asOf ?? clock.BusinessToday;
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !await AllowsAsync(ViewPermission, projectId, ct)) throw new NotFoundException("Dự án", projectId);
        var hidden = 0;
        async Task<T?> Part<T>(string permission, Func<Task<T>> load) where T : class
        {
            if (await AllowsAsync(permission, projectId, ct)) return await load();
            hidden++;
            return null;
        }

        var contractPart = await Part("ctr.contract.view", async () =>
        {
            var c = await contracts.ForProjectAsync(projectId, day, ct);
            return new PositionContracts(c.SignedCount, c.SignedValueExVat, c.SignedVatAmount, c.SignedValueIncVat, c.SignedMaintenanceFee, c.InProgressCount,
                c.InProgressValueIncVat, c.EndedCount);
        });
        var receivablePart = await Part("col.schedule.view", async () =>
        {
            var r = await collection.ReceivablesAsync(projectId, day, ct);
            return new PositionReceivables(r.Schedules, r.Scheduled, r.Collected, r.Waived, r.Outstanding, r.NotDue, r.NoDueDate, r.DueInGrace, r.Overdue,
                r.MaintenanceFeeOutstanding);
        });
        var cashPart = await Part("pay.receipt.view", async () =>
        {
            var c = await collection.CashInAsync(projectId, day, ct);
            return new PositionCashIn(c.ConfirmedReceipts, c.Confirmed, c.Allocated, c.DepositAllocated, c.Unallocated, c.PendingReceipts, c.Pending);
        });
        var revenuePart = await Part(AccountingPermissions.JournalView, async () => await FirstAsync<PositionRevenue>("""
            SELECT ISNULL(SUM(CASE WHEN e.Status = 'POSTED' THEN l.Credit - l.Debit ELSE 0 END), 0) AS Recognised,
                   ISNULL(SUM(CASE WHEN e.Status IN ('DRAFT', 'SUBMITTED') THEN l.Credit - l.Debit ELSE 0 END), 0) AS NotPostedYet,
                   (SELECT COUNT(*) FROM gl.Account x WHERE x.LegalEntityId = @le AND x.AccountType = 'REVENUE' AND x.IsDeleted = 0) AS RevenueAccounts,
                   COUNT(DISTINCT CASE WHEN e.Status = 'POSTED' THEN e.Id END) AS PostedEntries
            FROM gl.JournalLine l
            JOIN gl.JournalEntry e ON e.Id = l.EntryId AND e.IsDeleted = 0 AND e.EntryDate <= @day
            JOIN gl.Account a ON a.Id = l.AccountId AND a.AccountType = 'REVENUE'
            WHERE l.ProjectId = @projectId;
            """, new { projectId, day, le = project.LegalEntityId }) ?? new PositionRevenue(0, 0, 0, 0));

        PositionCosts? costs = null;
        var budgetVisible = await AllowsAsync("bud.budget.view", projectId, ct);
        var paymentsVisible = await AllowsAsync(FinancePermissions.PaymentView, projectId, ct);
        if (!budgetVisible) hidden++;
        if (!paymentsVisible) hidden++;
        if (budgetVisible || paymentsVisible)
        {
            ApprovedBudgetInfo? b = null;
            ProjectCommitment? k = null;
            if (budgetVisible)
            {
                b = await budgets.ApprovedAsync(projectId, ct);
                k = await commitments.ForProjectAsync(projectId, ct);
            }
            (decimal Suppliers, decimal Refunds)? paid = null;
            if (paymentsVisible)
                paid = await FirstAsync<(decimal, decimal)>("""
                    SELECT ISNULL(SUM(CASE WHEN p.PayeeType = 'SUPPLIER' THEN p.Amount ELSE 0 END), 0),
                           ISNULL(SUM(CASE WHEN p.PayeeType = 'CUSTOMER' THEN p.Amount ELSE 0 END), 0)
                    FROM fin.Payment p WHERE p.ProjectId = @projectId AND p.Status = 'PAID' AND p.IsDeleted = 0 AND p.PaymentDate <= @day;
                    """, new { projectId, day });
            var budget = budgetVisible ? b?.TotalAmount ?? 0m : (decimal?)null;
            costs = new PositionCosts(b?.BudgetId, b?.VersionNo, budget, k?.CommittedAmount, k?.ReceivedAmount,
                budgetVisible ? budget - k!.CommittedAmount : null, paid?.Suppliers, paid?.Refunds);
        }

        return new ProjectFinancePositionDto(project.Id, project.LegalEntityId, project.ProjectCode, project.ProjectName, day, contractPart, receivablePart,
            cashPart, revenuePart, costs, NotComputed, hidden);
    }

    private async Task<bool> AllowsAsync(string permission, long projectId, CancellationToken ct) =>
        permissions.Has(permission) && (await access.ForPermissionAsync(permission, ct)).Allows(projectId);
}
