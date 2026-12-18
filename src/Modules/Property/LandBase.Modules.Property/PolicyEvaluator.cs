using System.Globalization;
using LandBase.Modules.Property.Contracts;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

// ---------------------------------------------------------------------------------------------------------------- condition tree (03 §5.3)

public abstract record PolicyCondition
{
    public static readonly PolicyCondition True = new AllCondition([]);
    public abstract bool Evaluate(IReadOnlyDictionary<string, object?> facts);

    /// <summary>The leaves that make the condition false, in words (ADR-083 explanation); at most a few.</summary>
    public abstract IEnumerable<string> Failures(IReadOnlyDictionary<string, object?> facts);

    /// <summary>Every fact the condition reads (ADR-095: to know when a provisional fact made it true).</summary>
    public IEnumerable<string> Facts() => this switch
    {
        AllCondition a => a.Children.SelectMany(c => c.Facts()),
        AnyCondition a => a.Children.SelectMany(c => c.Facts()),
        NotCondition n => n.Child.Facts(),
        LeafCondition l => [l.Fact],
        _ => [],
    };
}

public sealed record AllCondition(IReadOnlyList<PolicyCondition> Children) : PolicyCondition
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts) => Children.All(c => c.Evaluate(facts));
    public override IEnumerable<string> Failures(IReadOnlyDictionary<string, object?> facts) =>
        Children.Where(c => !c.Evaluate(facts)).SelectMany(c => c.Failures(facts));
}

public sealed record AnyCondition(IReadOnlyList<PolicyCondition> Children) : PolicyCondition
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts) => Children.Any(c => c.Evaluate(facts));
    public override IEnumerable<string> Failures(IReadOnlyDictionary<string, object?> facts) =>
        Evaluate(facts) ? [] : [$"không điều kiện nào thỏa: {string.Join(" | ", Children.SelectMany(c => c.Failures(facts)).Take(3))}"];
}

public sealed record NotCondition(PolicyCondition Child) : PolicyCondition
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts) => !Child.Evaluate(facts);
    public override IEnumerable<string> Failures(IReadOnlyDictionary<string, object?> facts) => Evaluate(facts) ? [] : ["điều kiện loại trừ (not) đang đúng"];
}

/// <summary>Cumulative % of the price ex VAT due within a number of days of signing (fact plan.pctDueWithinDays, ADR-083).</summary>
public sealed record DueCurve(IReadOnlyList<DuePoint> Points)
{
    public decimal PctWithin(int days) => Points.Where(p => p.Day <= days).Sum(p => p.Pct);
}

public sealed record DuePoint(int Day, decimal Pct);

/// <summary>A leaf. A fact without a value makes the leaf false (only <c>exists:false</c> is then true) – 03 §5.3.</summary>
public sealed record LeafCondition(string Fact, FactKind Kind, string Op, object Value, int? Days = null) : PolicyCondition
{
    private object? Actual(IReadOnlyDictionary<string, object?> facts)
    {
        facts.TryGetValue(Fact, out var actual);
        return actual is DueCurve curve && Days is { } d ? curve.PctWithin(d) : actual;
    }

    public override bool Evaluate(IReadOnlyDictionary<string, object?> facts)
    {
        var actual = Actual(facts);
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

    public override IEnumerable<string> Failures(IReadOnlyDictionary<string, object?> facts)
    {
        if (Evaluate(facts)) return [];
        var name = Days is { } d ? $"{Fact}({d} ngày)" : Fact;
        return [$"{name} {Op} {Show(Value)} (thực tế: {Show(Actual(facts))})"];
    }

    internal static string Show(object? v) => v switch
    {
        null => "không có",
        decimal d => d.ToString("0.####", CultureInfo.InvariantCulture),
        DateOnly x => x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        string s => s,
        IEnumerable<string> a => $"[{string.Join(", ", a)}]",
        IEnumerable<object> a => $"[{string.Join(", ", a.Select(Show))}]",
        DueCurve => "lịch thanh toán",
        _ => v.ToString() ?? "",
    };

    private static bool Eq(object actual, object expected) => actual switch
    {
        IEnumerable<string> arr when expected is string e => arr.Contains(e, StringComparer.Ordinal),
        _ => actual.GetType() == expected.GetType() && SalesPolicyDsl.Compare(actual, expected) == 0,
    };
}

// ---------------------------------------------------------------------------------------------------------------- calculation (03 §5.4)

public sealed record PolicyTier(decimal From, decimal? To, decimal? Pct, decimal? Amount, decimal? AmountPerM2);

/// <param name="Benefit">Terms of a non-price benefit (gift, interest support, fee waiver – ADR-083).</param>
/// <param name="Quota">Units / budget of the promotion (ADR-083), checked against <see cref="PolicyEvaluationInput.Usage"/>.</param>
/// <param name="SeqNo">PCT_OF_INSTALLMENT: the installment (SeqNo of a PCT_OF_PRICE_EX_VAT line of the plan) whose principal is the base.</param>
public sealed record PolicyCalculation(string Effect, string? Type, string? Base, decimal? Pct, decimal? Amount, decimal? AmountPerM2, string? AreaFact,
    string? TierFact, IReadOnlyList<PolicyTier> Tiers, decimal? Min, decimal? Max, decimal? CapAmount, decimal? CapPctOfList, string? ManualUnit,
    PromotionBenefit? Benefit = null, PromotionQuota? Quota = null, short? SeqNo = null, short? DisplaySeqNo = null, bool Conditional = false,
    string? ConditionNote = null);

/// <summary>An approved (or, for a preview, draft) policy version as the evaluator sees it.</summary>
public sealed record PolicyCandidate(long Id, string Code, int VersionNo, int Priority, bool Stackable, string? StackGroup, DateOnly EffectiveFrom,
    DateOnly? EffectiveTo, PolicyCondition Condition, PolicyCalculation Calculation, decimal? MaxValuePct);

/// <summary>
/// PROP_PROMOTION_STACKING (ADR-083), optional: the maximum total price reduction per unit (% of list price ex VAT) and what happens above it
/// (CAP: later reductions are cut to the limit; REQUIRE_APPROVAL: applied, the quotation needs ExceedApproverRole via QUOTATION_DISCOUNT); the
/// stack groups that may combine (null = every group combines, the behaviour before ADR-083).
/// </summary>
public sealed record PromotionStacking(decimal? MaxTotalDiscountPct, string OnExceed, string? ExceedApproverRole, IReadOnlyList<IReadOnlyList<string>>? Combinations)
{
    public const string Cap = "CAP";
    public const string RequireApproval = "REQUIRE_APPROVAL";

    public bool Combine(string a, string b) =>
        a == b || Combinations is null || Combinations.Any(c => c.Contains(a, StringComparer.Ordinal) && c.Contains(b, StringComparer.Ordinal));
}

/// <param name="ManualValues">Values entered for MANUAL_BOUNDED policies, by policy code, in the policy's unit (pct of list price, or amount).</param>
/// <param name="Usage">Quota / budget used per policy code (ADR-083); null = quotas not checked (shown in the line detail).</param>
/// <param name="InstallmentShares">% of the price ex VAT of each PCT_OF_PRICE_EX_VAT installment of the plan, by SeqNo (PCT_OF_INSTALLMENT).</param>
public sealed record PolicyEvaluationInput(decimal ListPriceExVat, DateOnly QuoteDate, IReadOnlyDictionary<string, object?> Facts,
    IReadOnlyDictionary<string, decimal>? ManualValues, RoundingRule Rounding, PromotionStacking? Stacking = null,
    IReadOnlyDictionary<string, PromotionUsage>? Usage = null, IReadOnlyDictionary<short, decimal>? InstallmentShares = null);

/// <param name="Result">APPLIED, or why not: NOT_EFFECTIVE, CONDITION_FALSE, SKIPPED_STACK, SKIPPED_GROUP, SKIPPED_COMBINATION, NO_TIER, FACT_MISSING,
/// MANUAL_NOT_ENTERED, QUOTA_EXHAUSTED, BUDGET_EXHAUSTED, CUSTOMER_LIMIT, MAX_TOTAL_REACHED, INSTALLMENT_NOT_FOUND.</param>
/// <param name="Detail">The reason in words (ADR-083).</param>
public sealed record PolicyLineResult(long PolicyId, string PolicyCode, int VersionNo, int ApplyOrder, string Effect, string Result, decimal? BaseAmount,
    decimal Amount, bool Capped, bool Manual, string? Detail = null, string? StackGroup = null, PromotionBenefit? Benefit = null,
    PromotionQuota? Quota = null, short? InstallmentSeqNo = null, short? DisplaySeqNo = null, bool Conditional = false, string? ConditionNote = null);

public sealed record PolicyEvaluationResult(IReadOnlyList<PolicyLineResult> Lines, decimal ListPriceExVat, decimal DiscountTotal, decimal NetPriceExVat,
    decimal DiscountPctOfList, decimal NonPriceBenefitTotal, bool HasManualDiscount, decimal? MaxTotalDiscountPct = null, bool ExceedsMaxTotal = false)
{
    public IEnumerable<PolicyLineResult> Applied => Lines.Where(l => l.Result == PolicyEvaluator.Applied);
}

/// <summary>
/// Pure, deterministic evaluation of sales policies for one property (03 §5.5, extended by ADR-083), shared by the quotation calculator, the M06
/// preview and the M09 simulator: candidates effective on the quote date, ordered by Priority then PolicyCode; a price reduction is skipped once a
/// non-stackable one was taken (or when it is non-stackable and another was taken); at most one policy per StackGroup across all effects, and
/// two different groups only when PROP_PROMOTION_STACKING lets them combine; a policy whose quota / budget / per-customer limit is used up is
/// skipped (a budget left smaller than the amount cuts it). Each amount is capped by its own cap and by MaxValuePct of the list price, rounded with
/// PRICE_ROUNDING, never takes the running price below zero, and the total reduction is held to the configured maximum (CAP) or flagged for
/// approval (REQUIRE_APPROVAL). There is no search for the best combination for the customer (BQ-15): the configured Priority decides.
/// Every line says why in <see cref="PolicyLineResult.Detail"/>.
/// </summary>
public static class PolicyEvaluator
{
    public const string Applied = "APPLIED";

    public static PolicyEvaluationResult Evaluate(IEnumerable<PolicyCandidate> candidates, PolicyEvaluationInput input)
    {
        if (input.ListPriceExVat <= 0) throw ValidationException.For("listPriceExVat", "Giá bảng phải lớn hơn 0.");
        decimal R(decimal v) => MoneyMath.Round(v, input.Rounding.Decimals, input.Rounding.Mode);
        string M(decimal v) => v.ToString("#,0.##", CultureInfo.GetCultureInfo("vi-VN")) + " ₫";   // Vietnamese grouping (243.760.000 ₫), as on screen
        var list = input.ListPriceExVat;
        var running = list;
        var facts = new Dictionary<string, object?>(input.Facts, StringComparer.Ordinal);
        var appliedCodes = new List<string>();
        var groups = new Dictionary<string, string>(StringComparer.Ordinal);   // group → policy that took it
        string? nonStackableCode = null;
        var reductionCodes = new List<string>();
        decimal discount = 0, benefit = 0;
        var manual = false;
        var exceeds = false;
        var stacking = input.Stacking;
        decimal? maxTotal = stacking?.MaxTotalDiscountPct is { } mt ? R(MoneyMath.Percent(list, mt)) : null;
        var lines = new List<PolicyLineResult>();
        var order = 0;

        foreach (var p in candidates.OrderBy(c => c.Priority).ThenBy(c => c.Code, StringComparer.Ordinal).ThenBy(c => c.VersionNo))
        {
            order++;
            var calc = p.Calculation;
            PolicyLineResult Skip(string why, string detail) =>
                new(p.Id, p.Code, p.VersionNo, order, calc.Effect, why, null, 0m, false, false, detail, p.StackGroup, calc.Benefit, calc.Quota, calc.SeqNo);

            if (input.QuoteDate < p.EffectiveFrom || (p.EffectiveTo is { } to && input.QuoteDate > to))
            {
                lines.Add(Skip("NOT_EFFECTIVE", $"Hiệu lực {LeafCondition.Show(p.EffectiveFrom)} – {(p.EffectiveTo is { } t ? LeafCondition.Show(t) : "không thời hạn")}, " +
                                                $"ngày báo giá {LeafCondition.Show(input.QuoteDate)}."));
                continue;
            }
            facts["quotation.hasPolicy"] = appliedCodes.ToArray();
            if (!p.Condition.Evaluate(facts))
            {
                lines.Add(Skip("CONDITION_FALSE", "Không thỏa: " + string.Join("; ", p.Condition.Failures(facts).Take(3)) + "."));
                continue;
            }
            var isReduction = calc.Effect == "PRICE_REDUCTION";
            if (isReduction && nonStackableCode is not null)
            {
                lines.Add(Skip("SKIPPED_STACK", $"Đã áp dụng chính sách không cộng dồn {nonStackableCode}."));
                continue;
            }
            if (isReduction && !p.Stackable && reductionCodes.Count > 0)
            {
                lines.Add(Skip("SKIPPED_STACK", $"Chính sách không cộng dồn, đã áp dụng {string.Join(", ", reductionCodes)} (ưu tiên cao hơn)."));
                continue;
            }
            if (p.StackGroup is { } g && groups.TryGetValue(g, out var holder))
            {
                lines.Add(Skip("SKIPPED_GROUP", $"Nhóm {g} đã có chính sách {holder} (mỗi nhóm một chính sách)."));
                continue;
            }
            if (p.StackGroup is { } g2 && stacking is not null
                && groups.Keys.FirstOrDefault(other => !stacking.Combine(g2, other)) is { } clash)
            {
                lines.Add(Skip("SKIPPED_COMBINATION", $"Nhóm {g2} không được kết hợp với nhóm {clash} (chính sách {groups[clash]}) theo PROP_PROMOTION_STACKING."));
                continue;
            }
            PromotionUsage? used = null;
            if (calc.Quota is { } quota && input.Usage is not null)
            {
                used = input.Usage.GetValueOrDefault(p.Code) ?? new PromotionUsage(0, 0m, 0, 0m);
                if (quota.MaxUnits is { } mu && used.Units >= mu)
                {
                    lines.Add(Skip("QUOTA_EXHAUSTED", $"Hết suất: đã dùng {used.Units}/{mu} căn."));
                    continue;
                }
                if (quota.MaxAmount is { } ma && used.Amount >= ma)
                {
                    lines.Add(Skip("BUDGET_EXHAUSTED", $"Hết ngân sách: đã dùng {M(used.Amount)}/{M(ma)}."));
                    continue;
                }
                if (quota.PerCustomerMaxUnits is { } cu && used.CustomerUnits >= cu)
                {
                    lines.Add(Skip("CUSTOMER_LIMIT", $"Khách hàng đã hưởng {used.CustomerUnits}/{cu} căn theo chính sách này."));
                    continue;
                }
                if (quota.PerCustomerMaxAmount is { } ca && used.CustomerAmount >= ca)
                {
                    lines.Add(Skip("CUSTOMER_LIMIT", $"Khách hàng đã hưởng {M(used.CustomerAmount)}/{M(ca)} theo chính sách này."));
                    continue;
                }
            }

            decimal? baseAmount = null;
            decimal amount;
            var isManual = false;
            var notes = new List<string>();
            switch (calc.Type)
            {
                case null:                                   // PAYMENT_TERM: constrains the plan, no money
                case "COMMITMENT":                           // a commitment (interest support, fee waiver): recorded, not paid, no price effect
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
                    if (Number(facts, calc.AreaFact ?? "property.areaM2") is not { } area) { lines.Add(Skip("FACT_MISSING", $"Thiếu dữ kiện {calc.AreaFact ?? "property.areaM2"}.")); continue; }
                    baseAmount = area;
                    amount = area * calc.AmountPerM2!.Value;
                    break;
                case "TIERED":
                    if (Number(facts, calc.TierFact!) is not { } x) { lines.Add(Skip("FACT_MISSING", $"Thiếu dữ kiện {calc.TierFact}.")); continue; }
                    var tier = calc.Tiers.FirstOrDefault(t => x >= t.From && (t.To is null || x <= t.To));
                    if (tier is null) { lines.Add(Skip("NO_TIER", $"{calc.TierFact} = {LeafCondition.Show(x)} không thuộc bậc nào.")); continue; }
                    if (tier.Pct is { } tp)
                    {
                        baseAmount = calc.Base == "RUNNING_PRICE_EX_VAT" ? running : list;
                        amount = MoneyMath.Percent(baseAmount.Value, tp);
                    }
                    else if (tier.AmountPerM2 is { } tm)
                    {
                        if (Number(facts, "property.areaM2") is not { } a) { lines.Add(Skip("FACT_MISSING", "Thiếu dữ kiện property.areaM2.")); continue; }
                        baseAmount = a;
                        amount = a * tm;
                    }
                    else amount = tier.Amount!.Value;
                    break;
                case "MANUAL_BOUNDED":
                    if (input.ManualValues is null || !input.ManualValues.TryGetValue(p.Code, out var entered)) { lines.Add(Skip("MANUAL_NOT_ENTERED", "Chưa nhập giá trị.")); continue; }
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
                case "PCT_OF_INSTALLMENT":
                    if (input.InstallmentShares is null || !input.InstallmentShares.TryGetValue(calc.SeqNo!.Value, out var share))
                    {
                        lines.Add(Skip("INSTALLMENT_NOT_FOUND", $"Mẫu lịch không có đợt {calc.SeqNo} tính theo % giá chưa VAT."));
                        continue;
                    }
                    baseAmount = R(MoneyMath.Percent(running, share));
                    amount = MoneyMath.Percent(baseAmount.Value, calc.Pct!.Value);
                    notes.Add($"đợt {calc.SeqNo} = {LeafCondition.Show(share)}% giá chưa VAT; giảm vào tổng giá, lịch chia lại theo mẫu");
                    break;
                default:
                    throw new InvalidOperationException($"Unknown calculation type {calc.Type}.");
            }

            var capped = false;
            void Cap(decimal? limit, string why)
            {
                if (limit is { } l && amount > l) { amount = l; capped = true; notes.Add(why); }
            }
            Cap(calc.CapAmount, $"trần {M(calc.CapAmount ?? 0)}");
            if (calc.CapPctOfList is { } cp) Cap(MoneyMath.Percent(list, cp), $"trần {LeafCondition.Show(cp)}% giá bảng");
            if (p.MaxValuePct is { } mp) Cap(MoneyMath.Percent(list, mp), $"trần chính sách {LeafCondition.Show(mp)}% giá bảng");
            if (used is not null && calc.Quota is { } q)
            {
                if (q.MaxAmount is { } ma) Cap(ma - used.Amount, $"ngân sách còn {M(ma - used.Amount)}");
                if (q.PerCustomerMaxAmount is { } ca) Cap(ca - used.CustomerAmount, $"hạn mức khách hàng còn {M(ca - used.CustomerAmount)}");
            }
            amount = R(amount);
            if (isReduction && amount > running) { amount = running; capped = true; notes.Add("không vượt giá còn lại"); }
            if (isReduction && maxTotal is { } limitTotal && amount > 0 && discount + amount > limitTotal)
            {
                if (stacking!.OnExceed == PromotionStacking.Cap)
                {
                    var room = Math.Max(0m, limitTotal - discount);
                    if (room == 0)
                    {
                        lines.Add(Skip("MAX_TOTAL_REACHED", $"Đã đạt tổng chiết khấu tối đa {LeafCondition.Show(stacking.MaxTotalDiscountPct)}% giá bảng."));
                        continue;
                    }
                    amount = room;
                    capped = true;
                    notes.Add($"tổng chiết khấu tối đa {LeafCondition.Show(stacking.MaxTotalDiscountPct)}%");
                }
                else
                {
                    exceeds = true;
                    notes.Add($"vượt tổng chiết khấu tối đa {LeafCondition.Show(stacking.MaxTotalDiscountPct)}% – cần duyệt riêng");
                }
            }
            if (calc.Quota is not null && input.Usage is null) notes.Add("chưa kiểm tra suất/ngân sách (xem thử)");

            if (isReduction)
            {
                running -= amount;
                discount += amount;
                reductionCodes.Add(p.Code);
                if (!p.Stackable) nonStackableCode = p.Code;
                manual |= isManual;
            }
            else if (calc.Effect == "NON_PRICE_BENEFIT") benefit += amount;
            if (p.StackGroup is { } sg) groups[sg] = p.Code;
            appliedCodes.Add(p.Code);
            var detail = (calc.Effect, calc.Benefit?.Kind) switch
            {
                ("PRICE_REDUCTION", _) => $"Giảm giá {M(amount)} trên giá chưa VAT (không tính trên phí bảo trì)",
                (_, "INTEREST_SUPPORT") => $"Cam kết hỗ trợ lãi vay {calc.Benefit!.Months} tháng, tối đa {LeafCondition.Show(calc.Benefit.MaxRatePct)}%/năm – không phải khoản chi trả",
                (_, "MANAGEMENT_FEE_WAIVER") => $"Cam kết miễn phí quản lý {calc.Benefit!.Months} tháng – không phải khoản chi trả",
                (_, "GIFT") => $"Quà tặng \"{calc.Benefit!.Description}\" trị giá khai báo {M(amount)} – không trừ vào giá, theo dõi là chi phí",
                ("NON_PRICE_BENEFIT", _) => $"Ưu đãi ngoài giá trị giá {M(amount)} – không trừ vào giá",
                _ => "Điều khoản thanh toán – không tính tiền",
            };
            if (notes.Count > 0) detail += $" ({string.Join("; ", notes)})";
            // ADR-095: a condition met only on a provisional fact (deposit not paid in full yet) makes the offer conditional.
            var provisional = p.Condition.Facts().Distinct().Where(f => facts.TryGetValue(SalesPolicyDsl.ProvisionalMarker(f), out var m) && m is true).ToList();
            var conditional = calc.Conditional || provisional.Count > 0;
            var conditionNote = calc.ConditionNote ?? (provisional.Contains("date.deposit")
                ? "Tạm tính: ưu đãi đặt cọc sớm chỉ được giữ khi khách nộp đủ tiền cọc trong thời hạn của chính sách." : null);
            lines.Add(new PolicyLineResult(p.Id, p.Code, p.VersionNo, order, calc.Effect, Applied, baseAmount, amount, capped, isManual, detail + ".",
                p.StackGroup, calc.Benefit, calc.Quota, calc.SeqNo, isReduction && amount > 0 ? calc.DisplaySeqNo : null, conditional,
                conditional ? conditionNote : null));
        }

        var pct = Math.Round(discount / list * 100m, 4, MidpointRounding.AwayFromZero);
        return new PolicyEvaluationResult(lines, list, discount, list - discount, pct, benefit, manual, stacking?.MaxTotalDiscountPct, exceeds);
    }

    private static decimal? Number(IReadOnlyDictionary<string, object?> facts, string key) =>
        facts.TryGetValue(key, out var v) && v is decimal d ? d : null;
}
