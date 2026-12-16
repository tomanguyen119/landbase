using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Rules;

/// <summary>A stored rule version as read for resolution.</summary>
public sealed record RuleVersionRow(long Id, long DefinitionId, string RuleCode, long? ScopeLegalEntityId, long? ScopeProjectId, long? ScopePropertyTypeId,
    string? ScopeTransactionKind, string ValueJson, string? LegalReference, int VersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Status);

/// <summary>
/// Pure resolution logic (unit-tested). A version applies when it is APPROVED, effective on the business date, and each of its scope columns is
/// either empty (wildcard) or equal to the requested value. The most specific applicable version wins. Weights are powers of two so two
/// different scope shapes never tie: project (8) &gt; property type (4) &gt; transaction kind (2) &gt; legal entity (1).
/// A tie can only happen between versions of the identical scope, which the approval service prevents (no overlapping effective ranges);
/// if it happens anyway the resolver refuses to guess.
/// </summary>
public static class RuleResolver
{
    public static int Specificity(RuleVersionRow v) =>
        (v.ScopeProjectId.HasValue ? 8 : 0) + (v.ScopePropertyTypeId.HasValue ? 4 : 0)
        + (v.ScopeTransactionKind is not null ? 2 : 0) + (v.ScopeLegalEntityId.HasValue ? 1 : 0);

    public static bool Applies(RuleVersionRow v, RuleScope scope, DateOnly date) =>
        v.Status == RuleStatus.Approved
        && v.EffectiveFrom <= date && (v.EffectiveTo is null || v.EffectiveTo >= date)
        && (v.ScopeLegalEntityId is null || v.ScopeLegalEntityId == scope.LegalEntityId)
        && (v.ScopeProjectId is null || v.ScopeProjectId == scope.ProjectId)
        && (v.ScopePropertyTypeId is null || v.ScopePropertyTypeId == scope.PropertyTypeId)
        && (v.ScopeTransactionKind is null || string.Equals(v.ScopeTransactionKind, scope.TransactionKind, StringComparison.Ordinal));

    public static ResolvedRule? Pick(IEnumerable<RuleVersionRow> candidates, RuleScope scope, DateOnly date)
    {
        var applicable = candidates.Where(v => Applies(v, scope, date))
            .Select(v => (Row: v, Score: Specificity(v)))
            .OrderByDescending(x => x.Score)
            .ToList();
        if (applicable.Count == 0) return null;
        if (applicable.Count > 1 && applicable[0].Score == applicable[1].Score)
            throw new InvalidOperationException(
                $"Rule {applicable[0].Row.RuleCode}: versions {applicable[0].Row.Id} and {applicable[1].Row.Id} have the same scope and overlap on {date:yyyy-MM-dd}.");
        var best = applicable[0].Row;
        return new ResolvedRule(best.RuleCode, best.Id, best.VersionNo, best.ValueJson, best.EffectiveFrom, best.EffectiveTo, best.LegalReference,
            applicable[0].Score);
    }

    /// <summary>True when two versions of the identical scope have overlapping effective ranges.</summary>
    public static bool Overlaps(DateOnly fromA, DateOnly? toA, DateOnly fromB, DateOnly? toB) =>
        fromA <= (toB ?? DateOnly.MaxValue) && fromB <= (toA ?? DateOnly.MaxValue);

    public static bool SameScope(RuleVersionRow a, RuleVersionRow b) =>
        a.DefinitionId == b.DefinitionId && a.ScopeLegalEntityId == b.ScopeLegalEntityId && a.ScopeProjectId == b.ScopeProjectId
        && a.ScopePropertyTypeId == b.ScopePropertyTypeId && a.ScopeTransactionKind == b.ScopeTransactionKind;
}

public static class RuleStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Retired = "RETIRED";
}
