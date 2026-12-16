namespace LandBase.Platform.Abstractions;

/// <summary>Scope of a rule lookup. The most specific approved version wins (02 §2, ADR-005).</summary>
public sealed record RuleScope(long? LegalEntityId = null, long? ProjectId = null, long? PropertyTypeId = null, string? TransactionKind = null);

/// <summary>An approved, effective rule version and its JSON value.</summary>
public sealed record ResolvedRule(string RuleCode, long VersionId, int VersionNo, string ValueJson, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    string? LegalReference, int Specificity);

public interface IBusinessRules
{
    /// <summary>Returns the effective rule or null. Use <see cref="RequireAsync"/> when the operation cannot proceed without it.</summary>
    Task<ResolvedRule?> ResolveAsync(string ruleCode, RuleScope scope, DateOnly businessDate, CancellationToken ct = default);

    /// <summary>Returns the effective rule or throws RULE_NOT_CONFIGURED. Never substitutes a default.</summary>
    Task<ResolvedRule> RequireAsync(string ruleCode, RuleScope scope, DateOnly businessDate, CancellationToken ct = default);

    /// <summary>Records which rule version was applied to which document (evidence, 02 §2 BusinessRuleEvaluation).</summary>
    Task RecordEvaluationAsync(ResolvedRule rule, string entityType, long entityId, string contextJson, string resultJson, CancellationToken ct = default);
}

/// <summary>Rule definition registered by the owning module at start-up (codes in 02 §2.1, doc 10 §8.8).</summary>
public sealed record BusinessRuleDefinition(string RuleCode, string Category, string Name, string Description, string ValueSchemaJson,
    string AllowedScopes, string OwnerModule, bool BlockingWhenMissing = true);
