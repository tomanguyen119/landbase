using System.Globalization;
using System.Text;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Rules.AdminUnits;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

public sealed record PropertyImportRow(int Line, string? PropertyCode, string? SubdivisionCode, string? TypeCode, string? FloorNo, string? UnitNo,
    decimal? NetAreaM2, decimal? GrossAreaM2, decimal? LandAreaM2, string? PriceAreaBasis, IReadOnlyList<string> Errors);

/// <summary>Result of an import check (nothing stored) or of a commit (<see cref="CreatedIds"/> filled, all rows created).</summary>
public sealed record PropertyImportResult(long ProjectId, int TotalRows, int ValidRows, int ErrorRows, IReadOnlyList<string> FileErrors,
    IReadOnlyList<PropertyImportRow> Rows, IReadOnlyList<long> CreatedIds);

/// <summary>
/// ADR-103: bulk creation of properties of one project from Excel (.xlsx, first sheet) or CSV (prop.property.import, 06 §3.7).
/// Two calls with the same file: <c>preview</c> checks every row exactly as a single create would (subdivision and type by code, areas, price
/// basis, direction, land-use term, code unique in the project and in the file) and stores nothing; <c>commit</c> checks again and creates every
/// row in one transaction – all or nothing. Only new properties: an existing code is an error (updates go through the property screen).
/// Statuses start at their initial values (the database trigger enforces it); price, release and phase are not imported.
/// </summary>
public sealed partial class PropertyService
{
    public const int ImportMaxRows = 2000;
    public const long ImportMaxBytes = 5 * 1024 * 1024;

    /// <summary>Template header (Vietnamese, the order of the template file).</summary>
    public static readonly string[] ImportHeader =
    [
        "Mã sản phẩm", "Mã phân khu", "Mã loại sản phẩm", "Tầng", "Số căn", "Hướng", "View", "Phòng ngủ", "Phòng tắm", "Diện tích thông thủy",
        "Diện tích tim tường", "Diện tích đất", "Diện tích xây dựng", "Diện tích sàn", "Cơ sở tính giá", "Thời hạn sử dụng đất", "Ngày hết hạn sử dụng đất",
        "Người nước ngoài được mua",
    ];

    private static readonly Dictionary<string, string> ImportColumns = new(StringComparer.Ordinal)
    {
        ["masanpham"] = "code", ["masp"] = "code", ["macan"] = "code", ["propertycode"] = "code",
        ["maphankhu"] = "subdivision", ["phankhu"] = "subdivision", ["subdivisioncode"] = "subdivision",
        ["maloaisanpham"] = "type", ["maloai"] = "type", ["loaisanpham"] = "type", ["typecode"] = "type", ["propertytypecode"] = "type",
        ["tang"] = "floor", ["floorno"] = "floor", ["socan"] = "unit", ["unitno"] = "unit",
        ["huong"] = "direction", ["direction"] = "direction", ["view"] = "view", ["viewdescription"] = "view", ["tamnhin"] = "view",
        ["phongngu"] = "bedrooms", ["sophongngu"] = "bedrooms", ["bedrooms"] = "bedrooms",
        ["phongtam"] = "bathrooms", ["sophongtam"] = "bathrooms", ["bathrooms"] = "bathrooms",
        ["dientichthongthuy"] = "net", ["netaream2"] = "net", ["netarea"] = "net",
        ["dientichtimtuong"] = "gross", ["grossaream2"] = "gross", ["grossarea"] = "gross",
        ["dientichdat"] = "land", ["landaream2"] = "land", ["landarea"] = "land",
        ["dientichxaydung"] = "construction", ["constructionaream2"] = "construction", ["constructionarea"] = "construction",
        ["dientichsan"] = "floorArea", ["flooraream2"] = "floorArea", ["floorarea"] = "floorArea",
        ["cosotinhgia"] = "basis", ["priceareabasis"] = "basis",
        ["thoihansudungdat"] = "term", ["landuseterm"] = "term",
        ["ngayhethansudungdat"] = "expiry", ["ngayhethan"] = "expiry", ["landuseexpiry"] = "expiry",
        ["nguoinuocngoaiduocmua"] = "foreign", ["foreignbuyereligible"] = "foreign",
    };

    /// <summary>The template as CSV (UTF-8 with BOM so Excel shows Vietnamese).</summary>
    public byte[] ImportTemplate()
    {
        permissions.Ensure(PropertyPermissions.Import);
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', ImportHeader.Select(h => $"\"{h}\"")));
        sb.AppendLine("A-01.01,PK-A,APT-2PN,01,01,SE,Hồ bơi,2,2,68.5,72.1,,,,NET,LONG_TERM,,Có");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public async Task<PropertyImportResult> PreviewImportAsync(long projectId, string fileName, byte[] content, CancellationToken ct = default) =>
        (await CheckImportAsync(projectId, fileName, content, ct)).Result;

    public async Task<PropertyImportResult> CommitImportAsync(long projectId, string fileName, byte[] content, CancellationToken ct = default)
    {
        var (result, valid, legalEntityId) = await CheckImportAsync(projectId, fileName, content, ct);
        if (result.FileErrors.Count > 0 || result.ErrorRows > 0 || valid.Count == 0)
            throw new BusinessRuleException("PROP_IMPORT_HAS_ERRORS", "Tệp còn dòng lỗi: kiểm tra lại, sửa tệp rồi nhập lại (không dòng nào được tạo).");
        var ids = await Db.InTransactionAsync(async () =>
        {
            var list = new List<long>(valid.Count);
            foreach (var (r, v, code) in valid) list.Add(await InsertAsync(legalEntityId, r, v, code, "IMPORT", ct));
            return list;
        }, ct: ct);
        return result with { CreatedIds = ids };
    }

    private async Task<(PropertyImportResult Result, List<(PropertyRequest R, Validated V, string Code)> Valid, long LegalEntityId)> CheckImportAsync(
        long projectId, string fileName, byte[] content, CancellationToken ct)
    {
        permissions.Ensure(PropertyPermissions.Import);
        if (!(await access.ForPermissionAsync(PropertyPermissions.Import, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        var project = await projects.GetProjectAsync(projectId, ct) ?? throw new NotFoundException("Dự án", projectId);
        var valid = new List<(PropertyRequest, Validated, string)>();
        PropertyImportResult Fail(string message) => new(projectId, 0, 0, 0, [message], [], []);

        if (content.Length > ImportMaxBytes) return (Fail("Tệp vượt quá 5 MB."), valid, project.LegalEntityId);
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
        catch (NotSupportedException) { return (Fail("Chỉ nhận tệp .xlsx hoặc .csv."), valid, project.LegalEntityId); }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Fail("Không đọc được tệp (hỏng hoặc sai định dạng)."), valid, project.LegalEntityId); }

        Dictionary<string, int>? map = null;
        var header = -1;
        for (var i = 0; i < Math.Min(table.Count, 20) && map is null; i++)
        {
            var m = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var c = 0; c < table[i].Length; c++)
                if (ImportColumns.TryGetValue(AdminUnitFile.Fold(table[i][c]), out var col) && !m.ContainsKey(col)) m[col] = c;
            if (m.ContainsKey("code") && m.ContainsKey("subdivision") && m.ContainsKey("type")) { map = m; header = i; }
        }
        if (map is null) return (Fail("Không tìm thấy dòng tiêu đề có cột Mã sản phẩm, Mã phân khu, Mã loại sản phẩm."), valid, project.LegalEntityId);
        string? Cell(string[] row, string col) =>
            map.TryGetValue(col, out var idx) && idx < row.Length && !string.IsNullOrWhiteSpace(row[idx]) ? row[idx].Trim() : null;

        var dataRows = Enumerable.Range(header + 1, table.Count - header - 1).Where(i => !table[i].All(string.IsNullOrWhiteSpace)).ToList();
        if (dataRows.Count == 0) return (Fail("Tệp không có dòng dữ liệu."), valid, project.LegalEntityId);
        if (dataRows.Count > ImportMaxRows) return (Fail($"Tệp có quá {ImportMaxRows} dòng."), valid, project.LegalEntityId);

        var subdivisions = (await projects.ListSubdivisionsAsync(projectId, ct))
            .ToDictionary(s => s.SubdivisionCode, s => s.Id, StringComparer.OrdinalIgnoreCase);
        var types = (await QueryAsync<(long Id, string TypeCode)>("SELECT Id, TypeCode FROM prop.PropertyType WHERE IsDeleted = 0 AND Status = 'ACTIVE';"))
            .ToDictionary(t => t.TypeCode, t => t.Id, StringComparer.OrdinalIgnoreCase);
        var codes = dataRows.Select(i => Cell(table[i], "code")?.ToUpperInvariant()).Where(c => c is not null).Distinct().ToList();
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in codes.Chunk(1000))
            existing.UnionWith(await QueryAsync<string>(
                "SELECT PropertyCode FROM prop.Property WHERE ProjectId = @projectId AND IsDeleted = 0 AND PropertyCode IN @chunk;", new { projectId, chunk }));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<PropertyImportRow>();
        foreach (var i in dataRows)
        {
            var row = table[i];
            var errors = new List<string>();
            var code = Cell(row, "code");
            var sub = Cell(row, "subdivision");
            var type = Cell(row, "type");
            decimal? Area(string col, string label)
            {
                var raw = Cell(row, col);
                if (raw is null) return null;
                var v = Number(raw);
                if (v is null) errors.Add($"{label}: không phải số.");
                return v;
            }
            short? Count(string col, string label)
            {
                var raw = Cell(row, col);
                if (raw is null) return null;
                if (short.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
                errors.Add($"{label}: phải là số nguyên.");
                return null;
            }
            var net = Area("net", "Diện tích thông thủy");
            var gross = Area("gross", "Diện tích tim tường");
            var land = Area("land", "Diện tích đất");
            var construction = Area("construction", "Diện tích xây dựng");
            var floorArea = Area("floorArea", "Diện tích sàn");
            var bedrooms = Count("bedrooms", "Phòng ngủ");
            var bathrooms = Count("bathrooms", "Phòng tắm");
            var term = Cell(row, "term") switch
            {
                null => null,
                var t when AdminUnitFile.Fold(t) is "laudai" or "longterm" => "LONG_TERM",
                var t when AdminUnitFile.Fold(t) is "cothoihan" or "fixedterm" => "FIXED_TERM",
                var t => t,
            };
            DateOnly? expiry = null;
            if (Cell(row, "expiry") is { } ex)
            {
                expiry = DateValue(ex);
                if (expiry is null) errors.Add("Ngày hết hạn sử dụng đất: dạng dd/MM/yyyy.");
            }
            bool? foreign = Cell(row, "foreign") is { } fv ? AdminUnitFile.Fold(fv) switch
            {
                "co" or "yes" or "true" or "1" or "x" => true,
                "khong" or "no" or "false" or "0" => false,
                _ => null,
            } : null;
            if (Cell(row, "foreign") is not null && foreign is null) errors.Add("Người nước ngoài được mua: Có hoặc Không.");

            long subId = 0, typeId = 0;
            if (code is null) errors.Add("Thiếu mã sản phẩm.");
            if (sub is null) errors.Add("Thiếu mã phân khu.");
            else if (!subdivisions.TryGetValue(sub, out subId)) errors.Add($"Không có phân khu mã {sub} trong dự án.");
            if (type is null) errors.Add("Thiếu mã loại sản phẩm.");
            else if (!types.TryGetValue(type, out typeId)) errors.Add($"Không có loại sản phẩm đang dùng mã {type}.");

            string? normalized = null;
            if (code is not null)
            {
                try { normalized = Code(code, "propertyCode"); }
                catch (ValidationException e) { errors.Add(e.Message); }
                if (normalized is not null && existing.Contains(normalized)) errors.Add($"Mã sản phẩm {normalized} đã có trong dự án.");
                if (normalized is not null && !seen.Add(normalized)) errors.Add($"Mã sản phẩm {normalized} lặp lại trong tệp.");
            }

            var request = new PropertyRequest(projectId, null, subId, normalized, typeId, Cell(row, "floor"), Cell(row, "unit"), Cell(row, "direction"),
                Cell(row, "view"), bedrooms, bathrooms, net, gross, land, construction, floorArea, Cell(row, "basis"), term, expiry, foreign, null);
            if (errors.Count == 0)
            {
                try { valid.Add((request, await ValidateAsync(request, ct), normalized!)); }
                catch (ValidationException e) { errors.Add(e.Message); }
            }
            rows.Add(new PropertyImportRow(i + 1, normalized ?? code, sub, type, request.FloorNo, request.UnitNo, net, gross, land, Cell(row, "basis"), errors));
        }
        var errorRows = rows.Count(r => r.Errors.Count > 0);
        return (new PropertyImportResult(projectId, rows.Count, rows.Count - errorRows, errorRows, [], rows, []), valid, project.LegalEntityId);
    }

    /// <summary>Invariant numbers (Excel) or Vietnamese formatted text ("1.200,5").</summary>
    private static decimal? Number(string s)
    {
        var t = s.Replace(" ", "").Replace("\u00A0", "").Replace("m2", "").Replace("m²", "");
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}(\.\d{3})+(,\d+)?$")) t = t.Replace(".", "").Replace(',', '.');
        else if (t.Contains(',') && !t.Contains('.')) t = t.Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>dd/MM/yyyy, yyyy-MM-dd or an Excel date serial.</summary>
    private static DateOnly? DateValue(string s)
    {
        if (DateOnly.TryParseExact(s, ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 1 and < 200_000)
            return DateOnly.FromDateTime(DateTime.FromOADate(serial));
        return null;
    }
}
