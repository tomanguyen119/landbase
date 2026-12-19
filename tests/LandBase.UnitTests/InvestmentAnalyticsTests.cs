using LandBase.Modules.Land.Analytics;

namespace LandBase.UnitTests;

/// <summary>
/// ADR-102: investment arithmetic in decimal against reference values (spreadsheet examples recomputed at 50 digits), and the edge cases –
/// all-negative flows, zero rate, an IRR without a real root, several roots, irregular (dated) periods.
/// </summary>
public sealed class InvestmentAnalyticsTests
{
    private static void Near(decimal expected, decimal? actual, decimal tol = 0.0000001m)
    {
        Assert.NotNull(actual);
        Assert.True(Math.Abs(expected - actual!.Value) <= tol, $"expected {expected}, got {actual}");
    }

    [Fact]
    public void Npv_and_irr_match_reference_values()
    {
        decimal[] f = [-70000, 12000, 15000, 18000, 21000, 26000];
        Near(-2683.3114976001390863763652508m, FinanceMath.Npv(0.10m, f), 0.000000001m);
        var irr = FinanceMath.Irr(f);
        Assert.Equal(IrrResult.Ok, irr.Status);
        Near(0.0866309480365316142930942m, irr.Rate, 0.000000001m);
        Assert.Equal(0m, Math.Round(FinanceMath.Npv(irr.Rate!.Value, f), 4));
    }

    [Fact]
    public void Zero_rate_npv_is_the_plain_sum()
    {
        decimal[] f = [-1000, 300, 400, 500, 200];
        Assert.Equal(400m, FinanceMath.Npv(0m, f));
        Assert.Equal(0m, FinanceMath.PeriodRate(0m, 12));
        Assert.Equal(FinanceMath.Payback(f), FinanceMath.DiscountedPayback(f, 0m));
    }

    [Fact]
    public void All_negative_or_all_positive_flows_have_no_irr()
    {
        Assert.Equal(IrrResult.NoSolution, FinanceMath.Irr([-100m, -50m, -10m]).Status);
        Assert.Equal(IrrResult.NoSolution, FinanceMath.Irr([100m, 50m]).Status);
        Assert.Equal(IrrResult.NoSolution, FinanceMath.Irr([0m, 0m]).Status);
        Assert.Null(FinanceMath.Payback([-100m, -50m]));
        Assert.Equal((150m, 1), FinanceMath.PeakFunding([-100m, -50m]));
        Assert.Null(FinanceMath.Mirr([-100m, -50m], 0.1m, 0.1m));
    }

    [Fact]
    public void Irr_without_a_real_root_is_reported_not_guessed()
    {
        // NPV = −100 + 250x − 170x² (x = 1 / (1 + r)) never reaches zero although the flows change sign twice.
        var r = FinanceMath.Irr([-100m, 250m, -170m]);
        Assert.Equal(IrrResult.NoSolution, r.Status);
        Assert.Null(r.Rate);
        Assert.Empty(r.Roots);
    }

    [Fact]
    public void Several_roots_are_all_listed_and_none_is_picked()
    {
        var r = FinanceMath.Irr([-100m, 230m, -132m]);
        Assert.Equal(IrrResult.Multiple, r.Status);
        Assert.Null(r.Rate);
        Assert.Equal(2, r.Roots.Count);
        Near(0.10m, r.Roots[0]);
        Near(0.20m, r.Roots[1]);
    }

    [Fact]
    public void Mirr_matches_the_reference()
    {
        decimal[] f = [-120000, 39000, 30000, 21000, 37000, 46000];
        Near(0.1260941303659051458284218m, FinanceMath.Mirr(f, 0.10m, 0.12m), 0.000000001m);
    }

    [Fact]
    public void Payback_and_discounted_payback_interpolate_within_the_period()
    {
        decimal[] f = [-1000, 300, 400, 500, 200];
        Assert.Equal(2.6m, FinanceMath.Payback(f));
        // Discounted at 10 %: cumulative −21.0368… after period 3, period 4 brings 200 / 1.1⁴ = 136.6027…
        Near(3.1540000m, Math.Round(FinanceMath.DiscountedPayback(f, 0.10m)!.Value, 4), 0.0001m);
        Assert.Equal((1000m, 0), FinanceMath.PeakFunding(f));
        // A late outflow sends the cumulative flow negative again: payback is the LAST recovery.
        Assert.Equal(2.5m, FinanceMath.Payback([-100m, 150m, -100m, 100m]));
        Assert.Equal(0m, FinanceMath.Payback([10m, 5m]));
    }

    [Fact]
    public void Irregular_dated_flows_use_xnpv_and_xirr()
    {
        (DateOnly, decimal)[] f =
        [
            (new DateOnly(2008, 1, 1), -10000m), (new DateOnly(2008, 3, 1), 2750m), (new DateOnly(2008, 10, 30), 4250m),
            (new DateOnly(2009, 2, 15), 3250m), (new DateOnly(2009, 4, 1), 2750m),
        ];
        Near(2086.6476020315366216636m, FinanceMath.Xnpv(0.09m, f), 0.000001m);
        var r = FinanceMath.Xirr(f);
        Assert.Equal(IrrResult.Ok, r.Status);
        Near(0.3733625335188315103m, r.Rate, 0.000000001m);
        Assert.Equal(IrrResult.NoSolution, FinanceMath.Xirr([(new DateOnly(2026, 1, 1), -5m), (new DateOnly(2026, 6, 1), -5m)]).Status);
    }

    [Fact]
    public void Rate_conversions_and_decimal_maths_are_exact_enough()
    {
        Near(0.0094887929345829741263550m, FinanceMath.PeriodRate(0.12m, 12), 0.0000000000001m);
        Near(0.12m, FinanceMath.Annualize(FinanceMath.PeriodRate(0.12m, 12), 12), 0.0000000000001m);
        Near(1m, FinanceMath.Ln(2.718281828459045235360287m), 0.0000000000001m);
        Near(2.718281828459045235360287m, FinanceMath.Exp(1m), 0.0000000000001m);
        Assert.Equal(1024m, FinanceMath.Pow(2m, 10));
        Near(3m, FinanceMath.Root(27m, 3), 0.0000000000001m);
    }

    [Fact]
    public void Scenario_metrics_sensitivity_and_break_even()
    {
        // Yearly: land 1 000 now; build 500 in years 1–2; sales 1 200 in years 2–3 (base), +10 % price grid and ±20 % speed.
        var items = new List<CashFlowItem>
        {
            new("BASE", 0, "OUTFLOW", "LAND", 1000m), new("BASE", 1, "OUTFLOW", "BUILD", 500m), new("BASE", 2, "OUTFLOW", "BUILD", 500m),
            new("BASE", 2, "INFLOW", "SALES", 1200m), new("BASE", 3, "INFLOW", "SALES", 1200m),
            new("PESSIMISTIC", 0, "OUTFLOW", "LAND", 1000m), new("PESSIMISTIC", 1, "OUTFLOW", "BUILD", 500m), new("PESSIMISTIC", 2, "OUTFLOW", "BUILD", 500m),
            new("PESSIMISTIC", 3, "INFLOW", "SALES", 1000m), new("PESSIMISTIC", 4, "INFLOW", "SALES", 1000m),
        };
        var r = InvestmentAnalytics.Compute(new AnalyticsInput("YEAR", 10m, 8m, 10m, 100, items, [-10m, 10m], [-20m, 20m]));
        Assert.Equal(["BASE", "PESSIMISTIC"], r.Scenarios.Select(s => s.Scenario));
        var b = r.Scenarios[0];
        Assert.Equal((2400m, 2000m, 400m), (b.Inflow, b.Outflow, b.Profit));
        Assert.Equal(16.6667m, b.MarginPct);
        Assert.Equal(20m, b.RoiPct);
        Assert.Equal(83.3333m, b.BreakEvenSellThroughPct);
        Assert.Equal(84, b.BreakEvenUnits);   // rounded up
        Assert.Equal(1500m, b.PeakFunding);
        Assert.Equal(1, b.PeakFundingPeriod);
        Assert.Equal(IrrResult.Ok, b.IrrStatus);
        Assert.Equal(Math.Round(FinanceMath.Npv(0.1m, [-1000m, -500m, 700m, 1200m]), 0), b.Npv);
        Assert.NotNull(b.MirrAnnualPct);
        Assert.Equal(4, b.Periods.Count);
        Assert.Equal(400m, b.Periods[^1].Cumulative);
        Assert.Equal(3, b.Categories.Count);
        Assert.True(r.Scenarios[1].Npv < b.Npv);

        Assert.Equal([-10m, 0m, 10m], r.PriceSteps);
        Assert.Equal(9, r.Sensitivity.Count);
        var centre = r.Sensitivity.Single(c => c is { PricePct: 0m, SpeedPct: 0m });
        Assert.Equal(b.Npv, centre.Npv);
        Assert.True(r.Sensitivity.Single(c => c is { PricePct: 10m, SpeedPct: 0m }).Npv > centre.Npv);
        Assert.True(r.Sensitivity.Single(c => c is { PricePct: 0m, SpeedPct: 20m }).Npv > centre.Npv);
        Assert.True(r.Sensitivity.Single(c => c is { PricePct: 0m, SpeedPct: -20m }).Npv < centre.Npv);
        Assert.Equal(b.Profit, r.Sensitivity.Single(c => c is { PricePct: 0m, SpeedPct: -20m }).Profit);   // speed moves money in time, not in total
    }

    [Fact]
    public void Retiming_keeps_the_total_and_stretches_slow_sales()
    {
        decimal[] inflow = [0m, 100m, 100m];
        var slow = InvestmentAnalytics.Retime(inflow, 0.8m);
        Assert.Equal(200m, slow.Sum());
        Assert.Equal(4, slow.Length);
        var fast = InvestmentAnalytics.Retime(inflow, 1.5m);
        Assert.Equal(200m, fast.Sum());
        Assert.Equal(2, fast.Length);
        Assert.Same(inflow, InvestmentAnalytics.Retime(inflow, 1m));
    }

    [Fact]
    public void Cash_flow_file_reads_vietnamese_headers_and_numbers()
    {
        var csv = "Kịch bản;Kỳ;Loại;Mã hạng mục;Diễn giải;Số tiền\nCơ sở;0;Chi;dat;Tiền đất;1.200.000.000\nLạc quan;3;Thu;SALES;;2,5\nX;1;Chi;A;;1\n"u8.ToArray();
        var (lines, errors) = CashFlowFile.Read("dongtien.csv", csv);
        Assert.Equal(2, lines.Count);
        Assert.Equal(("BASE", (short?)0, "OUTFLOW", "DAT", 1_200_000_000m), (lines[0].Scenario, lines[0].PeriodNo, lines[0].Direction, lines[0].CategoryCode, lines[0].Amount!.Value));
        Assert.Equal(("OPTIMISTIC", 2.5m), (lines[1].Scenario, lines[1].Amount!.Value));
        Assert.Equal("SCENARIO", Assert.Single(errors).Code);
        Assert.Equal("FILE_HEADER_MISSING", Assert.Single(CashFlowFile.Read("x.csv", "a;b\n1;2\n"u8.ToArray()).Errors).Code);
    }
}
