using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LandBase.Platform.AI;

/// <summary>Grounding status of an assistant answer (ai.Message.GroundingStatus, ADR-100).</summary>
public static class GroundingStatuses
{
    /// <summary>No checkable number in the answer (or the turn did not produce an answer).</summary>
    public const string NotApplicable = "NOT_APPLICABLE";
    /// <summary>Every checkable number matches a value of this turn's tool results (or the question).</summary>
    public const string Grounded = "GROUNDED";
    /// <summary>Some numbers match, some do not.</summary>
    public const string Partial = "PARTIAL";
    /// <summary>No checkable number matches: the figures did not come from the data that was read.</summary>
    public const string Ungrounded = "UNGROUNDED";
}

public enum GroundedNumberKind { Amount, Percent, Count, Date, Number }

/// <summary>One reading of a figure: its value and the display-rounding tolerance (half of the last shown unit): "1,2 tỷ" ± 50 000 000,
/// "35%" ± 0,5, "1.234.567" ± 0,5.</summary>
public sealed record GroundedValue(decimal Value, decimal Tolerance);

/// <summary>A figure found in a text. <paramref name="Candidates"/> holds the possible readings of an ambiguous literal ("1.234" is 1234 in
/// Vietnamese grouping, 1,234 in English decimals); a date is encoded as yyyyMMdd with tolerance 0.</summary>
public sealed record GroundedNumber(string Text, IReadOnlyList<GroundedValue> Candidates, GroundedNumberKind Kind, int Index);

/// <summary>Outcome of the check: status, how many figures were checked and the ones that matched nothing (as written in the answer).</summary>
public sealed record GroundingResult(string Status, int Checked, IReadOnlyList<string> Unmatched, string? Warning)
{
    public static readonly GroundingResult NotApplicable = new(GroundingStatuses.NotApplicable, 0, [], null);
}

/// <summary>
/// Deterministic numeric grounding (09 §7, ADR-100). After an answer is produced, every figure in it – VND amounts ("1.234.567 đ",
/// "1,2 tỷ", "350 triệu"), percentages, counts with a unit, dates – must be a value of the tool results of the same turn, up to display
/// rounding and formatting (scale words, ratio shown as %), or a figure the user typed. Not checked: periods ("tháng 12", "quý 4",
/// "năm 2026", "12/2026"), codes and document numbers ("HĐ-2026/0012", "A-12.05", "123/QĐ-UBND"), legal references ("Điều 5"),
/// instalment / step ordinals ("đợt 3"), list markers, clock times and bare small integers (0–10) without a unit.
/// No model is involved; derived figures (sums, differences, ratios computed by the model) do not match on purpose – a derived figure
/// must come from a tool.
/// </summary>
public static partial class AiGrounding
{
    public const string UngroundedWarning =
        "Cảnh báo: các số liệu trong câu trả lời không đối chiếu được với dữ liệu hệ thống mà trợ lý đã tra cứu ({0}). " +
        "Không dùng các số này khi chưa kiểm tra trên màn hình nghiệp vụ.";
    public const string PartialWarning =
        "Lưu ý: một số số liệu không đối chiếu được với dữ liệu hệ thống mà trợ lý đã tra cứu ({0}). Hãy kiểm tra trên màn hình nghiệp vụ trước khi dùng.";

    private const int MaxFacts = 50_000;

    /// <summary>Checks <paramref name="answer"/> against the tool results of the turn (fenced JSON or text) and the user's own text
    /// (question, today's date): figures typed by the user are not the model's invention.</summary>
    public static GroundingResult Check(string answer, IEnumerable<string> toolResults, IEnumerable<string>? userTexts = null)
    {
        var numbers = Extract(answer);
        if (numbers.Count == 0) return GroundingResult.NotApplicable;
        var facts = new FactSet();
        foreach (var r in toolResults) facts.AddToolResult(r);
        foreach (var t in userTexts ?? []) facts.AddText(t);

        var unmatched = new List<string>();
        foreach (var n in numbers)
            if (!facts.Matches(n) && !unmatched.Contains(n.Text, StringComparer.Ordinal)) unmatched.Add(n.Text);
        var matchedCount = numbers.Count(n => !unmatched.Contains(n.Text, StringComparer.Ordinal));
        var status = unmatched.Count == 0 ? GroundingStatuses.Grounded : matchedCount == 0 ? GroundingStatuses.Ungrounded : GroundingStatuses.Partial;
        var list = string.Join(", ", unmatched.Take(10)) + (unmatched.Count > 10 ? ", …" : "");
        var warning = status switch
        {
            GroundingStatuses.Ungrounded => string.Format(CultureInfo.InvariantCulture, UngroundedWarning, list),
            GroundingStatuses.Partial => string.Format(CultureInfo.InvariantCulture, PartialWarning, list),
            _ => null,
        };
        return new GroundingResult(status, numbers.Count, unmatched, warning);
    }

    // ------------------------------------------------------------------ extraction

    /// <summary>The checkable figures of a Vietnamese text, in order.</summary>
    public static IReadOnlyList<GroundedNumber> Extract(string text) => Extract(text, loose: false);

    private static IReadOnlyList<GroundedNumber> Extract(string text, bool loose)
    {
        var result = new List<GroundedNumber>();
        if (string.IsNullOrEmpty(text)) return result;
        var taken = new bool[text.Length];
        void Take(int start, int length) { for (var i = start; i < start + length && i < taken.Length; i++) taken[i] = true; }

        // Dates first (their digits are not amounts), then periods and references that are never checked.
        foreach (Match m in DateDmy().Matches(text))
            if (TryDate(m.Groups["y"].Value, m.Groups["m"].Value, m.Groups["d"].Value, out var v))
            { result.Add(new GroundedNumber(m.Value, [new GroundedValue(v, 0)], GroundedNumberKind.Date, m.Index)); Take(m.Index, m.Length); }
        foreach (Match m in DateIso().Matches(text))
            if (!taken[m.Index] && TryDate(m.Groups["y"].Value, m.Groups["m"].Value, m.Groups["d"].Value, out var v))
            { result.Add(new GroundedNumber(m.Value, [new GroundedValue(v, 0)], GroundedNumberKind.Date, m.Index)); Take(m.Index, m.Length); }
        foreach (Match m in DateWords().Matches(text))
            if (!taken[m.Index] && TryDate(m.Groups["y"].Value, m.Groups["m"].Value, m.Groups["d"].Value, out var v))
            { result.Add(new GroundedNumber(m.Value, [new GroundedValue(v, 0)], GroundedNumberKind.Date, m.Index)); Take(m.Index, m.Length); }
        if (!loose)
        {
            foreach (Match m in Excluded().Matches(text)) Take(m.Index, m.Length);
            foreach (Match m in ListMarker().Matches(text)) Take(m.Groups["n"].Index, m.Groups["n"].Length);
        }

        foreach (Match m in NumberLiteral().Matches(text))
        {
            if (taken[m.Index]) continue;
            var start = m.Index;
            var end = m.Index + m.Length;
            var prev = start > 0 ? text[start - 1] : ' ';
            // Part of a code or reference: glued to a letter or joined by - / _ # : . to something else.
            var before2 = start > 1 ? text[start - 2] : ' ';
            if (!loose && (char.IsLetter(prev) || prev is '_' or '#' or ':' || (prev is '-' or '/' or '.' && char.IsLetterOrDigit(before2))))
                continue;
            if (!loose && end < text.Length && (text[end] is ':' || (text[end] is '/' or '-' or '_' && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]))))
                continue;

            var tail = text[end..];
            var unit = UnitAfter().Match(tail);
            if (!loose && end < text.Length && char.IsLetter(text[end]) && !unit.Success) continue; // glued to a word: a code ("3PN" is fine as a word, not a figure)

            var literal = m.Value;
            var scale = 1m;
            var kind = GroundedNumberKind.Number;
            var shown = literal;
            if (unit.Success)
            {
                shown = text.Substring(start, end - start + unit.Length).TrimEnd();
                var s = unit.Groups["scale"].Value.ToLowerInvariant();
                scale = s switch
                {
                    "nghìn tỷ" or "ngàn tỷ" or "nghìn tỉ" or "ngàn tỉ" => 1_000_000_000_000m,
                    "tỷ" or "tỉ" => 1_000_000_000m,
                    "triệu" or "tr" => 1_000_000m,
                    "nghìn" or "ngàn" or "k" => 1_000m,
                    _ => 1m,
                };
                if (unit.Groups["pct"].Success) kind = GroundedNumberKind.Percent;
                else if (unit.Groups["cur"].Success || scale > 1m) kind = GroundedNumberKind.Amount;
                else if (unit.Groups["cnt"].Success) kind = GroundedNumberKind.Count;
            }
            else if (CurrencyBefore().IsMatch(text.AsSpan(Math.Max(0, start - 5), Math.Min(5, start)))) kind = GroundedNumberKind.Amount; // "VND 1.000.000"
            var readings = Parse(literal);
            if (readings.Count == 0) continue;
            var candidates = readings.Select(r => new GroundedValue(r.Value * scale, 0.5m * Pow10(-r.Decimals) * scale)).ToList();

            if (!loose && kind == GroundedNumberKind.Number)
            {
                var (v, decimals) = readings[0];
                if (decimals == 0 && v >= 0 && v <= 10) continue;                       // "hai lựa chọn", "3 bước": not a figure
                if (decimals == 0 && literal.Length == 4 && v is >= 1900 and <= 2100) continue; // a year
            }
            result.Add(new GroundedNumber(shown, candidates, kind, start));
            Take(start, shown.Length);
        }
        return result.OrderBy(n => n.Index).ToList();
    }

    /// <summary>Readings of a literal with the number of decimals each shows: Vietnamese conventions (dot groups thousands, comma marks
    /// decimals), plus the English reading when the literal is ambiguous ("1.234", "1,234": one separator followed by three digits).</summary>
    internal static IReadOnlyList<(decimal Value, int Decimals)> Parse(string literal)
    {
        var values = new List<(decimal, int)>();
        void Add(string invariant, int decimals)
        {
            if (decimal.TryParse(invariant, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && !values.Any(x => x.Item1 == v))
                values.Add((v, decimals));
        }
        if (ViGrouped().IsMatch(literal))
        {
            var parts = literal.Split(',');
            Add(parts[0].Replace(".", "") + (parts.Length > 1 ? "." + parts[1] : ""), parts.Length > 1 ? parts[1].Length : 0);
            if (parts.Length == 1 && parts[0].Count(c => c == '.') == 1) Add(parts[0], 3);
        }
        else if (EnGrouped().IsMatch(literal))
        {
            var parts = literal.Split('.');
            if (parts.Length == 1 && parts[0].Count(c => c == ',') == 1) Add(parts[0].Replace(',', '.'), 3);
            Add(parts[0].Replace(",", "") + (parts.Length > 1 ? "." + parts[1] : ""), parts.Length > 1 ? parts[1].Length : 0);
        }
        else if (literal.Contains(',')) Add(literal.Replace(',', '.'), literal.Length - literal.IndexOf(',') - 1);
        else Add(literal, literal.Contains('.') ? literal.Length - literal.IndexOf('.') - 1 : 0);
        return values;
    }

    private static bool TryDate(string y, string m, string d, out decimal encoded)
    {
        encoded = 0;
        if (!int.TryParse(y, out var yy) || !int.TryParse(m, out var mm) || !int.TryParse(d, out var dd)) return false;
        if (yy < 1900 || yy > 2200 || mm < 1 || mm > 12 || dd < 1 || dd > DateTime.DaysInMonth(yy, mm)) return false;
        encoded = yy * 10000 + mm * 100 + dd;
        return true;
    }

    private static decimal Pow10(int e)
    {
        var r = 1m;
        for (var i = 0; i < Math.Abs(e); i++) r *= 10m;
        return e < 0 ? 1m / r : r;
    }

    // ------------------------------------------------------------------ facts

    /// <summary>Values the answer may cite: every number of the tool results (JSON numbers, numeric / date strings, figures inside text),
    /// the length of every array (the model may count rows), and the user's own figures.</summary>
    private sealed class FactSet
    {
        private readonly HashSet<decimal> _values = [];
        private readonly HashSet<decimal> _dates = [];

        public void AddToolResult(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return;
            var start = content.IndexOfAny(['{', '[']);
            var end = Math.Max(content.LastIndexOf('}'), content.LastIndexOf(']'));
            if (start >= 0 && end > start)
            {
                try
                {
                    using var doc = JsonDocument.Parse(content.AsMemory(start, end - start + 1));
                    Walk(doc.RootElement);
                    return;
                }
                catch (JsonException) { }
            }
            AddText(content);
        }

        public void AddText(string text)
        {
            foreach (var n in Extract(text, loose: true))
                foreach (var c in n.Candidates) Add(n.Kind == GroundedNumberKind.Date ? _dates : _values, c.Value);
        }

        private void Walk(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Number:
                    if (e.TryGetDecimal(out var d)) Add(_values, d);
                    break;
                case JsonValueKind.String:
                    var s = e.GetString() ?? "";
                    if (s.Length >= 10 && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) && IsoPrefix().IsMatch(s))
                    {
                        Add(_dates, dt.Year * 10000 + dt.Month * 100 + dt.Day);
                        // A UTC instant is shown in Vietnam time (UTC+7).
                        if (s.EndsWith('Z') || s.Contains('+') || s.Length > 10)
                        {
                            var vn = dt.Kind == DateTimeKind.Utc || s.EndsWith('Z') ? dt.ToUniversalTime().AddHours(7) : dt;
                            Add(_dates, vn.Year * 10000 + vn.Month * 100 + vn.Day);
                        }
                    }
                    else if (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) Add(_values, n);
                    else AddText(s);
                    break;
                case JsonValueKind.Array:
                    Add(_values, e.GetArrayLength());
                    foreach (var x in e.EnumerateArray()) Walk(x);
                    break;
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject()) Walk(p.Value);
                    break;
            }
        }

        private static void Add(HashSet<decimal> set, decimal v)
        {
            if (set.Count < MaxFacts) set.Add(Math.Abs(v));
        }

        public bool Matches(GroundedNumber n)
        {
            if (n.Kind == GroundedNumberKind.Date) return n.Candidates.Any(c => _dates.Contains(c.Value));
            foreach (var cand in n.Candidates)
            {
                var c = Math.Abs(cand.Value);
                foreach (var f in _values)
                {
                    if (Math.Abs(c - f) <= cand.Tolerance) return true;
                    // A ratio stored as a fraction (0.355) shown as a percentage (35,5%).
                    if (n.Kind == GroundedNumberKind.Percent && f <= 1m && Math.Abs(c - f * 100m) <= cand.Tolerance) return true;
                }
            }
            return false;
        }
    }

    // ------------------------------------------------------------------ patterns

    [GeneratedRegex(@"(?<![\d.,/])(?<d>\d{1,2})[/.\-](?<m>\d{1,2})[/.\-](?<y>\d{4})(?![\d])")]
    private static partial Regex DateDmy();

    [GeneratedRegex(@"(?<![\d.,/])(?<y>\d{4})-(?<m>\d{2})-(?<d>\d{2})(?![\d])")]
    private static partial Regex DateIso();

    [GeneratedRegex(@"ngày\s+(?<d>\d{1,2})\s+tháng\s+(?<m>\d{1,2})\s+năm\s+(?<y>\d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex DateWords();

    /// <summary>Periods, references, ordinals and times – never checked.</summary>
    [GeneratedRegex(@"(?<![\p{L}])tháng\s+\d{1,2}(\s*/\s*\d{4}|\s+năm\s+\d{4})?(?![\d.,]?\d)|" +
                    @"(?<![\p{L}])năm\s+\d{4}(?![\d.,]?\d)|" +
                    @"(?<![\p{L}])(quý|q)\s*[1-4](\s*/\s*\d{4}|\s+năm\s+\d{4})?(?![\d.,]?\d)|" +
                    @"(?<![\p{L}])(kỳ|tuần|điều|khoản|điểm|đợt|lần|bước|mục|phần|chương|tầng|lô|tòa|toà|block|phòng|giai đoạn|phương án|top|hạng|thứ|phụ lục|bảng|biểu)\s+(số\s+)?\d{1,3}(?![\d.,]?\d)|" +
                    @"(?<![\p{L}])(nghị định|thông tư|luật|quyết định|công văn|văn bản)\s+(số\s+)?\d+|" +
                    @"(?<![\d])\d{1,2}\s*/\s*\d{4}(?![\d/])|" +
                    @"(?<![\d])\d{1,2}[:h]\d{2}(?![\d])",
        RegexOptions.IgnoreCase)]
    private static partial Regex Excluded();

    [GeneratedRegex(@"(?m)^\s*(?<n>\d{1,2})[.)]\s")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"(?<![\d.,])(\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:[.,]\d+)?)(?![\d])")]
    private static partial Regex NumberLiteral();

    [GeneratedRegex(@"^\d{1,3}(?:\.\d{3})+(?:,\d+)?$")]
    private static partial Regex ViGrouped();

    [GeneratedRegex(@"^\d{1,3}(?:,\d{3})+(?:\.\d+)?$")]
    private static partial Regex EnGrouped();

    [GeneratedRegex(@"(VND|VNĐ|₫)\s?$", RegexOptions.IgnoreCase)]
    private static partial Regex CurrencyBefore();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}")]
    private static partial Regex IsoPrefix();

    /// <summary>Scale word, currency, percent or a counting unit right after the literal.</summary>
    [GeneratedRegex(@"^\s?(?:(?<scale>nghìn tỷ|ngàn tỷ|nghìn tỉ|ngàn tỉ|tỷ|tỉ|triệu|tr|nghìn|ngàn|k)(?![\p{L}])\s*(?<cur>₫|đồng|đ|vnđ|vnd)?(?![\p{L}])|" +
                    @"(?<pct>%|phần trăm(?![\p{L}]))|" +
                    @"(?<cur>₫|đồng(?![\p{L}])|đ(?![\p{L}])|vnđ(?![\p{L}])|vnd(?![\p{L}]))|" +
                    @"(?<cnt>(căn hộ|căn|sản phẩm|hợp đồng|hđ|giao dịch|khách hàng|khách|lead|đợt|phiếu|ticket|yêu cầu|lỗi|ngày|dự án|thửa|nền|lô|m2|m²|người|đơn|chứng từ|tài liệu|lượt|cơ hội)(?![\p{L}])))",
        RegexOptions.IgnoreCase)]
    private static partial Regex UnitAfter();
}
