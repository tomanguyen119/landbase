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
