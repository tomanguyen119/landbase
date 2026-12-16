using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules;

/// <summary>
/// Runtime lookup of business rules (ADR-005). Reads only APPROVED versions of the current tenant (RLS) and never substitutes a default:
/// a missing rule is reported to the caller, which must block the operation (RequireAsync throws RULE_NOT_CONFIGURED).
/// </summary>
public sealed class BusinessRuleService(IDbSession db, IDataContextAccessor ctx) : RepositoryBase(db), IBusinessRules
{
    private const string CandidatesSql = """
        SELECT v.Id, v.DefinitionId, d.RuleCode, v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind,
               v.ValueJson, v.LegalReference, v.VersionNo, v.EffectiveFrom, v.EffectiveTo, v.Status
        FROM core.BusinessRuleVersion v
        JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
        WHERE d.RuleCode = @RuleCode AND v.IsDeleted = 0 AND v.Status = 'APPROVED'
          AND v.EffectiveFrom <= @Date AND (v.EffectiveTo IS NULL OR v.EffectiveTo >= @Date)
          AND (v.ScopeLegalEntityId IS NULL OR v.ScopeLegalEntityId = @LegalEntityId)
          AND (v.ScopeProjectId IS NULL OR v.ScopeProjectId = @ProjectId)
          AND (v.ScopePropertyTypeId IS NULL OR v.ScopePropertyTypeId = @PropertyTypeId)
          AND (v.ScopeTransactionKind IS NULL OR v.ScopeTransactionKind = @TransactionKind);
        """;

    public async Task<ResolvedRule?> ResolveAsync(string ruleCode, RuleScope scope, DateOnly businessDate, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleCode);
        var rows = await QueryAsync<RuleVersionRow>(CandidatesSql, new
        {
            RuleCode = ruleCode, Date = businessDate, scope.LegalEntityId, scope.ProjectId, scope.PropertyTypeId, scope.TransactionKind,
        });
        return RuleResolver.Pick(rows, scope, businessDate);
    }

    public async Task<ResolvedRule> RequireAsync(string ruleCode, RuleScope scope, DateOnly businessDate, CancellationToken ct = default) =>
        await ResolveAsync(ruleCode, scope, businessDate, ct) ?? throw new RuleNotConfiguredException(ruleCode, businessDate);

    public Task RecordEvaluationAsync(ResolvedRule rule, string entityType, long entityId, string contextJson, string resultJson,
        CancellationToken ct = default)
    {
        var c = ctx.Current;
        if (c.TenantId is null) throw new InvalidOperationException("No tenant in the data context.");
        return ExecAsync("""
            INSERT INTO core.BusinessRuleEvaluation (TenantId, RuleCode, VersionId, EntityType, EntityId, ContextJson, ResultJson, EvaluatedBy)
            VALUES (@TenantId, @RuleCode, @VersionId, @EntityType, @EntityId, @ContextJson, @ResultJson, @UserId);
            """, new { c.TenantId, rule.RuleCode, rule.VersionId, EntityType = entityType, EntityId = entityId, ContextJson = contextJson,
                       ResultJson = resultJson, c.UserId });
    }
}
