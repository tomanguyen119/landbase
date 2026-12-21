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

/// <summary>
/// LD-020 (BR-FIN-01): the one definition of the budget measures of a project, computed by M18 only (views bud.vw_BudgetMeasure /
/// bud.vw_BudgetProjectMeasure, V178). Before VAT except <see cref="PaidAmount"/> (money out, incl. VAT).
/// Budget = the APPROVED version; Committed = purchase orders in force (a CLOSED order counts only what was received) + contractor contracts in
/// force (a settled one its accepted value); Actual = accepted work (received goods, approved work acceptances) or accepted invoices; Paid =
/// supplier / contractor payments PAID; Remaining = Budget − max(Committed, Actual). <see cref="ReceivedAmount"/> = goods received + work accepted.
/// </summary>
public sealed record BudgetMeasures(long ProjectId, long? BudgetId, short? VersionNo, decimal BudgetAmount, decimal CommittedAmount, decimal ActualAmount,
    decimal PaidAmount, decimal ReceivedAmount, decimal RemainingAmount, int CommitmentCount)
{
    /// <summary>max(Committed, Actual) is above the approved budget (Remaining below zero).</summary>
    public bool OverBudget => RemainingAmount < 0;
}

/// <summary>The same measures for one cost code of the project (null = items without a code); InBudget = a line of the approved budget.</summary>
public sealed record CostCodeBudgetMeasures(string? CostCode, bool InBudget, decimal BudgetAmount, decimal CommittedAmount, decimal ActualAmount,
    decimal PaidAmount, decimal ReceivedAmount, decimal RemainingAmount)
{
    public bool OverBudget => RemainingAmount < 0;
}

/// <summary>Read side of the LD-020 measures for other modules (Finance position, Procurement control). No permission check: the caller checks its own.</summary>
public interface IBudgetMeasures
{
    Task<BudgetMeasures> ForProjectAsync(long projectId, CancellationToken ct = default);
    Task<IReadOnlyList<CostCodeBudgetMeasures>> ByCostCodeAsync(long projectId, CancellationToken ct = default);
}

/// <summary>Configurable rule FIN_BUDGET_CONTROL (LD-020, LD-060, BR-FIN-02): what happens when a new commitment takes Committed above
/// Budget × (1 + tolerancePct / 100). Not configured = WARN with 0 % tolerance (never blocks – the behaviour before the rule existed).</summary>
public static class BudgetControlRule
{
    public const string Code = "FIN_BUDGET_CONTROL";
    public const string Allow = "ALLOW";
    public const string Warn = "WARN";
    public const string RequireApproval = "REQUIRE_APPROVAL";
    public const string Block = "BLOCK";
    public static readonly string[] Actions = [Allow, Warn, RequireApproval, Block];

    public const string Schema =
        """{"type":"object","required":["overBudgetAction","tolerancePct"],"properties":{"overBudgetAction":{"enum":["ALLOW","WARN","REQUIRE_APPROVAL","BLOCK"]},"tolerancePct":{"type":"number","minimum":0,"maximum":100}},"additionalProperties":false}""";
}

/// <summary>
/// A commitment about to be made (an order issued, a contractor contract put in force, a variation approved). <paramref name="AddedCommitment"/> =
/// what it adds to Committed (before VAT). <paramref name="OverBudgetReason"/> = the approver's explicit approval of an overrun (REQUIRE_APPROVAL).
/// </summary>
public sealed record BudgetCommitmentCheck(long ProjectId, long LegalEntityId, string EntityName, long EntityId, string DocumentNo, decimal AddedCommitment,
    string? OverBudgetReason = null);

/// <summary>Outcome of the check: the action of the rule in force, whether the limit is passed, and the figures it was decided on.</summary>
public sealed record BudgetControlResult(string Action, decimal TolerancePct, bool OverLimit, decimal BudgetAmount, decimal CommittedBefore,
    decimal CommittedAfter, decimal LimitAmount, bool RuleConfigured);

/// <summary>
/// FIN_BUDGET_CONTROL applied by the module that makes the commitment (M15), inside its transaction. ALLOW: nothing; WARN: proceeds, the overrun is
/// written to the audit log of the document; REQUIRE_APPROVAL: refused (BUD_OVER_BUDGET_APPROVAL_REQUIRED) unless the person approving the
/// commitment gives a reason – recorded as an approved overrun; BLOCK: refused (BUD_OVER_BUDGET). No permission check.
/// Must be called inside the transaction that writes the commitment: the check locks the project's budget (sp_getapplock) until that transaction
/// ends, so two commitments of one project made at the same moment are decided one after the other.
/// </summary>
public interface IBudgetControl
{
    Task<BudgetControlResult> CheckCommitmentAsync(BudgetCommitmentCheck check, CancellationToken ct = default);
}
