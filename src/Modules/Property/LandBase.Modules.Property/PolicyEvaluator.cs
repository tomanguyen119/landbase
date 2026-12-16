using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

// ---------------------------------------------------------------------------------------------------------------- condition tree (03 §5.3)

public abstract record PolicyCondition
{
    public static readonly PolicyCondition True = new AllCondition([]);
    public abstract bool Evaluate(IReadOnlyDictionary<string, object?> facts);
}

public sealed record AllCondition(IReadOnlyList<PolicyCondition> Children) : PolicyCondition
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts) => Children.All(c => c.Evaluate(facts));
}

public sealed record AnyCondition(IReadOnlyList<PolicyCondition> Children) : PolicyCondition
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts) => Children.Any(c => c.Evaluate(facts));
}

public sealed record NotCondition(PolicyCondition Child) : PolicyCondition
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts) => !Child.Evaluate(facts);
}

/// <summary>A leaf. A fact without a value makes the leaf false (only <c>exists:false</c> is then true) – 03 §5.3.</summary>
public sealed record LeafCondition(string Fact, FactKind Kind, string Op, object Value) : PolicyCondition
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts)
    {
        facts.TryGetValue(Fact, out var actual);
        var present = actual is not null && actual is not IReadOnlyCollection<string> { Count: 0 };
        if (Op == "exists") return (bool)Value == present;
        if (!present) return false;
        return Op switch
        {
            "eq" => Eq(actual!, Value),
            "ne" => !Eq(actual!, Value),
            "in" => ((IEnumerable<object>)Value).Any(v => Eq(actual!, v)),
            "nin" => !((IEnumerable<object>)Value).Any(v => Eq(actual!, v)),
            "gt" => SalesPolicyDsl.Compare(actual!, Value) > 0,
            "gte" => SalesPolicyDsl.Compare(actual!, Value) >= 0,
            "lt" => SalesPolicyDsl.Compare(actual!, Value) < 0,
            "lte" => SalesPolicyDsl.Compare(actual!, Value) <= 0,
            "between" => SalesPolicyDsl.Compare(actual!, ((IReadOnlyList<object>)Value)[0]) >= 0
                         && SalesPolicyDsl.Compare(actual!, ((IReadOnlyList<object>)Value)[1]) <= 0,
            "containsAny" => actual is IEnumerable<string> arr && arr.Intersect(((IEnumerable<object>)Value).Cast<string>(), StringComparer.Ordinal).Any(),
            "startsWith" => actual is string s && s.StartsWith((string)Value, StringComparison.Ordinal),
            _ => false,
        };
    }

    private static bool Eq(object actual, object expected) => actual switch
    {
        IEnumerable<string> arr when expected is string e => arr.Contains(e, StringComparer.Ordinal),
        _ => actual.GetType() == expected.GetType() && SalesPolicyDsl.Compare(actual, expected) == 0,
    };
}

// ---------------------------------------------------------------------------------------------------------------- calculation (03 §5.4)

public sealed record PolicyTier(decimal From, decimal? To, decimal? Pct, decimal? Amount, decimal? AmountPerM2);

public sealed record PolicyCalculation(string Effect, string? Type, string? Base, decimal? Pct, decimal? Amount, decimal? AmountPerM2, string? AreaFact,
    string? TierFact, IReadOnlyList<PolicyTier> Tiers, decimal? Min, decimal? Max, decimal? CapAmount, decimal? CapPctOfList, string? ManualUnit);

/// <summary>An approved (or, for a preview, draft) policy version as the evaluator sees it.</summary>
public sealed record PolicyCandidate(long Id, string Code, int VersionNo, int Priority, bool Stackable, string? StackGroup, DateOnly EffectiveFrom,
    DateOnly? EffectiveTo, PolicyCondition Condition, PolicyCalculation Calculation, decimal? MaxValuePct);

/// <param name="ManualValues">Values entered for MANUAL_BOUNDED policies, by policy code, in the policy's unit (pct of list price, or amount).</param>
public sealed record PolicyEvaluationInput(decimal ListPriceExVat, DateOnly QuoteDate, IReadOnlyDictionary<string, object?> Facts,
    IReadOnlyDictionary<string, decimal>? ManualValues, RoundingRule Rounding);

/// <param name="Result">APPLIED, or why not: NOT_EFFECTIVE, CONDITION_FALSE, SKIPPED_STACK, SKIPPED_GROUP, NO_TIER, FACT_MISSING, MANUAL_NOT_ENTERED.</param>
public sealed record PolicyLineResult(long PolicyId, string PolicyCode, int VersionNo, int ApplyOrder, string Effect, string Result, decimal? BaseAmount,
    decimal Amount, bool Capped, bool Manual);

public sealed record PolicyEvaluationResult(IReadOnlyList<PolicyLineResult> Lines, decimal ListPriceExVat, decimal DiscountTotal, decimal NetPriceExVat,
    decimal DiscountPctOfList, decimal NonPriceBenefitTotal, bool HasManualDiscount)
{
    public IEnumerable<PolicyLineResult> Applied => Lines.Where(l => l.Result == PolicyEvaluator.Applied);
}

/// <summary>
/// Pure, deterministic evaluation of sales policies for one property (03 §5.5), shared later by the quotation calculator and the AI preview:
/// candidates effective on the quote date, ordered by Priority then PolicyCode; a price reduction is skipped once a non-stackable one was taken
/// (or when it is non-stackable and another was taken); at most one policy per StackGroup across all effects. Each amount is capped by its
/// own cap and by MaxValuePct of the list price, rounded with PRICE_ROUNDING, and never takes the running price below zero.
/// There is no search for the best combination for the customer (BQ-15): the configured Priority decides. The discount-approval threshold
/// (SAL_DISCOUNT_APPROVAL) is checked by the caller on <see cref="PolicyEvaluationResult.DiscountPctOfList"/>.
/// </summary>
public static class PolicyEvaluator
{
    public const string Applied = "APPLIED";

    public static PolicyEvaluationResult Evaluate(IEnumerable<PolicyCandidate> candidates, PolicyEvaluationInput input)
    {
        if (input.ListPriceExVat <= 0) throw ValidationException.For("listPriceExVat", "Giá bảng phải lớn hơn 0.");
        decimal R(decimal v) => MoneyMath.Round(v, input.Rounding.Decimals, input.Rounding.Mode);
        var list = input.ListPriceExVat;
        var running = list;
        var facts = new Dictionary<string, object?>(input.Facts, StringComparer.Ordinal);
        var appliedCodes = new List<string>();
        var groups = new HashSet<string>(StringComparer.Ordinal);
        var reductionTaken = false;
        var nonStackableTaken = false;
        decimal discount = 0, benefit = 0;
        var manual = false;
        var lines = new List<PolicyLineResult>();
        var order = 0;

        foreach (var p in candidates.OrderBy(c => c.Priority).ThenBy(c => c.Code, StringComparer.Ordinal).ThenBy(c => c.VersionNo))
        {
            order++;
            var calc = p.Calculation;
            PolicyLineResult Skip(string why) => new(p.Id, p.Code, p.VersionNo, order, calc.Effect, why, null, 0m, false, false);

            if (input.QuoteDate < p.EffectiveFrom || (p.EffectiveTo is { } to && input.QuoteDate > to)) { lines.Add(Skip("NOT_EFFECTIVE")); continue; }
            facts["quotation.hasPolicy"] = appliedCodes.ToArray();
            if (!p.Condition.Evaluate(facts)) { lines.Add(Skip("CONDITION_FALSE")); continue; }
            var isReduction = calc.Effect == "PRICE_REDUCTION";
            if (isReduction && (nonStackableTaken || (!p.Stackable && reductionTaken))) { lines.Add(Skip("SKIPPED_STACK")); continue; }
            if (p.StackGroup is { } g && groups.Contains(g)) { lines.Add(Skip("SKIPPED_GROUP")); continue; }

            decimal? baseAmount = null;
            decimal amount;
            var isManual = false;
            switch (calc.Type)
            {
                case null:                                   // PAYMENT_TERM: constrains the plan, no money
                    amount = 0m;
                    break;
                case "PCT_OF_BASE":
                    baseAmount = calc.Base == "RUNNING_PRICE_EX_VAT" ? running : list;
                    amount = MoneyMath.Percent(baseAmount.Value, calc.Pct!.Value);
                    break;
                case "FIXED_AMOUNT":
                    amount = calc.Amount!.Value;
                    break;
                case "PER_M2":
                    if (Number(facts, calc.AreaFact ?? "property.areaM2") is not { } area) { lines.Add(Skip("FACT_MISSING")); continue; }
                    baseAmount = area;
                    amount = area * calc.AmountPerM2!.Value;
                    break;
                case "TIERED":
                    if (Number(facts, calc.TierFact!) is not { } x) { lines.Add(Skip("FACT_MISSING")); continue; }
                    var tier = calc.Tiers.FirstOrDefault(t => x >= t.From && (t.To is null || x <= t.To));
                    if (tier is null) { lines.Add(Skip("NO_TIER")); continue; }
                    if (tier.Pct is { } tp)
                    {
                        baseAmount = calc.Base == "RUNNING_PRICE_EX_VAT" ? running : list;
                        amount = MoneyMath.Percent(baseAmount.Value, tp);
                    }
                    else if (tier.AmountPerM2 is { } tm)
                    {
                        if (Number(facts, "property.areaM2") is not { } a) { lines.Add(Skip("FACT_MISSING")); continue; }
                        baseAmount = a;
                        amount = a * tm;
                    }
                    else amount = tier.Amount!.Value;
                    break;
                case "MANUAL_BOUNDED":
                    if (input.ManualValues is null || !input.ManualValues.TryGetValue(p.Code, out var entered)) { lines.Add(Skip("MANUAL_NOT_ENTERED")); continue; }
                    if (entered < calc.Min || entered > calc.Max)
                        throw new BusinessRuleException("PROP_POLICY_MANUAL_OUT_OF_BOUNDS",
                            $"Chính sách {p.Code}: giá trị nhập phải trong [{calc.Min}, {calc.Max}] ({(calc.ManualUnit == "pct" ? "%" : "đồng")}).");
                    if (calc.ManualUnit == "pct")
                    {
                        baseAmount = list;
                        amount = MoneyMath.Percent(list, entered);
                    }
                    else amount = entered;
                    isManual = true;
                    break;
                default:
                    throw new InvalidOperationException($"Unknown calculation type {calc.Type}.");
            }

            var capped = false;
            void Cap(decimal? limit)
            {
                if (limit is { } l && amount > l) { amount = l; capped = true; }
            }
            Cap(calc.CapAmount);
            if (calc.CapPctOfList is { } cp) Cap(MoneyMath.Percent(list, cp));
            if (p.MaxValuePct is { } mp) Cap(MoneyMath.Percent(list, mp));
            amount = R(amount);
            if (isReduction && amount > running) { amount = running; capped = true; }

            if (isReduction)
            {
                running -= amount;
                discount += amount;
                reductionTaken = true;
                if (!p.Stackable) nonStackableTaken = true;
                manual |= isManual;
            }
            else if (calc.Effect == "NON_PRICE_BENEFIT") benefit += amount;
            if (p.StackGroup is { } sg) groups.Add(sg);
            appliedCodes.Add(p.Code);
            lines.Add(new PolicyLineResult(p.Id, p.Code, p.VersionNo, order, calc.Effect, Applied, baseAmount, amount, capped, isManual));
        }

        var pct = Math.Round(discount / list * 100m, 4, MidpointRounding.AwayFromZero);
        return new PolicyEvaluationResult(lines, list, discount, list - discount, pct, benefit, manual);
    }

    private static decimal? Number(IReadOnlyDictionary<string, object?> facts, string key) =>
        facts.TryGetValue(key, out var v) && v is decimal d ? d : null;
}
