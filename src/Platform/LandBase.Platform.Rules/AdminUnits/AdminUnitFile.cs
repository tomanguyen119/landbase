using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Rules.AdminUnits;

/// <summary>One data line of an uploaded file, as read (nothing validated yet). <see cref="Line"/> is the 1-based line / sheet row.</summary>
public sealed record AdminUnitFileRow(int Line, string? Code, string? Name, string? Type, string? ParentCode, string? ParentName);

/// <summary>A problem found in the file (<see cref="Line"/> 0 = the whole file).</summary>
public sealed record AdminUnitImportError(int Line, string Code, string Message);

/// <summary>A unit as it will be stored.</summary>
public sealed record AdminUnitImportUnit(int Line, string Level, string Code, string Name, string FullName, string UnitType, string? ParentCode);

/// <summary>A unit version in force before the import (the open versions of core.AdminUnit).</summary>
public sealed record AdminUnitCurrent(string Level, string Code, string Name, string FullName, string UnitType, string? ParentCode);

/// <summary>The change of one unit: ADDED, CHANGED, CLOSED (in force but absent from the file) or UNCHANGED.</summary>
public sealed record AdminUnitChange(AdminUnitImportUnit Unit, string Kind, AdminUnitCurrent? Previous);

public sealed record AdminUnitImportPlan(IReadOnlyList<AdminUnitImportError> Errors, IReadOnlyList<AdminUnitChange> Changes, int TotalRows,
    int ProvinceCount, int CommuneCount)
{
    public int Count(string kind) => Changes.Count(c => c.Kind == kind);
}

/// <summary>
/// Reads the official list of administrative units (ADR-093) from CSV (UTF-8, comma / semicolon / tab) or XLSX (first sheet), with a header row.
/// Columns are recognised by name, accents and case ignored: code (Mã), name (Tên – full name such as "Phường Ba Đình" or short name), level /
/// type (Cấp / Loại: Tỉnh, Thành phố [trực thuộc] trung ương, Xã, Phường, Đặc khu – or the codes TINH, …), province code of a commune (Mã tỉnh /
/// Mã TP) and optionally the province name (Tỉnh / Thành phố) – a file listing only communes gets its provinces from those two columns.
/// The export of the screen uses exactly these columns, so an exported list can be corrected and imported again.
/// </summary>
public static class AdminUnitFile
{
    public const int MaxRows = 20_000;
    public const long MaxBytes = 10 * 1024 * 1024;
    public static readonly string[] ExportHeader = ["Mã", "Tên", "Cấp", "Mã tỉnh", "Tỉnh / Thành phố"];

    private static readonly Dictionary<string, string> Columns = new(StringComparer.Ordinal)
    {
        ["ma"] = "code", ["code"] = "code", ["madonvi"] = "code", ["madvhc"] = "code", ["maso"] = "code", ["unitcode"] = "code",
        ["ten"] = "name", ["name"] = "name", ["tendonvi"] = "name", ["tendvhc"] = "name", ["fullname"] = "name", ["tendaydu"] = "name",
        ["cap"] = "type", ["loai"] = "type", ["type"] = "type", ["unittype"] = "type", ["loaidonvi"] = "type", ["capdonvi"] = "type",
        ["matinh"] = "parent", ["matp"] = "parent", ["matinhthanhpho"] = "parent", ["parentcode"] = "parent", ["provincecode"] = "parent",
        ["macaptren"] = "parent",
        ["tinhthanhpho"] = "parentName", ["tentinh"] = "parentName", ["tentinhthanhpho"] = "parentName", ["provincename"] = "parentName",
        ["tinh"] = "parentName",
    };

    private static readonly (string Key, string Type)[] TypeWords =
    [
        ("thanhphotructhuoctrunguong", "THANH_PHO_TRUNG_UONG"), ("thanhphotrunguong", "THANH_PHO_TRUNG_UONG"), ("thanhpho", "THANH_PHO_TRUNG_UONG"),
        ("dackhutaihaidao", "DAC_KHU"), ("dackhu", "DAC_KHU"), ("tinh", "TINH"), ("phuong", "PHUONG"), ("xa", "XA"),
    ];

    public static readonly IReadOnlyDictionary<string, string> Prefix = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["TINH"] = "Tỉnh ", ["THANH_PHO_TRUNG_UONG"] = "Thành phố ", ["XA"] = "Xã ", ["PHUONG"] = "Phường ", ["DAC_KHU"] = "Đặc khu ",
    };

    public static string LevelOf(string unitType) => unitType is "TINH" or "THANH_PHO_TRUNG_UONG" ? AdminUnitLevels.Province : AdminUnitLevels.Commune;

    /// <summary>Lower case, no accents (đ → d), letters and digits only.</summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = char.ToLowerInvariant(ch);
            if (c == 'đ') c = 'd';
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Unit type from a level text or a code (null when not recognised).</summary>
    public static string? TypeOf(string? text)
    {
        var f = Fold(text);
        if (f.Length == 0) return null;
        foreach (var (key, type) in TypeWords) if (f == key) return type;
        return null;
    }

    /// <summary>The type whose prefix starts the name ("Phường Ba Đình" → PHUONG), provinces first for "Thành phố".</summary>
    public static string? TypeFromName(string name, bool province)
    {
        foreach (var (type, prefix) in Prefix)
            if (LevelOf(type) == (province ? AdminUnitLevels.Province : AdminUnitLevels.Commune)
                && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return type;
        return null;
    }

    // ------------------------------------------------------------------ reading

    /// <summary>Reads the file by extension (.csv / .txt / .xlsx). Header problems are returned as errors (line 0), never thrown.</summary>
    public static (IReadOnlyList<AdminUnitFileRow> Rows, IReadOnlyList<AdminUnitImportError> Errors) Read(string fileName, byte[] content)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        List<string[]> table;
        try
        {
            table = ext switch
            {
                ".csv" or ".txt" => ReadCsv(content),
                ".xlsx" => ReadXlsx(content),
                _ => throw new UnsupportedFileException("Chỉ nhận tệp .csv hoặc .xlsx."),
            };
        }
        catch (UnsupportedFileException e)
        {
            return ([], [new AdminUnitImportError(0, "FILE_UNREADABLE", e.Message)]);
        }
        catch (Exception e) when (e is not OutOfMemoryException)   // an uploaded file may be anything: never let it escape as a 500
        {
            return ([], [new AdminUnitImportError(0, "FILE_UNREADABLE", e is DecoderFallbackException
                ? "Tệp CSV phải mã hoá UTF-8." : "Không đọc được tệp (hỏng hoặc sai định dạng).")]);
        }
        return FromTable(table);
    }

    public static (IReadOnlyList<AdminUnitFileRow> Rows, IReadOnlyList<AdminUnitImportError> Errors) FromTable(IReadOnlyList<string[]> table)
    {
        var headerIndex = -1;
        Dictionary<string, int>? map = null;
        // The header is the first line naming at least a code and a name column (an official export may start with title lines).
        for (var i = 0; i < Math.Min(table.Count, 20) && map is null; i++)
        {
            var m = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var c = 0; c < table[i].Length; c++)
                if (Columns.TryGetValue(Fold(table[i][c]), out var col) && !m.ContainsKey(col)) m[col] = c;
            if (m.ContainsKey("code") && m.ContainsKey("name")) { map = m; headerIndex = i; }
        }
        if (map is null)
            return ([], [new AdminUnitImportError(0, "FILE_HEADER_MISSING", "Không tìm thấy dòng tiêu đề có cột Mã và Tên.")]);
        string? Cell(string[] row, string col) =>
            map.TryGetValue(col, out var idx) && idx < row.Length && !string.IsNullOrWhiteSpace(row[idx]) ? row[idx].Trim() : null;
        var rows = new List<AdminUnitFileRow>();
        for (var i = headerIndex + 1; i < table.Count; i++)
        {
            var r = table[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            rows.Add(new AdminUnitFileRow(i + 1, Cell(r, "code"), Cell(r, "name"), Cell(r, "type"), Cell(r, "parent"), Cell(r, "parentName")));
            if (rows.Count > MaxRows)
                return ([], [new AdminUnitImportError(0, "FILE_TOO_MANY_ROWS", $"Tệp có quá {MaxRows} dòng.")]);
        }
        if (rows.Count == 0) return ([], [new AdminUnitImportError(0, "FILE_EMPTY", "Tệp không có dòng dữ liệu.")]);
        return (rows, []);
    }

    public static List<string[]> ReadCsv(byte[] content)
    {
        var text = new UTF8Encoding(false, true).GetString(content);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        // The delimiter that occurs most on a line among the first lines (title lines above the header have none).
        var head = text.Split('\n', 21).Take(20).ToList();
        var delimiter = new[] { ',', ';', '\t' }.OrderByDescending(d => head.Max(l => l.Count(ch => ch == d))).First();
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == delimiter) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add([.. row]); row.Clear();
            }
            else cell.Append(c);
        }
        if (quoted) throw new FormatException("Tệp CSV có dấu ngoặc kép chưa đóng.");
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add([.. row]); }
        return rows;
    }

    public static List<string[]> ReadXlsx(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        using var doc = SpreadsheetDocument.Open(stream, false);
        var wb = doc.WorkbookPart ?? throw new FormatException("Tệp Excel không có bảng tính.");
        var sheet = wb.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault() ?? throw new FormatException("Tệp Excel không có trang tính.");
        var part = (WorksheetPart)wb.GetPartById(sheet.Id!.Value!);
        var shared = wb.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(s => s.InnerText).ToList() ?? [];
        var rows = new List<string[]>();
        foreach (var r in part.Worksheet.Descendants<Row>())
        {
            var rowIndex = (int)(r.RowIndex?.Value ?? (uint)(rows.Count + 1));
            while (rows.Count < rowIndex - 1) rows.Add([]);
            var cells = new List<string>();
            foreach (var c in r.Elements<Cell>())
            {
                var col = ColumnIndex(c.CellReference?.Value) ?? cells.Count;
                while (cells.Count < col) cells.Add("");
                var raw = c.CellValue?.InnerText ?? c.InnerText;
                var value = c.DataType?.Value == CellValues.SharedString && int.TryParse(raw, out var si) && si < shared.Count ? shared[si]
                    : c.DataType?.Value == CellValues.InlineString ? c.InlineString?.InnerText ?? "" : raw ?? "";
                cells.Add(value);
            }
            rows.Add([.. cells]);
            if (rows.Count > MaxRows + 25) break;
        }
        return rows;
    }

    private static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var n = 0;
        foreach (var ch in reference)
        {
            if (!char.IsLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return n == 0 ? null : n - 1;
    }

    // ------------------------------------------------------------------ validation and change plan

    /// <summary>
    /// Validates the rows and compares them with the units in force: codes digits only (zeros lost by a spreadsheet are restored: 2 digits for a
    /// province, 5 for a commune), unique per level, a known type, every commune's province in the file, the number of provinces (and of
    /// communes when given) equal to what the decision states. Units in force that the file no longer lists are CLOSED.
    /// </summary>
    public static AdminUnitImportPlan Plan(IReadOnlyList<AdminUnitFileRow> rows, int expectedProvinces, int? expectedCommunes,
        IReadOnlyCollection<AdminUnitCurrent> current)
    {
        var errors = new List<AdminUnitImportError>();
        var units = new List<AdminUnitImportUnit>();
        var derived = new Dictionary<string, AdminUnitImportUnit>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var name = Clean(r.Name);
            if (name is null) { errors.Add(new(r.Line, "ROW_NAME_REQUIRED", "Thiếu tên đơn vị.")); continue; }
            var parentRaw = Digits(r.ParentCode);
            var type = TypeOf(r.Type) ?? (r.Type is null ? TypeFromName(name, province: parentRaw is null) : null);
            if (type is null) { errors.Add(new(r.Line, "ROW_TYPE_INVALID", $"Cấp / loại đơn vị '{r.Type}' không hợp lệ (Tỉnh, Thành phố trung ương, Xã, Phường, Đặc khu).")); continue; }
            var level = LevelOf(type);
            var code = Pad(Digits(r.Code), level);
            if (code is null) { errors.Add(new(r.Line, "ROW_CODE_INVALID", $"Mã '{r.Code}' phải gồm chữ số (tối đa 10).")); continue; }
            var parent = Pad(parentRaw, AdminUnitLevels.Province);
            if (level == AdminUnitLevels.Province)
            {
                if (parent is not null && parent != code) { errors.Add(new(r.Line, "ROW_PARENT_FOR_PROVINCE", "Đơn vị cấp tỉnh không có mã tỉnh cấp trên.")); continue; }
                parent = null;
            }
            else if (parent is null) { errors.Add(new(r.Line, "ROW_PARENT_REQUIRED", $"Xã / phường {code} thiếu mã tỉnh.")); continue; }
            var (shortName, fullName) = Names(name, type);
            units.Add(new AdminUnitImportUnit(r.Line, level, code, shortName, fullName, type, parent));
            // A list of communes only: the province comes from the province columns of the row.
            if (level == AdminUnitLevels.Commune && Clean(r.ParentName) is { } pn && !derived.ContainsKey(parent!))
            {
                var ptype = TypeFromName(pn, province: true);
                if (ptype is not null)
                {
                    var (ps, pf) = Names(pn, ptype);
                    derived[parent!] = new AdminUnitImportUnit(r.Line, AdminUnitLevels.Province, parent!, ps, pf, ptype, null);
                }
            }
        }
        foreach (var g in units.GroupBy(u => (u.Level, u.Code)).Where(g => g.Count() > 1))
            errors.Add(new(g.Skip(1).First().Line, "DUPLICATE_CODE", $"Mã {g.Key.Code} lặp lại (dòng {string.Join(", ", g.Select(x => x.Line))})."));
        var provinces = units.Where(u => u.Level == AdminUnitLevels.Province).Select(u => u.Code).ToHashSet(StringComparer.Ordinal);
        foreach (var d in derived.Values.Where(d => !provinces.Contains(d.Code)).OrderBy(d => d.Code, StringComparer.Ordinal))
        {
            units.Add(d with { Line = 0 });
            provinces.Add(d.Code);
        }
        foreach (var u in units.Where(u => u.Level == AdminUnitLevels.Commune && !provinces.Contains(u.ParentCode!)))
            errors.Add(new(u.Line, "PARENT_NOT_FOUND", $"Xã / phường {u.Code}: tỉnh {u.ParentCode} không có trong tệp."));
        var pc = units.Where(u => u.Level == AdminUnitLevels.Province).Select(u => u.Code).Distinct().Count();
        var cc = units.Where(u => u.Level == AdminUnitLevels.Commune).Select(u => u.Code).Distinct().Count();
        if (pc != expectedProvinces)
            errors.Add(new(0, "PROVINCE_COUNT_MISMATCH", $"Tệp có {pc} đơn vị cấp tỉnh, quyết định ghi {expectedProvinces}."));
        if (expectedCommunes is { } ec && cc != ec)
            errors.Add(new(0, "COMMUNE_COUNT_MISMATCH", $"Tệp có {cc} đơn vị cấp xã, quyết định ghi {ec}."));

        var changes = new List<AdminUnitChange>();
        var now = current.GroupBy(c => (c.Level, c.Code)).ToDictionary(g => g.Key, g => g.First());
        var seen = new HashSet<(string, string)>();
        foreach (var u in units)
        {
            if (!seen.Add((u.Level, u.Code))) continue;
            if (!now.TryGetValue((u.Level, u.Code), out var prev)) changes.Add(new(u, "ADDED", null));
            else if (prev.FullName != u.FullName || prev.UnitType != u.UnitType || prev.ParentCode != u.ParentCode) changes.Add(new(u, "CHANGED", prev));
            else changes.Add(new(u, "UNCHANGED", prev));
        }
        foreach (var c in current.Where(c => !seen.Contains((c.Level, c.Code))))
            changes.Add(new(new AdminUnitImportUnit(0, c.Level, c.Code, c.Name, c.FullName, c.UnitType, c.ParentCode), "CLOSED", c));
        return new AdminUnitImportPlan(errors.OrderBy(e => e.Line).ToList(), changes, rows.Count, pc, cc);
    }

    /// <summary>(short name, full name): "Phường Ba Đình" with type PHUONG → ("Ba Đình", "Phường Ba Đình"); "Ba Đình" → the same.</summary>
    public static (string Name, string FullName) Names(string name, string type)
    {
        var prefix = Prefix[type];
        foreach (var p in type == "THANH_PHO_TRUNG_UONG" ? new[] { "Thành phố trực thuộc trung ương ", prefix } : [prefix])
            if (name.Length > p.Length && name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            {
                var s = name[p.Length..].Trim();
                return (s, prefix + s);
            }
        return (name, prefix + name);
    }

    private static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Normalize(NormalizationForm.FormC);
        return t.Length > 150 ? t[..150] : t;
    }

    private static string? Digits(string? s)
    {
        var t = s?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (t.EndsWith(".0", StringComparison.Ordinal)) t = t[..^2];   // numbers read from a spreadsheet
        return t.Length <= 10 && t.All(char.IsAsciiDigit) ? t : "!";
    }

    private static string? Pad(string? digits, string level) =>
        digits is null or "!" ? null : digits.PadLeft(level == AdminUnitLevels.Province ? 2 : 5, '0');

    /// <summary>CSV of the units (same columns as the import), UTF-8 with BOM so spreadsheets show the accents.</summary>
    public static byte[] ToCsv(IEnumerable<AdminUnitView> units, IReadOnlyDictionary<string, AdminUnitView> provinces)
    {
        static string Q(string? s) => s is null ? "" : s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        var sb = new StringBuilder();
        sb.Append(string.Join(',', ExportHeader)).Append("\r\n");
        foreach (var u in units)
        {
            var pName = u.ParentCode is { } pc && provinces.TryGetValue(pc, out var p) ? p.FullName : null;
            sb.Append(Q(u.Code)).Append(',').Append(Q(u.FullName)).Append(',').Append(Q(TypeLabel(u.UnitType))).Append(',')
              .Append(Q(u.ParentCode)).Append(',').Append(Q(pName)).Append("\r\n");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private sealed class UnsupportedFileException(string message) : Exception(message);

    public static string TypeLabel(string type) => type switch
    {
        "TINH" => "Tỉnh", "THANH_PHO_TRUNG_UONG" => "Thành phố trung ương", "XA" => "Xã", "PHUONG" => "Phường", "DAC_KHU" => "Đặc khu", _ => type,
    };
}
