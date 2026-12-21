namespace LandBase.Modules.Budget.Contracts;

/// <summary>Permissions of M18 slice 1 (05 §7 bud.*; ADR-032).</summary>
public static class BudgetPermissions
{
    /// <summary>See budget versions and budget-versus-commitment of the projects in scope.</summary>
    public const string BudgetView = "bud.budget.view";
    /// <summary>Prepare, submit and cancel budget versions.</summary>
    public const string BudgetManage = "bud.budget.manage";
    /// <summary>Approve a budget version in workflow BUDGET (people only, never the author).</summary>
    public const string BudgetApprove = "bud.budget.approve";
}

/// <summary>Read side of approved budgets for other modules (ADR-097 budget check of payments). No permission check.</summary>
public interface IBudgetLookup
{
    /// <summary>Amount of the cost code in the project's APPROVED budget version; null when the project has no approved budget or the code is not in it.</summary>
    Task<decimal?> ApprovedAmountAsync(long projectId, string costCode, CancellationToken ct = default);
}

/// <summary>A cost code declared on a budget line (ADR-040): the code and the description of its latest use.</summary>
public sealed record BudgetCostCode(string CostCode, string Description, bool InApprovedBudget);

/// <summary>
/// The cost codes the enterprise has declared on its budgets (ADR-040) – reused by the cash flow of an investment case (ADR-102), so costs are
/// classified with the same codes. There is no default catalogue. Codes only (no amounts), legal entities by row-level security.
/// </summary>
public interface IBudgetCostCodes
{
    /// <summary>Codes of the approved budget of <paramref name="projectId"/> first (InApprovedBudget), then every other code used on a budget line.</summary>
    Task<IReadOnlyList<BudgetCostCode>> CostCodesAsync(long? projectId, CancellationToken ct = default);
}

/// <summary>The project's APPROVED budget version (ADR-117 project finance position): id, version, total of its lines.</summary>
public sealed record ApprovedBudgetInfo(long BudgetId, short VersionNo, decimal TotalAmount, DateTime? ApprovedAt);

/// <summary>Read side of approved budgets at project level (ADR-117). No permission check: the caller checks its own.</summary>
public interface IBudgetPosition
{
    Task<ApprovedBudgetInfo?> ApprovedAsync(long projectId, CancellationToken ct = default);
}
