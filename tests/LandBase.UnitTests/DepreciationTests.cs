using LandBase.Modules.Asset;
using Xunit;

namespace LandBase.UnitTests;

public sealed class DepreciationTests
{
    private static readonly DateOnly Start = new(2026, 11, 15);

    [Fact]
    public void Straight_line_by_month_counts_the_start_month_in_full_and_the_last_month_takes_the_remainder()
    {
        // 100,000,000 over 3 months: 33,333,333 + 33,333,333 + 33,333,334.
        Assert.Equal((1, 33_333_333m), Calc(new DateOnly(2026, 11, 30), 0));
        Assert.Equal((2, 33_333_333m), Calc(new DateOnly(2026, 12, 31), 33_333_333m));
        Assert.Equal((3, 33_333_334m), Calc(new DateOnly(2027, 1, 31), 66_666_666m));
        // Before the start month, and once fully depreciated: nothing.
        Assert.Equal(0m, Calc(new DateOnly(2026, 10, 31), 0).Amount);
        Assert.Equal(0m, Calc(new DateOnly(2027, 2, 28), 100_000_000m).Amount);
        // A missed month is not caught up silently: the monthly amount stays, the last month settles the rest.
        Assert.Equal((3, 66_666_667m), Calc(new DateOnly(2027, 1, 31), 33_333_333m));
    }

    [Fact]
    public void Residual_value_is_not_depreciated()
    {
        Assert.Equal((1, 10_000_000m), DepreciationService.Calculate(130_000_000m, 10_000_000m, 12, Start, new DateOnly(2026, 11, 30), 0));
    }

    private static (short MonthIndex, decimal Amount) Calc(DateOnly periodEnd, decimal accumulated) =>
        DepreciationService.Calculate(100_000_000m, 0m, 3, Start, periodEnd, accumulated);
}
