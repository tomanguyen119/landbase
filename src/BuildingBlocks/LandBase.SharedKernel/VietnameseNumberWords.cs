using System.Text;

namespace LandBase.SharedKernel;

/// <summary>
/// Amounts in words in Vietnamese ("bằng chữ", ADR-085): 1.200.000.000 → "Một tỷ hai trăm triệu đồng". Pure function, no culture lookup.
/// Reading rules (the usual reading on Vietnamese contracts and invoices):
///  • groups of three digits named "nghìn", "triệu", "tỷ"; above a billion the scale repeats on the billions part (1.000.000.000.000 = "một nghìn tỷ");
///  • a zero group is skipped; a non-leading group is read with all three digits ("không trăm", "linh"): 1.000.005 = "một triệu không trăm linh năm";
///  • tens: 0 + unit ⇒ "linh", 1 ⇒ "mười", n ⇒ "n mươi"; units after a ten: 1 ⇒ "mốt" (from 21), 5 ⇒ "lăm" (from 15), 4 stays "bốn";
///  • VND has no minor unit: the amount is rounded to whole đồng (half away from zero); a negative amount starts with "Âm".
/// </summary>
public static class VietnameseNumberWords
{
    private static readonly string[] Digits = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];

    /// <summary>"Một tỷ hai trăm triệu đồng"; 0 ⇒ "Không đồng".</summary>
    public static string ToVndWords(decimal amount)
    {
        var rounded = Math.Round(amount, 0, MidpointRounding.AwayFromZero);
        var words = ToWords(rounded) + " đồng";
        return char.ToUpper(words[0]) + words[1..];
    }

    /// <summary>The integer part in words, lower case ("một nghìn không trăm hai mươi mốt"); fractions are not read.</summary>
    public static string ToWords(decimal number)
    {
        var n = decimal.Truncate(number);
        if (n == 0) return "không";
        var negative = n < 0;
        var text = Read(Math.Abs(n), leading: true);
        return negative ? "âm " + text : text;
    }

    private const decimal Billion = 1_000_000_000m;

    /// <summary>Reads n &gt; 0. Above a billion: (n / 10^9) read recursively + "tỷ" + the rest read as non-leading groups.</summary>
    private static string Read(decimal n, bool leading)
    {
        var sb = new StringBuilder();
        if (n >= Billion)
        {
            sb.Append(Read(decimal.Truncate(n / Billion), leading)).Append(" tỷ");
            leading = false;
            n %= Billion;
        }
        (int Value, string Unit)[] groups = [((int)(n / 1_000_000m), "triệu"), ((int)(n / 1000m % 1000m), "nghìn"), ((int)(n % 1000m), "")];
        foreach (var (value, unit) in groups)
        {
            if (value == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(ReadGroup(value, full: !leading));
            if (unit.Length > 0) sb.Append(' ').Append(unit);
            leading = false;
        }
        return sb.ToString();
    }

    /// <summary>A group 1..999. <paramref name="full"/>: a group after a higher one keeps "không trăm" / "linh".</summary>
    private static string ReadGroup(int value, bool full)
    {
        var hundreds = value / 100;
        var tens = value / 10 % 10;
        var units = value % 10;
        var parts = new List<string>(4);
        if (hundreds > 0 || full) parts.Add(Digits[hundreds] + " trăm");
        if (tens == 0)
        {
            if (units > 0)
            {
                if (parts.Count > 0) parts.Add("linh");
                parts.Add(Digits[units]);
            }
            return string.Join(' ', parts);
        }
        parts.Add(tens == 1 ? "mười" : Digits[tens] + " mươi");
        if (units > 0)
            parts.Add(units switch
            {
                1 when tens >= 2 => "mốt",
                5 => "lăm",
                _ => Digits[units],
            });
        return string.Join(' ', parts);
    }
}
