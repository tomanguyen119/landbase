namespace LandBase.Modules.Land.Analytics;

/// <summary>
/// Result of an IRR search (ADR-102). <see cref="Status"/>: OK (exactly one root in the search range – <see cref="Rate"/>); NO_SOLUTION (all flows
/// of one sign, or the net present value never crosses zero in the range); MULTIPLE (several roots – <see cref="Rate"/> is null and every root found
/// is listed, the caller must not pick one); NOT_CONVERGED (a bracket did not narrow to the tolerance – never expected with bisection).
/// </summary>
public sealed record IrrResult(string Status, decimal? Rate, IReadOnlyList<decimal> Roots)
{
    public const string Ok = "OK", NoSolution = "NO_SOLUTION", Multiple = "MULTIPLE", NotConverged = "NOT_CONVERGED";
}

/// <summary>
/// Investment arithmetic in <see cref="decimal"/> (ADR-102): NPV, IRR (bracketed bisection over a grid – every sign change is a root, so several
/// roots are reported, never guessed), MIRR, payback and discounted payback, peak funding, and the dated variants XNPV / XIRR (Actual/365) for
/// irregular periods. Flows are indexed by period: <c>flows[t]</c> happens at the END of period t, period 0 is "now" (not discounted).
/// Rates are fractions (0.1 = 10 %) per period unless stated otherwise. No default rate exists anywhere – callers pass the tenant's input.
/// </summary>
public static class FinanceMath
{
    /// <summary>The IRR search range per period: −99 % … +1 000 %.</summary>
    public const decimal IrrLow = -0.99m, IrrHigh = 10m;
    private const decimal Tolerance = 0.000000000001m;   // 1e-12 on the rate
    private const decimal Ln2 = 0.6931471805599453094172321215m;
    private static readonly decimal[] Grid = BuildGrid();

    private static decimal[] BuildGrid()
    {
        var g = new List<decimal>();
        for (var r = IrrLow; r < 1m; r += 0.01m) g.Add(r);
        for (var r = 1m; r <= IrrHigh; r += 0.05m) g.Add(r);
        return [.. g];
    }

    // ---------------------------------------------------------------------------------------------------------------- periodic

    /// <summary>Σ flows[t] / (1 + rate)^t. Throws for rate ≤ −100 %.</summary>
    public static decimal Npv(decimal rate, IReadOnlyList<decimal> flows)
    {
        if (rate <= -1m) throw new ArgumentOutOfRangeException(nameof(rate), "Rate must be above -100 %.");
        if (rate < 0m)
        {
            // (1 + rate)^-t grows without bound for a negative rate: evaluate the future value (no overflow) and bring it back once.
            var fv = FutureValueAtEnd(rate, flows);
            return fv / Pow(1m + rate, flows.Count - 1);
        }
        var x = 1m / (1m + rate);
        var acc = 0m;
        for (var t = flows.Count - 1; t >= 0; t--) acc = acc * x + flows[t];   // Horner on x = 1 / (1 + r) ≤ 1
        return acc;
    }

    /// <summary>Σ flows[t] · (1 + rate)^(T − t): the value at the last period; same sign as the NPV, never overflows for −1 &lt; rate ≤ 0.</summary>
    private static decimal FutureValueAtEnd(decimal rate, IReadOnlyList<decimal> flows)
    {
        var x = 1m + rate;
        var acc = 0m;
        foreach (var f in flows) acc = acc * x + f;
        return acc;
    }

    /// <summary>A function with the sign of the NPV at <paramref name="rate"/> (exact zero at a root) that never overflows inside the search range.</summary>
    private static int NpvSign(decimal rate, IReadOnlyList<decimal> flows) =>
        Math.Sign(rate < 0m ? FutureValueAtEnd(rate, flows) : Npv(rate, flows));

    /// <summary>
    /// Internal rate of return per period. Scans a fixed grid over [−99 %, 1 000 %], bisects every sign change of the NPV to 1e-12 and reports all
    /// roots. Flows of one sign only (or all zero) ⇒ NO_SOLUTION without searching. A root where the NPV only touches zero (double root) is not
    /// detected – it is reported as NO_SOLUTION, which is the safe side.
    /// </summary>
    public static IrrResult Irr(IReadOnlyList<decimal> flows)
    {
        if (!flows.Any(f => f > 0) || !flows.Any(f => f < 0)) return new IrrResult(IrrResult.NoSolution, null, []);
        return Search(r => NpvSign(r, flows));
    }

    private static IrrResult Search(Func<decimal, int> sign)
    {
        var roots = new List<decimal>();
        var converged = true;
        decimal? prevRate = null;
        var prevSign = 0;
        foreach (var r in Grid)
        {
            var s = sign(r);
            if (s == 0) { roots.Add(r); prevRate = null; prevSign = 0; continue; }
            if (prevRate is { } a && prevSign != 0 && s != prevSign)
            {
                var (root, ok) = Bisect(sign, a, r, prevSign);
                roots.Add(root);
                converged &= ok;
            }
            prevRate = r;
            prevSign = s;
        }
        var rounded = roots.Select(x => Math.Round(x, 10)).Distinct().ToList();
        if (!converged) return new IrrResult(IrrResult.NotConverged, null, rounded);
        return rounded.Count switch
        {
            0 => new IrrResult(IrrResult.NoSolution, null, []),
            1 => new IrrResult(IrrResult.Ok, rounded[0], rounded),
            _ => new IrrResult(IrrResult.Multiple, null, rounded),
        };
    }

    private static (decimal Root, bool Converged) Bisect(Func<decimal, int> sign, decimal lo, decimal hi, int signLo)
    {
        for (var i = 0; i < 200; i++)
        {
            var mid = (lo + hi) / 2m;
            var s = sign(mid);
            if (s == 0) return (mid, true);
            if (s == signLo) lo = mid; else hi = mid;
            if (hi - lo < Tolerance) return ((lo + hi) / 2m, true);
        }
        return ((lo + hi) / 2m, false);
    }

    /// <summary>
    /// Modified IRR per period: negative flows discounted to period 0 at <paramref name="financeRate"/>, positive flows compounded to the last period
    /// at <paramref name="reinvestRate"/>; (FV⁺ / −PV⁻)^(1/T) − 1. Null when there is no negative or no positive flow, or a single period.
    /// </summary>
    public static decimal? Mirr(IReadOnlyList<decimal> flows, decimal financeRate, decimal reinvestRate)
    {
        var n = flows.Count - 1;
        if (n < 1 || financeRate <= -1m || reinvestRate <= -1m) return null;
        decimal pvNeg = 0m, fvPos = 0m;
        for (var t = 0; t <= n; t++)
        {
            if (flows[t] < 0) pvNeg += flows[t] / Pow(1m + financeRate, t);
            else if (flows[t] > 0) fvPos += flows[t] * Pow(1m + reinvestRate, n - t);
        }
        if (pvNeg == 0m || fvPos == 0m) return null;
        return Root(fvPos / -pvNeg, n) - 1m;
    }

    /// <summary>
    /// Payback in periods (fractional, the flow of a period assumed spread evenly over it): the point after which the cumulative flow never goes
    /// negative again. 0 when it is never negative; null when it ends negative.
    /// </summary>
    public static decimal? Payback(IReadOnlyList<decimal> flows) => PaybackOf(flows);

    /// <summary>Payback on the flows discounted at <paramref name="rate"/> per period.</summary>
    public static decimal? DiscountedPayback(IReadOnlyList<decimal> flows, decimal rate) =>
        PaybackOf(flows.Select((f, t) => f / Pow(1m + rate, t)).ToList());

    private static decimal? PaybackOf(IReadOnlyList<decimal> flows)
    {
        var cum = new decimal[flows.Count];
        var acc = 0m;
        for (var t = 0; t < flows.Count; t++) cum[t] = acc += flows[t];
        if (cum.Length == 0 || cum[^1] < 0) return null;
        var last = -1;   // last period with a negative cumulative flow
        for (var t = 0; t < cum.Length; t++) if (cum[t] < 0) last = t;
        if (last < 0) return 0m;
        var next = last + 1;   // exists: cum[^1] >= 0
        return last + (-cum[last]) / flows[next];
    }

    /// <summary>The largest cumulative shortfall (≥ 0) and the period it is reached (the first one), 0 / null when never negative.</summary>
    public static (decimal Amount, int? Period) PeakFunding(IReadOnlyList<decimal> flows)
    {
        decimal acc = 0m, min = 0m;
        int? at = null;
        for (var t = 0; t < flows.Count; t++)
        {
            acc += flows[t];
            if (acc < min) { min = acc; at = t; }
        }
        return (-min, at);
    }

    // ---------------------------------------------------------------------------------------------------------------- rates

    /// <summary>The rate per period equivalent to an annual effective rate: (1 + annual)^(1/k) − 1.</summary>
    public static decimal PeriodRate(decimal annual, int periodsPerYear) =>
        periodsPerYear == 1 ? annual : Root(1m + annual, periodsPerYear) - 1m;

    /// <summary>The annual effective rate of a rate per period: (1 + r)^k − 1.</summary>
    public static decimal Annualize(decimal periodRate, int periodsPerYear) => Pow(1m + periodRate, periodsPerYear) - 1m;

    // ---------------------------------------------------------------------------------------------------------------- dated (irregular)

    /// <summary>Σ amount / (1 + annualRate)^((date − first date) / 365) – Excel's XNPV convention.</summary>
    public static decimal Xnpv(decimal annualRate, IReadOnlyList<(DateOnly Date, decimal Amount)> flows)
    {
        if (annualRate <= -1m) throw new ArgumentOutOfRangeException(nameof(annualRate), "Rate must be above -100 %.");
        if (flows.Count == 0) return 0m;
        var d0 = flows.Min(f => f.Date).DayNumber;
        var ln = Ln(1m + annualRate);
        return flows.Sum(f => f.Amount * Exp(-ln * (f.Date.DayNumber - d0) / 365m));
    }

    /// <summary>Annual IRR of dated flows (Excel's XIRR convention), same search and statuses as <see cref="Irr"/>.</summary>
    public static IrrResult Xirr(IReadOnlyList<(DateOnly Date, decimal Amount)> flows)
    {
        if (!flows.Any(f => f.Amount > 0) || !flows.Any(f => f.Amount < 0)) return new IrrResult(IrrResult.NoSolution, null, []);
        var d0 = flows.Min(f => f.Date).DayNumber;
        var dn = flows.Max(f => f.Date).DayNumber;
        return Search(r =>
        {
            var ln = Ln(1m + r);
            // r < 0: scale by (1 + r)^(span) so every exponent is ≥ 0 and nothing overflows; same sign.
            return Math.Sign(r < 0m
                ? flows.Sum(f => f.Amount * Exp(ln * (dn - f.Date.DayNumber) / 365m))
                : flows.Sum(f => f.Amount * Exp(-ln * (f.Date.DayNumber - d0) / 365m)));
        });
    }

    // ---------------------------------------------------------------------------------------------------------------- decimal maths

    /// <summary>x^n for an integer n (square-and-multiply, exact in decimal up to rounding of the 28th digit).</summary>
    public static decimal Pow(decimal x, int n)
    {
        if (n < 0) return 1m / Pow(x, -n);
        var result = 1m;
        var b = x;
        while (n > 0)
        {
            if ((n & 1) == 1) result *= b;
            n >>= 1;
            if (n > 0) b *= b;
        }
        return result;
    }

    /// <summary>The positive k-th root of a &gt; 0 (Newton in decimal).</summary>
    public static decimal Root(decimal a, int k)
    {
        if (a <= 0m) throw new ArgumentOutOfRangeException(nameof(a));
        if (k == 1) return a;
        var x = (decimal)Math.Pow((double)a, 1.0 / k);   // start close, then refine in decimal
        for (var i = 0; i < 100; i++)
        {
            var next = ((k - 1) * x + a / Pow(x, k - 1)) / k;
            if (Math.Abs(next - x) < 0.0000000000000000000001m) return next;
            x = next;
        }
        return x;
    }

    /// <summary>Natural logarithm of x &gt; 0 (range reduction by powers of 2, then the atanh series).</summary>
    public static decimal Ln(decimal x)
    {
        if (x <= 0m) throw new ArgumentOutOfRangeException(nameof(x));
        var k = 0;
        while (x > 2m) { x /= 2m; k++; }
        while (x < 1m) { x *= 2m; k--; }
        var y = (x - 1m) / (x + 1m);
        var y2 = y * y;
        decimal sum = 0m, term = y;
        for (var n = 1; n < 400; n += 2)
        {
            var add = term / n;
            if (add == 0m) break;
            sum += add;
            term *= y2;
        }
        return 2m * sum + k * Ln2;
    }

    /// <summary>e^x; 0 below −65 (beyond decimal precision), overflow above 65.</summary>
    public static decimal Exp(decimal x)
    {
        if (x < -65m) return 0m;
        if (x > 65m) throw new OverflowException("Exp argument too large.");
        var n = (int)Math.Round(x / Ln2);
        var r = x - n * Ln2;   // |r| ≤ ln2 / 2
        decimal sum = 1m, term = 1m;
        for (var i = 1; i < 100; i++)
        {
            term *= r / i;
            if (term == 0m) break;
            sum += term;
        }
        return sum * Pow(2m, n);
    }
}
