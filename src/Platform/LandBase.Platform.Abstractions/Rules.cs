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

/// <summary>One version of a national legal limit (core.LegalLimit, ADR-095): a parameter with an effective date instead of a constant in code.</summary>
public sealed record LegalLimitValue(string LimitCode, string LimitName, decimal ValuePct, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string LegalReference);

/// <summary>Codes of the national legal limits seeded by migration (V159) – the values live in the database, never in code.</summary>
public static class LegalLimitCodes
{
    /// <summary>Late-payment interest when agreed, %/year (BLDS 2015 art. 357(2) → 468(1)): a hard cap.</summary>
    public const string LateInterestAgreedMaxPctYear = "LATE_INTEREST_AGREED_MAX_PCT_YEAR";
    /// <summary>Late-payment interest without agreement, %/year (art. 468(2)) – reference only.</summary>
    public const string LateInterestUnagreedPctYear = "LATE_INTEREST_UNAGREED_PCT_YEAR";
    /// <summary>Commercial contract penalty, % of the breached obligation (Commercial Law 2005 art. 301): a warning.</summary>
    public const string CommercialPenaltyMaxPct = "COMMERCIAL_PENALTY_MAX_PCT";
}

/// <summary>National legal limits by effective date (system-wide, read-only for the application). A missing limit returns null: callers decide.</summary>
public interface ILegalLimits
{
    Task<LegalLimitValue?> OnAsync(string limitCode, DateOnly date, CancellationToken ct = default);

    /// <summary>Every version of the limit overlapping [from, to] (to null = open), oldest first.</summary>
    Task<IReadOnlyList<LegalLimitValue>> OverlappingAsync(string limitCode, DateOnly from, DateOnly? to, CancellationToken ct = default);
}
