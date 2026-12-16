namespace LandBase.SharedKernel;

/// <summary>
/// Rounding primitives for money. The rounding mode/decimals for a tenant come from the business rule PRICE_ROUNDING;
/// this type only applies a given policy deterministically (no hidden defaults).
/// </summary>
public enum MoneyRoundingMode { AwayFromZero, ToEven, Down, Up }

public static class MoneyMath
{
    public static decimal Round(decimal value, int decimals, MoneyRoundingMode mode)
    {
        if (decimals is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(decimals));
        return mode switch
        {
            MoneyRoundingMode.AwayFromZero => Math.Round(value, decimals, MidpointRounding.AwayFromZero),
            MoneyRoundingMode.ToEven => Math.Round(value, decimals, MidpointRounding.ToEven),
            MoneyRoundingMode.Down => Math.Round(value, decimals, MidpointRounding.ToZero),
            MoneyRoundingMode.Up => RoundUp(value, decimals),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
    }

    private static decimal RoundUp(decimal value, int decimals)
    {
        var factor = (decimal)Math.Pow(10, decimals);
        return value >= 0 ? Math.Ceiling(value * factor) / factor : Math.Floor(value * factor) / factor;
    }

    /// <summary>Percent (0–100 scale) of a base amount, unrounded.</summary>
    public static decimal Percent(decimal baseAmount, decimal pct) => baseAmount * pct / 100m;
}
