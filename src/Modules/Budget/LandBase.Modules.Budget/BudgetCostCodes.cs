using LandBase.Modules.Budget.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Budget;

/// <summary>Cost codes of the budget lines (ADR-040) for other modules (ADR-102). Read-only; RLS limits them to the working legal entities.</summary>
public sealed class BudgetCostCodes(IDbSession db) : RepositoryBase(db), IBudgetCostCodes
{
    public async Task<IReadOnlyList<BudgetCostCode>> CostCodesAsync(long? projectId, CancellationToken ct = default) =>
        (await QueryAsync<BudgetCostCode>("""
            SELECT x.CostCode, x.Description, x.InApprovedBudget FROM (
                SELECT l.CostCode, l.Description,
                       CAST(CASE WHEN b.Status = 'APPROVED' AND b.ProjectId = @projectId THEN 1 ELSE 0 END AS bit) AS InApprovedBudget,
                       ROW_NUMBER() OVER (PARTITION BY l.CostCode
                           ORDER BY CASE WHEN b.Status = 'APPROVED' AND b.ProjectId = @projectId THEN 0 ELSE 1 END, l.Id DESC) AS rn
                FROM bud.BudgetLine l JOIN bud.Budget b ON b.Id = l.BudgetId
                WHERE b.IsDeleted = 0 AND b.Status <> 'CANCELLED') x
            WHERE x.rn = 1
            ORDER BY x.InApprovedBudget DESC, x.CostCode;
            """, new { projectId })).ToList();
}
