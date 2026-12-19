using System.Globalization;
using System.Text.RegularExpressions;
using LandBase.Platform.Rules.AdminUnits;

namespace LandBase.Modules.Reporting.Targets;

/// <summary>Calendar periods of a target plan (ADR-102): month "2027-03", quarter "2027-Q1", year "2027" – first and last day.</summary>
public static partial class TargetPeriods
{
    public static (DateOnly Start, DateOnly End)? Parse(string periodType, string? text)
    {
        var t = (text ?? "").Trim().ToUpperInvariant();
        switch (periodType)
        {
            case "MONTH":
                var m = MonthRx().Match(t);
                if (m.Success && int.Parse(m.Groups[2].Value) is var mo and >= 1 and <= 12 && Year(m.Groups[1].Value) is { } y)
                    return (new DateOnly(y, mo, 1), new DateOnly(y, mo, 1).AddMonths(1).AddDays(-1));
                // An Excel cell holding a date (serial number) or dd/MM/yyyy: the month that contains it.
                if (AsDate(t) is { } d) return (new DateOnly(d.Year, d.Month, 1), new DateOnly(d.Year, d.Month, 1).AddMonths(1).AddDays(-1));
                return null;
            case "QUARTER":
                var q = QuarterRx().Match(t);
                if (!q.Success || Year(q.Groups[1].Value) is not { } qy) return null;
                var qs = new DateOnly(qy, (int.Parse(q.Groups[2].Value) - 1) * 3 + 1, 1);
                return (qs, qs.AddMonths(3).AddDays(-1));
            case "YEAR":
                return YearRx().IsMatch(t) && Year(t) is { } yy ? (new DateOnly(yy, 1, 1), new DateOnly(yy, 12, 31)) : null;
            default:
                return null;
        }
    }

    public static string Label(string periodType, DateOnly start) => periodType switch
    {
        "MONTH" => start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        "QUARTER" => $"{start.Year}-Q{(start.Month - 1) / 3 + 1}",
        _ => start.Year.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The calendar periods of a type that intersect [from, to].</summary>
    public static IReadOnlyList<(DateOnly Start, DateOnly End)> Between(string periodType, DateOnly from, DateOnly to)
    {
        var list = new List<(DateOnly, DateOnly)>();
        var start = periodType switch
        {
            "MONTH" => new DateOnly(from.Year, from.Month, 1),
            "QUARTER" => new DateOnly(from.Year, (from.Month - 1) / 3 * 3 + 1, 1),
            _ => new DateOnly(from.Year, 1, 1),
        };
        var months = periodType switch { "MONTH" => 1, "QUARTER" => 3, _ => 12 };
        while (start <= to && list.Count < 400)
        {
            list.Add((start, start.AddMonths(months).AddDays(-1)));
            start = start.AddMonths(months);
        }
        return list;
    }

    private static int? Year(string s) => int.TryParse(s, out var y) && y is >= 2000 and <= 2100 ? y : null;

    private static DateOnly? AsDate(string t)
    {
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 36000 and < 80000)
            return DateOnly.FromDateTime(DateTime.FromOADate(serial));
        return DateOnly.TryParseExact(t, ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    [GeneratedRegex(@"^(\d{4})[-/.](\d{1,2})$")] private static partial Regex MonthRx();
    [GeneratedRegex(@"^(\d{4})\s*-?\s*Q([1-4])$")] private static partial Regex QuarterRx();
    [GeneratedRegex(@"^\d{4}$")] private static partial Regex YearRx();
}

/// <summary>
/// Reads target lines from Excel (.xlsx, first sheet) or CSV: header row with Mã chỉ số, Kỳ, Giá trị (chỉ tiêu), optional Mã dự án, Phòng ban (ID),
/// Đại lý (ID). Nothing is stored; rows go back to the plan grid.
/// </summary>
public static class TargetFile
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public static readonly string[] Header = ["Mã chỉ số", "Kỳ", "Giá trị", "Mã dự án", "Phòng ban (ID)", "Đại lý (ID)"];

    private static readonly Dictionary<string, string> Columns = new(StringComparer.Ordinal)
    {
        ["machiso"] = "metric", ["metric"] = "metric", ["metriccode"] = "metric", ["chiso"] = "metric",
        ["ky"] = "period", ["period"] = "period", ["kykehoach"] = "period",
        ["giatri"] = "value", ["chitieu"] = "value", ["value"] = "value", ["targetvalue"] = "value", ["giatrichitieu"] = "value",
        ["maduan"] = "project", ["duan"] = "project", ["projectcode"] = "project",
        ["phongban"] = "department", ["phongbanid"] = "department", ["departmentid"] = "department",
        ["daily"] = "agency", ["dailyid"] = "agency", ["agencypartnerid"] = "agency",
    };

    public static (IReadOnlyList<(int Line, TargetLineInput Input)> Lines, IReadOnlyList<TargetImportError> Errors) Read(string fileName, byte[] content,
        string periodType)
    {
        if (content.Length > MaxBytes) return ([], [new(0, "FILE_TOO_LARGE", "Tệp vượt quá 5 MB.")]);
        List<string[]> table;
        try
        {
            table = Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".csv" or ".txt" => AdminUnitFile.ReadCsv(content),
                ".xlsx" => AdminUnitFile.ReadXlsx(content),
                _ => throw new NotSupportedException(),
            };
        }
        catch (NotSupportedException) { return ([], [new(0, "FILE_UNSUPPORTED", "Chỉ nhận tệp .xlsx hoặc .csv.")]); }
        catch (Exception e) when (e is not OutOfMemoryException) { return ([], [new(0, "FILE_UNREADABLE", "Không đọc được tệp (hỏng hoặc sai định dạng).")]); }

        Dictionary<string, int>? map = null;
        var header = -1;
        for (var i = 0; i < Math.Min(table.Count, 20) && map is null; i++)
        {
            var m = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var c = 0; c < table[i].Length; c++)
                if (Columns.TryGetValue(AdminUnitFile.Fold(table[i][c]), out var col) && !m.ContainsKey(col)) m[col] = c;
            if (m.ContainsKey("metric") && m.ContainsKey("period") && m.ContainsKey("value")) { map = m; header = i; }
        }
        if (map is null) return ([], [new(0, "FILE_HEADER_MISSING", "Không tìm thấy dòng tiêu đề có cột Mã chỉ số, Kỳ, Giá trị.")]);
        string? Cell(string[] row, string col) =>
            map.TryGetValue(col, out var idx) && idx < row.Length && !string.IsNullOrWhiteSpace(row[idx]) ? row[idx].Trim() : null;

        var lines = new List<(int, TargetLineInput)>();
        var errors = new List<TargetImportError>();
        for (var i = header + 1; i < table.Count; i++)
        {
            var r = table[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            if (lines.Count + errors.Count >= TargetService.MaxLines) { errors.Add(new(0, "FILE_TOO_MANY_ROWS", $"Tệp có quá {TargetService.MaxLines} dòng.")); break; }
            var line = i + 1;
            var metric = Cell(r, "metric")?.ToUpperInvariant();
            var period = TargetPeriods.Parse(periodType, Cell(r, "period"));
            var value = Number(Cell(r, "value"));
            long? dept = long.TryParse(Cell(r, "department"), out var d) ? d : null;
            long? agency = long.TryParse(Cell(r, "agency"), out var a) ? a : null;
            if (metric is null || !TargetService.Targetable.ContainsKey(metric)) errors.Add(new(line, "METRIC", $"Mã chỉ số không đặt chỉ tiêu được: {metric}."));
            else if (period is null) errors.Add(new(line, "PERIOD", "Kỳ không đúng loại kỳ của kế hoạch."));
            else if (value is null or < 0) errors.Add(new(line, "VALUE", "Giá trị là số không âm."));
            else lines.Add((line, new TargetLineInput(metric, null, dept, agency, TargetPeriods.Label(periodType, period.Value.Start), value,
                Cell(r, "project")?.ToUpperInvariant())));
        }
        if (lines.Count == 0 && errors.Count == 0) errors.Add(new(0, "FILE_EMPTY", "Tệp không có dòng dữ liệu."));
        return (lines, errors);
    }

    /// <summary>Invariant numbers (Excel) or Vietnamese formatted text ("1.200.000.000", "2,5").</summary>
    public static decimal? Number(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Replace(" ", "").Replace("\u00A0", "").Replace("₫", "").Replace("đ", "");
        if (Regex.IsMatch(t, @"^-?\d{1,3}(\.\d{3})+(,\d+)?$")) t = t.Replace(".", "").Replace(',', '.');
        else if (t.Contains(',') && !t.Contains('.')) t = t.Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
