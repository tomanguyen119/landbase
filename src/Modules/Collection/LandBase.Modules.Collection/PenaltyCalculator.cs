namespace LandBase.Modules.Collection;

/// <summary>The approved terms that drive the calculation (a snapshot of one col.PenaltyPolicy version). Grace is already resolved.</summary>
public sealed record PenaltyTerms(string RateType, decimal? RatePct, decimal? FixedAmountPerDay, int GraceDays, string StartRule, string CapBasis,
    decimal? CapPct);

/// <summary>Money received for the installment on a date (net of reversals): the overdue principal drops from that day on.</summary>
public sealed record PenaltyPayment(DateOnly Date, decimal Amount);

/// <summary>Consecutive days with the same overdue principal.</summary>
public sealed record PenaltySegment(DateOnly From, DateOnly To, int Days, decimal Balance, decimal Amount);

/// <summary>Result for one installment up to a date, before any cap. <see cref="AccrualStart"/> null: nothing accrues (still within grace, or paid).</summary>
public sealed record PenaltyAccrual(DateOnly? AccrualStart, DateOnly GraceEnd, int Days, decimal MaxOverdue, decimal OverdueAtEnd, decimal Uncapped,
    IReadOnlyList<PenaltySegment> Segments);

/// <summary>
/// Deterministic daily accrual of a late-payment penalty (ADR-082). No legal rate is assumed: every number comes from an approved policy (BQ-18).
/// <list type="bullet">
/// <item>Basis: the overdue principal of the installment on each day = amount due − amount waived − money received up to and including that day
/// (a payment stops the accrual on its own day). Penalties are never added to the basis (no compounding).</item>
/// <item>Grace: nothing accrues while the period up to due date + grace days has not ended. When the installment was paid in full by the end of
/// the grace, the grace days never accrue. Otherwise AFTER_DUE counts from the day after the due date (grace days included), AFTER_GRACE from the
/// day after the grace end.</item>
/// <item>Daily amount: PCT_PER_DAY = balance × rate %; PCT_PER_YEAR_ACT365 = balance × rate % ÷ 365 (actual days); FIXED_PER_DAY = fixed amount
/// for every day with a positive balance.</item>
/// <item>Caps are applied by the caller (<see cref="Cap"/>); the final amount is rounded DOWN to whole đồng (never above the exact amount).</item>
/// </list>
/// </summary>
public static class PenaltyCalculator
{
    public static PenaltyAccrual Accrue(PenaltyTerms t, DateOnly dueDate, decimal principal, IEnumerable<PenaltyPayment> payments, DateOnly asOf)
    {
        var graceEnd = dueDate.AddDays(t.GraceDays);
        var paid = payments.GroupBy(p => p.Date).Select(g => (Date: g.Key, Amount: g.Sum(x => x.Amount))).OrderBy(p => p.Date).ToList();
        decimal BalanceOn(DateOnly day) => Math.Max(0m, principal - paid.Where(p => p.Date <= day).Sum(p => p.Amount));
        var empty = new PenaltyAccrual(null, graceEnd, 0, 0m, BalanceOn(asOf), 0m, []);
        if (asOf <= graceEnd) return empty;
        // Paid in full by the end of the grace: the grace days themselves never accrue (a later reversal only counts from after the grace).
        var graceKept = BalanceOn(graceEnd) <= 0m;

        var start = t.StartRule == "AFTER_GRACE" ? graceEnd.AddDays(1) : dueDate.AddDays(1);
        var segments = new List<PenaltySegment>();
        var days = 0;
        var max = 0m;
        var total = 0m;
        DateOnly? segFrom = null;
        var segBalance = 0m;
        var segDays = 0;
        var segAmount = 0m;
        void Close(DateOnly to)
        {
            if (segFrom is { } f && segDays > 0) segments.Add(new PenaltySegment(f, to, segDays, segBalance, Math.Round(segAmount, 4)));
            segFrom = null;
            segDays = 0;
            segAmount = 0m;
        }
        for (var d = start; d <= asOf; d = d.AddDays(1))
        {
            var b = d <= graceEnd && graceKept ? 0m : BalanceOn(d);
            if (b <= 0m)
            {
                Close(d.AddDays(-1));
                continue;
            }
            if (segFrom is null || b != segBalance)
            {
                Close(d.AddDays(-1));
                segFrom = d;
                segBalance = b;
            }
            var amount = Daily(t, b);
            segDays++;
            segAmount += amount;
            total += amount;
            days++;
            max = Math.Max(max, b);
        }
        Close(asOf);
        return new PenaltyAccrual(days > 0 ? start : null, graceEnd, days, max, BalanceOn(asOf), total, segments);
    }

    public static decimal Daily(PenaltyTerms t, decimal balance) => t.RateType switch
    {
        "PCT_PER_DAY" => balance * (t.RatePct ?? 0m) / 100m,
        "PCT_PER_YEAR_ACT365" => balance * (t.RatePct ?? 0m) / 100m / 365m,
        "FIXED_PER_DAY" => t.FixedAmountPerDay ?? 0m,
        _ => throw new InvalidOperationException($"Unknown rate type {t.RateType}"),
    };

    /// <summary>Cap in đồng for one installment (PCT_OF_OVERDUE: % of the highest overdue principal) or for the whole contract
    /// (PCT_OF_CONTRACT_VALUE: % of the contract value); null = no cap.</summary>
    public static decimal? Cap(PenaltyTerms t, decimal maxOverdue, decimal? contractValue) => t.CapBasis switch
    {
        "PCT_OF_OVERDUE" => RoundDown(maxOverdue * (t.CapPct ?? 0m) / 100m),
        "PCT_OF_CONTRACT_VALUE" => contractValue is { } v ? RoundDown(v * (t.CapPct ?? 0m) / 100m) : null,
        _ => null,
    };

    public static decimal RoundDown(decimal amount) => Math.Floor(amount);
}
