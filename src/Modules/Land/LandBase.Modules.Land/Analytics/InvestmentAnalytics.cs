namespace LandBase.Modules.Land.Analytics;

/// <summary>One cash-flow amount: scenario, period (0 = start), INFLOW / OUTFLOW, category code, amount ≥ 0.</summary>
public sealed record CashFlowItem(string Scenario, int PeriodNo, string Direction, string CategoryCode, decimal Amount);

/// <summary>
/// Inputs of one computation (ADR-102). Rates are ANNUAL effective percentages typed by the user – no default exists; the finance / reinvest
/// rates are optional (MIRR only when both are given). Price steps change every inflow by ±x %; speed steps make sales x % faster / slower
/// (inflows re-timed, costs unchanged). Units total (optional) turns the break-even share into a number of units (rounded up).
/// </summary>
public sealed record AnalyticsInput(string PeriodUnit, decimal DiscountRatePct, decimal? FinanceRatePct, decimal? ReinvestRatePct, int? UnitsTotal,
    IReadOnlyList<CashFlowItem> Items, IReadOnlyList<decimal> PriceSteps, IReadOnlyList<decimal> SpeedSteps);

public sealed record PeriodRow(int PeriodNo, decimal Inflow, decimal Outflow, decimal Net, decimal Cumulative, decimal DiscountedCumulative);
public sealed record CategoryTotal(string Direction, string CategoryCode, decimal Amount);

/// <summary>
/// Metrics of one scenario. Percentages are rounded to 4 decimals, money to the đồng. IRR: status OK / NO_SOLUTION / MULTIPLE / NOT_CONVERGED;
/// on MULTIPLE every root is listed (annualised) and no single IRR is given. Payback figures are in periods and in years.
/// </summary>
public sealed record ScenarioMetrics(string Scenario, decimal Inflow, decimal Outflow, decimal Profit, decimal? MarginPct, decimal? RoiPct, decimal Npv,
    string IrrStatus, decimal? IrrPeriodPct, decimal? IrrAnnualPct, IReadOnlyList<decimal> IrrRootsAnnualPct, decimal? MirrAnnualPct,
    decimal? PaybackPeriods, decimal? PaybackYears, decimal? DiscountedPaybackPeriods, decimal? DiscountedPaybackYears,
    decimal? BreakEvenSellThroughPct, int? BreakEvenUnits, decimal? NpvBreakEvenSellThroughPct, decimal PeakFunding, int? PeakFundingPeriod,
    IReadOnlyList<PeriodRow> Periods, IReadOnlyList<CategoryTotal> Categories);

/// <summary>One cell of the sensitivity grid on the BASE scenario: price change × sales speed change.</summary>
public sealed record SensitivityCell(decimal PricePct, decimal SpeedPct, decimal Npv, decimal Profit, string IrrStatus, decimal? IrrAnnualPct);

public sealed record AnalyticsResult(string PeriodUnit, int PeriodsPerYear, decimal DiscountRatePct, decimal PeriodDiscountRatePct,
    IReadOnlyList<ScenarioMetrics> Scenarios, IReadOnlyList<decimal> PriceSteps, IReadOnlyList<decimal> SpeedSteps,
    IReadOnlyList<SensitivityCell> Sensitivity);

/// <summary>Pure computation of the investment analytics (ADR-102) – no I/O, decimal throughout, unit-tested against reference values.</summary>
public static class InvestmentAnalytics
{
    public static readonly string[] Scenarios = ["BASE", "OPTIMISTIC", "PESSIMISTIC"];
    public static readonly string[] Units = ["MONTH", "QUARTER", "YEAR"];
    public const int MaxPeriod = 600;

    public static int PeriodsPerYear(string unit) => unit switch { "MONTH" => 12, "QUARTER" => 4, "YEAR" => 1, _ => throw new ArgumentOutOfRangeException(nameof(unit)) };

    public static AnalyticsResult Compute(AnalyticsInput input)
    {
        var k = PeriodsPerYear(input.PeriodUnit);
        var rate = FinanceMath.PeriodRate(input.DiscountRatePct / 100m, k);
        decimal? finance = input.FinanceRatePct is { } f ? FinanceMath.PeriodRate(f / 100m, k) : null;
        decimal? reinvest = input.ReinvestRatePct is { } r ? FinanceMath.PeriodRate(r / 100m, k) : null;
        var scenarios = Scenarios.Where(s => input.Items.Any(i => i.Scenario == s))
            .Select(s => Metrics(s, input.Items.Where(i => i.Scenario == s).ToList(), rate, finance, reinvest, k, input.UnitsTotal))
            .ToList();

        var sensitivity = new List<SensitivityCell>();
        var baseItems = input.Items.Where(i => i.Scenario == "BASE").ToList();
        if (baseItems.Count > 0)
        {
            var (inflow, outflow) = Split(baseItems);
            foreach (var p in Steps(input.PriceSteps))
            foreach (var s in Steps(input.SpeedSteps))
            {
                var inn = Retime(inflow.Select(x => x * (1m + p / 100m)).ToArray(), 1m + s / 100m);
                var net = Net(inn, outflow);
                var irr = FinanceMath.Irr(net);
                sensitivity.Add(new SensitivityCell(p, s, Money(FinanceMath.Npv(rate, net)), Money(net.Sum()), irr.Status,
                    irr.Rate is { } x ? Pct(FinanceMath.Annualize(x, k)) : null));
            }
        }
        return new AnalyticsResult(input.PeriodUnit, k, input.DiscountRatePct, Pct(rate), scenarios, Steps(input.PriceSteps), Steps(input.SpeedSteps),
            sensitivity);
    }

    /// <summary>The steps always include 0 (the scenario itself), sorted, distinct.</summary>
    private static IReadOnlyList<decimal> Steps(IReadOnlyList<decimal> steps) => steps.Append(0m).Distinct().Order().ToList();

    private static (decimal[] Inflow, decimal[] Outflow) Split(IReadOnlyList<CashFlowItem> items)
    {
        var n = items.Count == 0 ? 1 : items.Max(i => i.PeriodNo) + 1;
        var inflow = new decimal[n];
        var outflow = new decimal[n];
        foreach (var i in items)
            if (i.Direction == "INFLOW") inflow[i.PeriodNo] += i.Amount; else outflow[i.PeriodNo] += i.Amount;
        return (inflow, outflow);
    }

    private static decimal[] Net(decimal[] inflow, decimal[] outflow)
    {
        var net = new decimal[Math.Max(inflow.Length, outflow.Length)];
        for (var t = 0; t < net.Length; t++) net[t] = (t < inflow.Length ? inflow[t] : 0m) - (t < outflow.Length ? outflow[t] : 0m);
        return net;
    }

    /// <summary>
    /// Re-times inflows for a sales speed factor (1.2 = 20 % faster). The inflow of period t is taken as spread evenly over (t−1, t]; the cumulative
    /// curve C(τ) is compressed / stretched in time: C'(τ) = C(min(τ·speed, end)). The total is unchanged; slower sales add periods.
    /// </summary>
    public static decimal[] Retime(decimal[] inflow, decimal speed)
    {
        if (speed <= 0m) throw new ArgumentOutOfRangeException(nameof(speed));
        if (speed == 1m) return inflow;
        var end = (decimal)inflow.Length;   // τ runs over [0, n]; period t covers (t, t + 1]
        decimal Cum(decimal tau)
        {
            if (tau >= end) return inflow.Sum();
            var i = (int)Math.Floor(tau);
            var acc = 0m;
            for (var u = 0; u < i; u++) acc += inflow[u];
            return acc + inflow[i] * (tau - i);
        }
        var periods = (int)Math.Ceiling(end / speed);
        var result = new decimal[periods];
        var prev = 0m;
        for (var t = 0; t < periods; t++)
        {
            var c = Cum(Math.Min((t + 1) * speed, end));
            result[t] = c - prev;
            prev = c;
        }
        return result;
    }

    private static ScenarioMetrics Metrics(string scenario, IReadOnlyList<CashFlowItem> items, decimal rate, decimal? finance, decimal? reinvest, int k,
        int? units)
    {
        var (inflow, outflow) = Split(items);
        var net = Net(inflow, outflow);
        decimal totalIn = inflow.Sum(), totalOut = outflow.Sum(), profit = totalIn - totalOut;
        var irr = FinanceMath.Irr(net);
        decimal? mirr = finance is { } fr && reinvest is { } rr && FinanceMath.Mirr(net, fr, rr) is { } m ? Pct(FinanceMath.Annualize(m, k)) : null;
        var payback = FinanceMath.Payback(net);
        var dPayback = FinanceMath.DiscountedPayback(net, rate);
        var (peak, peakAt) = FinanceMath.PeakFunding(net);
        var pvIn = FinanceMath.Npv(rate, inflow);
        var pvOut = FinanceMath.Npv(rate, outflow);
        decimal? breakEven = totalIn > 0 ? Pct(totalOut / totalIn) : null;
        int? breakEvenUnits = breakEven is { } be && units is { } u ? (int)Math.Ceiling(be * u / 100m) : null;

        var rows = new List<PeriodRow>();
        decimal cum = 0m, dcum = 0m;
        for (var t = 0; t < net.Length; t++)
        {
            cum += net[t];
            dcum += net[t] / FinanceMath.Pow(1m + rate, t);
            rows.Add(new PeriodRow(t, Money(inflow[t]), Money(outflow[t]), Money(net[t]), Money(cum), Money(dcum)));
        }
        var categories = items.GroupBy(i => (i.Direction, i.CategoryCode)).OrderBy(g => g.Key.Direction).ThenBy(g => g.Key.CategoryCode)
            .Select(g => new CategoryTotal(g.Key.Direction, g.Key.CategoryCode, Money(g.Sum(i => i.Amount)))).ToList();

        return new ScenarioMetrics(scenario, Money(totalIn), Money(totalOut), Money(profit),
            totalIn > 0 ? Pct(profit / totalIn) : null, totalOut > 0 ? Pct(profit / totalOut) : null, Money(FinanceMath.Npv(rate, net)),
            irr.Status, irr.Rate is { } ir ? Pct(ir) : null, irr.Rate is { } ia ? Pct(FinanceMath.Annualize(ia, k)) : null,
            irr.Roots.Select(x => Pct(FinanceMath.Annualize(x, k))).ToList(), mirr,
            Round(payback), payback is { } p ? Round(p / k) : null, Round(dPayback), dPayback is { } d ? Round(d / k) : null,
            breakEven, breakEvenUnits, pvIn > 0 ? Pct(pvOut / pvIn) : null, Money(peak), peakAt, rows, categories);
    }

    private static decimal Money(decimal x) => Math.Round(x, 0, MidpointRounding.AwayFromZero);
    private static decimal Pct(decimal fraction) => Math.Round(fraction * 100m, 4, MidpointRounding.AwayFromZero);
    private static decimal? Round(decimal? x) => x is { } v ? Math.Round(v, 4, MidpointRounding.AwayFromZero) : null;
}
