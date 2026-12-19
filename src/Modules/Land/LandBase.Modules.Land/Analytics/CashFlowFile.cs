using System.Globalization;
using System.Text.RegularExpressions;
using LandBase.Platform.Rules.AdminUnits;

namespace LandBase.Modules.Land.Analytics;

public sealed record CashFlowFileError(int Line, string Code, string Message);

/// <summary>
/// Reads a cash-flow schedule from Excel (.xlsx, first sheet) or CSV (ADR-102): one row per amount, with a header naming the columns
/// (accents / case ignored): Kịch bản (Cơ sở / Lạc quan / Bi quan or BASE / OPTIMISTIC / PESSIMISTIC; empty = BASE), Kỳ (0, 1, 2…),
/// Loại (Thu / Chi or INFLOW / OUTFLOW), Mã hạng mục (cost code of the budget for costs), Diễn giải (optional), Số tiền (≥ 0).
/// Nothing is saved: the rows come back to the grid, the user saves them (same checks as a typed grid).
/// </summary>
public static partial class CashFlowFile
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int MaxRows = 5000;
    public static readonly string[] Header = ["Kịch bản", "Kỳ", "Loại", "Mã hạng mục", "Diễn giải", "Số tiền"];

    private static readonly Dictionary<string, string> Columns = new(StringComparer.Ordinal)
    {
        ["kichban"] = "scenario", ["scenario"] = "scenario", ["ky"] = "period", ["period"] = "period", ["periodno"] = "period", ["kythu"] = "period",
        ["loai"] = "direction", ["thuchi"] = "direction", ["direction"] = "direction", ["mahangmuc"] = "code", ["machiphi"] = "code", ["ma"] = "code",
        ["category"] = "code", ["categorycode"] = "code", ["costcode"] = "code", ["diengiai"] = "description", ["description"] = "description",
        ["sotien"] = "amount", ["amount"] = "amount", ["giatri"] = "amount",
    };

    public static (IReadOnlyList<CashFlowLineInput> Lines, IReadOnlyList<CashFlowFileError> Errors) Read(string fileName, byte[] content)
    {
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
            if (m.ContainsKey("period") && m.ContainsKey("direction") && m.ContainsKey("code") && m.ContainsKey("amount")) { map = m; header = i; }
        }
        if (map is null) return ([], [new(0, "FILE_HEADER_MISSING", "Không tìm thấy dòng tiêu đề có cột Kỳ, Loại, Mã hạng mục, Số tiền.")]);
        string? Cell(string[] row, string col) =>
            map.TryGetValue(col, out var idx) && idx < row.Length && !string.IsNullOrWhiteSpace(row[idx]) ? row[idx].Trim() : null;

        var lines = new List<CashFlowLineInput>();
        var errors = new List<CashFlowFileError>();
        for (var i = header + 1; i < table.Count; i++)
        {
            var r = table[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            if (lines.Count + errors.Count >= MaxRows) { errors.Add(new(0, "FILE_TOO_MANY_ROWS", $"Tệp có quá {MaxRows} dòng.")); break; }
            var line = i + 1;
            var scenario = Scenario(Cell(r, "scenario"));
            var direction = Direction(Cell(r, "direction"));
            int? period = int.TryParse(Cell(r, "period"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : null;
            var amount = Number(Cell(r, "amount"));
            var code = Cell(r, "code")?.ToUpperInvariant();
            if (scenario is null) errors.Add(new(line, "SCENARIO", "Kịch bản: Cơ sở, Lạc quan hoặc Bi quan."));
            else if (direction is null) errors.Add(new(line, "DIRECTION", "Loại: Thu hoặc Chi."));
            else if (period is null or < 0 or > InvestmentAnalytics.MaxPeriod) errors.Add(new(line, "PERIOD", $"Kỳ là số nguyên 0 – {InvestmentAnalytics.MaxPeriod}."));
            else if (code is null) errors.Add(new(line, "CODE", "Thiếu mã hạng mục."));
            else if (amount is null or < 0) errors.Add(new(line, "AMOUNT", "Số tiền là số không âm."));
            else lines.Add(new CashFlowLineInput(scenario, (short)period.Value, direction, code, Cell(r, "description"), amount));
        }
        if (lines.Count == 0 && errors.Count == 0) errors.Add(new(0, "FILE_EMPTY", "Tệp không có dòng dữ liệu."));
        return (lines, errors);
    }

    private static string? Scenario(string? s) => AdminUnitFile.Fold(s) switch
    {
        "" or "base" or "coso" or "cosotb" => "BASE",
        "optimistic" or "lacquan" => "OPTIMISTIC",
        "pessimistic" or "biquan" => "PESSIMISTIC",
        _ => null,
    };

    private static string? Direction(string? s) => AdminUnitFile.Fold(s) switch
    {
        "thu" or "inflow" or "in" or "dongtienvao" => "INFLOW",
        "chi" or "outflow" or "out" or "dongtienra" => "OUTFLOW",
        _ => null,
    };

    /// <summary>Invariant numbers (Excel cells) or Vietnamese formatted text ("1.200.000.000", "2,5").</summary>
    public static decimal? Number(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Replace(" ", "").Replace("\u00A0", "").Replace("₫", "").Replace("đ", "");
        if (VnThousands().IsMatch(t)) t = t.Replace(".", "").Replace(',', '.');
        else if (t.Contains(',') && !t.Contains('.')) t = t.Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    [GeneratedRegex(@"^-?\d{1,3}(\.\d{3})+(,\d+)?$")]
    private static partial Regex VnThousands();
}
