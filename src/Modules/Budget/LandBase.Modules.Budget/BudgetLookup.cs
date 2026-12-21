using LandBase.Platform.Abstractions;
using LandBase.Modules.Budget.Contracts;
using LandBase.Platform.Data;

namespace LandBase.Modules.Budget;

/// <summary><see cref="IBudgetLookup"/>: the cost code's amount in the project's APPROVED budget version (ADR-097 budget check of payments).</summary>
internal sealed class BudgetLookup(IDbSession db) : RepositoryBase(db), IBudgetLookup
{
    public async Task<decimal?> ApprovedAmountAsync(long projectId, string costCode, CancellationToken ct = default) =>
        await FirstAsync<decimal?>("""
            SELECT l.Amount FROM bud.Budget b JOIN bud.BudgetLine l ON l.BudgetId = b.Id
            WHERE b.ProjectId = @projectId AND b.Status = 'APPROVED' AND b.IsDeleted = 0 AND l.CostCode = @costCode;
            """, new { projectId, costCode });
}

/// <summary><see cref="IBudgetPosition"/>: the APPROVED budget version of a project (at most one, ADR-032).</summary>
internal sealed class BudgetPosition(IDbSession db) : RepositoryBase(db), IBudgetPosition
{
    public Task<ApprovedBudgetInfo?> ApprovedAsync(long projectId, CancellationToken ct = default) =>
        FirstAsync<ApprovedBudgetInfo>("""
            SELECT Id AS BudgetId, VersionNo, TotalAmount, ApprovedAt FROM bud.Budget WHERE ProjectId = @projectId AND Status = 'APPROVED' AND IsDeleted = 0;
            """, new { projectId });
}
