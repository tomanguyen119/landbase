using System.Globalization;

namespace LandBase.Platform.Formulas.Engine;

/// <summary>Static types of the formula language. INTEGER and DECIMAL are both carried as <see cref="decimal"/> at run time.</summary>
public enum FType { Decimal, Integer, Date, Boolean, String }

public static class FTypes
{
    public static readonly IReadOnlyList<string> Codes = ["DECIMAL", "INTEGER", "DATE", "BOOLEAN", "STRING"];

    public static string Code(FType t) => t switch
    {
        FType.Decimal => "DECIMAL", FType.Integer => "INTEGER", FType.Date => "DATE", FType.Boolean => "BOOLEAN", _ => "STRING",
    };

    public static bool TryParse(string? code, out FType type)
    {
        switch ((code ?? "").Trim().ToUpperInvariant())
        {
            case "DECIMAL": type = FType.Decimal; return true;
            case "INTEGER": type = FType.Integer; return true;
            case "DATE": type = FType.Date; return true;
            case "BOOLEAN": type = FType.Boolean; return true;
            case "STRING": type = FType.String; return true;
            default: type = FType.Decimal; return false;
        }
    }

    public static FType Parse(string code) => TryParse(code, out var t) ? t : throw new ArgumentException($"Unknown formula type {code}");

    public static bool IsNumeric(FType t) => t is FType.Decimal or FType.Integer;

    /// <summary>Display text of a run-time value (invariant culture; dates yyyy-MM-dd).</summary>
    public static string? Display(object? v) => v switch
    {
        null => null,
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool b => b ? "TRUE" : "FALSE",
        _ => v.ToString(),
    };

    /// <summary>
    /// Converts an input (number, numeric string, DateOnly / ISO date string, bool, "true"/"false", string) to the run-time value of the type;
    /// returns false with a Vietnamese reason when it cannot. INTEGER rejects fractions.
    /// </summary>
    public static bool TryCoerce(object? raw, FType type, out object? value, out string? error)
    {
        value = null;
        error = null;
        if (raw is null) return true;
        switch (type)
        {
            case FType.Decimal:
            case FType.Integer:
                decimal d;
                switch (raw)
                {
                    case decimal x: d = x; break;
                    case int x: d = x; break;
                    case long x: d = x; break;
                    case short x: d = x; break;
                    case double x when !double.IsNaN(x) && !double.IsInfinity(x) && Math.Abs(x) < 7.9e27: d = (decimal)x; break;
                    case float x when !float.IsNaN(x) && !float.IsInfinity(x) && Math.Abs(x) < 7.9e27f: d = (decimal)x; break;
                    case string s when decimal.TryParse(s.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var p): d = p; break;
                    default: error = "Không phải số."; return false;
                }
                if (type == FType.Integer && d != decimal.Truncate(d)) { error = "Phải là số nguyên."; return false; }
                value = d;
                return true;
            case FType.Date:
                switch (raw)
                {
                    case DateOnly x: value = x; return true;
                    case DateTime x: value = DateOnly.FromDateTime(x); return true;
                    case string s when DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var p):
                        value = p; return true;
                    default: error = "Ngày phải theo dạng yyyy-MM-dd."; return false;
                }
            case FType.Boolean:
                switch (raw)
                {
                    case bool x: value = x; return true;
                    case string s when bool.TryParse(s.Trim(), out var p): value = p; return true;
                    default: error = "Phải là true / false."; return false;
                }
            default:
                if (raw is string str)
                {
                    if (str.Length > 500) { error = "Chuỗi tối đa 500 ký tự."; return false; }
                    value = str;
                    return true;
                }
                error = "Phải là chuỗi.";
                return false;
        }
    }
}

/// <summary>Hard limits that keep any tenant formula cheap and terminating (no loops exist in the language; these bound size and calls).</summary>
public sealed record FormulaLimits(int MaxLength = 4000, int MaxNodes = 500, int MaxDepth = 32, int MaxCallDepth = 8, int MaxSteps = 20_000,
    int MaxTraceSteps = 1_000, int TimeoutMs = 1_000)
{
    public static readonly FormulaLimits Default = new();
}

/// <summary>A syntax / type problem at a position of the expression text (0-based).</summary>
public sealed record FormulaDiagnostic(string Code, string Message, int Position, int Length);

/// <summary>A failure while evaluating (division by zero, missing value, budget, cycle…). Carries the position in the formula being evaluated.</summary>
public sealed class FormulaRuntimeException(string code, string message, string? formulaCode = null, int position = 0, int length = 0)
    : Exception(message)
{
    public string Code { get; } = code;
    public string? FormulaCode { get; } = formulaCode;
    public int Position { get; } = position;
    public int Length { get; } = length;
}

/// <summary>Rounding of a formula result (explicit per version; no hidden rounding of intermediate values).</summary>
public static class FormulaRounding
{
    public static readonly IReadOnlyList<string> Modes = ["HALF_UP", "HALF_EVEN", "DOWN", "UP"];

    /// <summary>
    /// Mode used when a version declares result digits but no mode (owner's decision 18/12/2026, ADR-092: VND money is "làm tròn lên"): UP =
    /// toward +∞ for a positive amount (ceiling at the declared digits) and away from zero for a negative one (−1 234,4 → −1 235). Versions saved
    /// earlier keep the mode stored with them; explicit ROUND / ROUNDUP / ROUNDDOWN in an expression are unchanged.
    /// </summary>
    public const string DefaultMode = "UP";

    /// <param name="digits">-12 … 10; a negative value rounds to tens, hundreds, thousands… (e.g. -3 = to the thousand đồng).</param>
    public static decimal Round(decimal value, int digits, string mode)
    {
        if (digits is < -12 or > 10) throw new FormulaRuntimeException("FORMULA_ROUND_DIGITS", "Số chữ số làm tròn phải từ -12 đến 10.");
        if (digits < 0)
        {
            var factor = Pow10(-digits);
            return Round(value / factor, 0, mode) * factor;
        }
        return mode switch
        {
            "HALF_EVEN" => decimal.Round(value, digits, MidpointRounding.ToEven),
            "DOWN" => decimal.Round(value, digits, MidpointRounding.ToZero),
            "UP" => decimal.Round(value, digits, value >= 0 ? MidpointRounding.ToPositiveInfinity : MidpointRounding.ToNegativeInfinity),
            _ => decimal.Round(value, digits, MidpointRounding.AwayFromZero),
        };
    }

    public static decimal Pow10(int n)
    {
        var f = 1m;
        for (var i = 0; i < n; i++) f *= 10m;
        return f;
    }
}
