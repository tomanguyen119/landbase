using System.Text.Json;
using LandBase.Modules.Budget.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Budget;

/// <summary>
/// <see cref="IBudgetMeasures"/> (LD-020): reads the measures from the views of V178 – the only place Budget / Committed / Actual / Paid / Remaining
/// are defined. Nothing is recomputed here; the approved version is added for display.
/// </summary>
internal sealed class BudgetMeasuresReader(IDbSession db) : RepositoryBase(db), IBudgetMeasures
{
    public async Task<BudgetMeasures> ForProjectAsync(long projectId, CancellationToken ct = default)
    {
        var approved = await FirstAsync<(long Id, short VersionNo)>(
            "SELECT Id, VersionNo FROM bud.Budget WHERE ProjectId = @projectId AND Status = 'APPROVED' AND IsDeleted = 0;", new { projectId });
        var m = await FirstAsync<Row>("""
            SELECT BudgetAmount, CommittedAmount, ActualAmount, PaidAmount, ReceivedAmount, RemainingAmount, CommitmentCount
            FROM bud.vw_BudgetProjectMeasure WHERE ProjectId = @projectId;
            """, new { projectId }) ?? new Row(0, 0, 0, 0, 0, 0, 0);
        return new BudgetMeasures(projectId, approved == default ? null : approved.Id, approved == default ? null : approved.VersionNo, m.BudgetAmount,
            m.CommittedAmount, m.ActualAmount, m.PaidAmount, m.ReceivedAmount, m.RemainingAmount, m.CommitmentCount);
    }

    public async Task<IReadOnlyList<CostCodeBudgetMeasures>> ByCostCodeAsync(long projectId, CancellationToken ct = default) =>
        (await QueryAsync<CostCodeBudgetMeasures>("""
            SELECT CostCode, InBudget, BudgetAmount, CommittedAmount, ActualAmount, PaidAmount, ReceivedAmount, RemainingAmount
            FROM bud.vw_BudgetMeasure WHERE ProjectId = @projectId
            ORDER BY CASE WHEN InBudget = 1 THEN 0 ELSE 1 END, CASE WHEN CostCode IS NULL THEN 1 ELSE 0 END, CostCode;
            """, new { projectId })).ToList();

    private sealed record Row(decimal BudgetAmount, decimal CommittedAmount, decimal ActualAmount, decimal PaidAmount, decimal ReceivedAmount,
        decimal RemainingAmount, int CommitmentCount);
}

/// <summary>
/// <see cref="IBudgetControl"/>: FIN_BUDGET_CONTROL (BR-FIN-02). Committed after = Committed of the project (LD-020) + the new commitment; the limit is
/// Budget × (1 + tolerancePct / 100). No approved budget = a budget of 0. The rule is optional: not configured = WARN, 0 % (the commitment
/// always went through before the rule existed – WARN keeps that, it only records the overrun).
/// </summary>
internal sealed class BudgetControl(IBudgetMeasures measures, IBusinessRules rules, IAuditLog audit, IClock clock) : IBudgetControl
{
    public async Task<BudgetControlResult> CheckCommitmentAsync(BudgetCommitmentCheck c, CancellationToken ct = default)
    {
        var rule = await rules.ResolveAsync(BudgetControlRule.Code, new RuleScope(c.LegalEntityId, c.ProjectId), clock.BusinessToday, ct);
        var (action, tolerance) = Read(rule?.ValueJson);
        var m = await measures.ForProjectAsync(c.ProjectId, ct);
        var after = m.CommittedAmount + Math.Max(0m, c.AddedCommitment);
        var limit = Math.Round(m.BudgetAmount * (1m + tolerance / 100m), 0);
        var over = c.AddedCommitment > 0 && after > limit;
        var result = new BudgetControlResult(action, tolerance, over, m.BudgetAmount, m.CommittedAmount, after, limit, rule is not null);
        if (!over || action == BudgetControlRule.Allow) return result;

        var figures = new { rule = BudgetControlRule.Code, action, tolerancePct = tolerance, budget = m.BudgetAmount, committedBefore = m.CommittedAmount,
            committedAfter = after, limit, c.DocumentNo };
        var message = $"Cam kết sau {c.DocumentNo} là {after:N0} đ, vượt ngân sách đã duyệt {m.BudgetAmount:N0} đ" +
                      (tolerance > 0 ? $" (dung sai {tolerance:0.##}%: tối đa {limit:N0} đ)" : "") + ".";
        switch (action)
        {
            case BudgetControlRule.Block:
                throw new BusinessRuleException("BUD_OVER_BUDGET", message + " Quy tắc FIN_BUDGET_CONTROL chặn cam kết vượt ngân sách – điều chỉnh ngân sách trước.");
            case BudgetControlRule.RequireApproval when string.IsNullOrWhiteSpace(c.OverBudgetReason) || c.OverBudgetReason.Trim().Length < 5:
                throw new BusinessRuleException("BUD_OVER_BUDGET_APPROVAL_REQUIRED", message +
                    " Người duyệt cần ghi lý do chấp thuận vượt ngân sách (overBudgetReason, tối thiểu 5 ký tự).");
            case BudgetControlRule.RequireApproval:
                await audit.WriteAsync("BUDGET_OVERRUN_APPROVED", c.EntityName, c.EntityId, after: new
                {
                    figures.rule, figures.action, figures.tolerancePct, figures.budget, figures.committedBefore, figures.committedAfter, figures.limit,
                    figures.DocumentNo, reason = c.OverBudgetReason!.Trim(),
                }, legalEntityId: c.LegalEntityId, ct: ct);
                break;
            default:   // WARN
                await audit.WriteAsync("BUDGET_WARN", c.EntityName, c.EntityId, after: figures, legalEntityId: c.LegalEntityId, ct: ct);
                break;
        }
        if (rule is not null)
            await rules.RecordEvaluationAsync(rule, c.EntityName, c.EntityId, JsonSerializer.Serialize(new { c.ProjectId, c.AddedCommitment }),
                JsonSerializer.Serialize(figures), ct);
        return result;
    }

    /// <summary>The rule value, or the default WARN / 0 % when it is not configured.</summary>
    internal static (string Action, decimal TolerancePct) Read(string? valueJson)
    {
        if (string.IsNullOrWhiteSpace(valueJson)) return (BudgetControlRule.Warn, 0m);
        using var doc = JsonDocument.Parse(valueJson);
        var root = doc.RootElement;
        var action = root.TryGetProperty("overBudgetAction", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()! : BudgetControlRule.Warn;
        var tol = root.TryGetProperty("tolerancePct", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetDecimal() : 0m;
        return (BudgetControlRule.Actions.Contains(action) ? action : BudgetControlRule.Warn, Math.Clamp(tol, 0m, 100m));
    }
}
