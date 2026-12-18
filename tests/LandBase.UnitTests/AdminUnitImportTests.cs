using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules.AdminUnits;

namespace LandBase.UnitTests;

/// <summary>ADR-093: reading and validating the official list of administrative units before anything is stored.</summary>
public sealed class AdminUnitImportTests
{
    private static AdminUnitImportPlan Plan(string csv, int provinces, int? communes = null, params AdminUnitCurrent[] current)
    {
        var (rows, errors) = AdminUnitFile.Read("ds.csv", Encoding.UTF8.GetBytes(csv));
        Assert.Empty(errors);
        return AdminUnitFile.Plan(rows, provinces, communes, current);
    }

    private static string[] Codes(AdminUnitImportPlan p) => p.Errors.Select(e => e.Code).ToArray();

    [Fact]
    public void Csv_with_bom_semicolons_quotes_and_vietnamese_headers_is_read_and_codes_padded()
    {
        var csv = "\uFEFFDanh mục đơn vị hành chính\r\nMã;Tên;Cấp;Mã TP\r\n1;\"Thành phố Hà Nội\";Thành phố Trung ương;\r\n4;Phường Ba Đình;Phường;1\r\n"
                  + "\r\n00007;\"Xã \"\"Thử\"\"\";Xã;01\r\n";
        var p = Plan(csv, 1, 2);
        Assert.Empty(p.Errors);
        Assert.Equal(3, p.TotalRows);
        var units = p.Changes.Select(c => c.Unit).ToList();
        Assert.Equal(("01", "PROVINCE", "THANH_PHO_TRUNG_UONG", "Hà Nội", "Thành phố Hà Nội"),
            (units[0].Code, units[0].Level, units[0].UnitType, units[0].Name, units[0].FullName));
        Assert.Equal(("00004", "01", "Ba Đình", "Phường Ba Đình", 4), (units[1].Code, units[1].ParentCode, units[1].Name, units[1].FullName, units[1].Line));
        Assert.Equal("Xã \"Thử\"", units[2].FullName);
        Assert.All(p.Changes, c => Assert.Equal("ADDED", c.Kind));
    }

    [Fact]
    public void Type_codes_short_names_and_type_from_the_name_are_accepted()
    {
        var p = Plan("code,name,type,provinceCode\n79,Hồ Chí Minh,THANH_PHO_TRUNG_UONG,\n25920,Tân Hiệp,PHUONG,79\n99001,Đặc khu Côn Đảo,,79\n", 1, 2);
        Assert.Empty(p.Errors);
        Assert.Equal(["Thành phố Hồ Chí Minh", "Phường Tân Hiệp", "Đặc khu Côn Đảo"], p.Changes.Select(c => c.Unit.FullName).ToArray());
        Assert.Equal("DAC_KHU", p.Changes[2].Unit.UnitType);
    }

    [Fact]
    public void A_commune_only_list_takes_its_provinces_from_the_province_columns()
    {
        var p = Plan("Mã,Tên,Cấp,Mã TP,Tỉnh / Thành Phố\n00004,Phường Ba Đình,Phường,01,Thành phố Hà Nội\n00008,Phường Ngọc Hà,Phường,01,Thành phố Hà Nội\n"
                     + "25920,Phường Tân Hiệp,Phường,79,Thành phố Hồ Chí Minh\n", 2, 3);
        Assert.Empty(p.Errors);
        var provinces = p.Changes.Where(c => c.Unit.Level == AdminUnitLevels.Province).Select(c => (c.Unit.Code, c.Unit.UnitType)).ToList();
        Assert.Equal([("01", "THANH_PHO_TRUNG_UONG"), ("79", "THANH_PHO_TRUNG_UONG")], provinces);
    }

    [Fact]
    public void Duplicate_codes_missing_parents_bad_rows_and_counts_are_reported_with_lines()
    {
        var p = Plan("Mã,Tên,Cấp,Mã tỉnh\n01,Thành phố Hà Nội,Thành phố,\n00004,Phường Ba Đình,Phường,01\n00004,Phường Khác,Phường,01\n"
                     + "00010,Xã Mồ Côi,Xã,97\n00011,Xã Không Tỉnh,Xã,\nABC,Xã Chữ,Xã,01\n00012,,Xã,01\n00013,Xã Lạ,Huyện,01\n02,Tỉnh Hà Giang,Tỉnh,01\n", 34, 1);
        string[] expected = ["DUPLICATE_CODE", "PARENT_NOT_FOUND", "ROW_PARENT_REQUIRED", "ROW_CODE_INVALID", "ROW_NAME_REQUIRED", "ROW_TYPE_INVALID",
            "ROW_PARENT_FOR_PROVINCE", "PROVINCE_COUNT_MISMATCH", "COMMUNE_COUNT_MISMATCH"];
        Assert.Equal(expected.Order().ToArray(), Codes(p).Order().ToArray());
        Assert.Contains(p.Errors, e => e.Code == "DUPLICATE_CODE" && e.Line == 4);
        Assert.Contains(p.Errors, e => e.Code == "PARENT_NOT_FOUND" && e.Line == 5);
        Assert.Contains(p.Errors, e => e.Code == "PROVINCE_COUNT_MISMATCH" && e.Line == 0);
    }

    [Fact]
    public void Changes_against_the_units_in_force_are_added_changed_closed_or_unchanged()
    {
        AdminUnitCurrent Cur(string level, string code, string name, string type, string? parent) =>
            new(level, code, name, AdminUnitFile.Prefix[type] + name, type, parent);
        var p = Plan("Mã,Tên,Cấp,Mã tỉnh\n22,Tỉnh Quảng Ninh,Tỉnh,\n06970,Xã Ba Chẽ,Xã,22\n06971,Phường Mới,Phường,22\n06972,Phường Lên Phường,Phường,22\n", 1, 3,
            Cur("PROVINCE", "22", "Quảng Ninh", "THANH_PHO_TRUNG_UONG", null), Cur("COMMUNE", "06970", "Ba Chẽ", "XA", "22"),
            Cur("COMMUNE", "06972", "Lên Phường", "XA", "22"), Cur("COMMUNE", "06978", "Ba Chẽ", "XA", "22"));
        Assert.Empty(p.Errors);
        var kinds = p.Changes.ToDictionary(c => c.Unit.Code, c => c.Kind);
        Assert.Equal(new Dictionary<string, string> { ["22"] = "CHANGED", ["06970"] = "UNCHANGED", ["06971"] = "ADDED", ["06972"] = "CHANGED", ["06978"] = "CLOSED" },
            kinds);
        Assert.Equal("XA", p.Changes.Single(c => c.Unit.Code == "06972").Previous!.UnitType);
        Assert.Equal((1, 2, 1, 1), (p.Count("ADDED"), p.Count("CHANGED"), p.Count("CLOSED"), p.Count("UNCHANGED")));
    }

    [Fact]
    public void Unreadable_or_headerless_files_are_errors_not_exceptions()
    {
        Assert.Equal("FILE_UNREADABLE", AdminUnitFile.Read("ds.pdf", [1, 2, 3]).Errors.Single().Code);
        Assert.Equal("FILE_UNREADABLE", AdminUnitFile.Read("ds.xlsx", [1, 2, 3]).Errors.Single().Code);
        Assert.Equal("FILE_UNREADABLE", AdminUnitFile.Read("ds.csv", [0xC3, 0x28]).Errors.Single().Code);   // not UTF-8
        Assert.Equal("FILE_HEADER_MISSING", AdminUnitFile.Read("ds.csv", Encoding.UTF8.GetBytes("a,b\n1,2\n")).Errors.Single().Code);
        Assert.Equal("FILE_EMPTY", AdminUnitFile.Read("ds.csv", Encoding.UTF8.GetBytes("Mã,Tên\n\n")).Errors.Single().Code);
    }

    [Fact]
    public void Xlsx_first_sheet_is_read_with_shared_strings_and_numeric_codes()
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var sst = wb.AddNewPart<SharedStringTablePart>();
            sst.SharedStringTable = new SharedStringTable(new SharedStringItem(new Text("Mã")), new SharedStringItem(new Text("Tên")),
                new SharedStringItem(new Text("Cấp")), new SharedStringItem(new Text("Mã tỉnh")), new SharedStringItem(new Text("Thành phố Hà Nội")),
                new SharedStringItem(new Text("Phường Ba Đình")));
            var ws = wb.AddNewPart<WorksheetPart>();
            Cell S(string r, int i) => new() { CellReference = r, DataType = CellValues.SharedString, CellValue = new CellValue(i.ToString()) };
            Cell N(string r, string v) => new() { CellReference = r, CellValue = new CellValue(v) };
            Cell T(string r, string v) => new() { CellReference = r, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(v)) };
            ws.Worksheet = new Worksheet(new SheetData(
                new Row(S("A1", 0), S("B1", 1), S("C1", 2), S("D1", 3)) { RowIndex = 1 },
                new Row(N("A2", "1"), S("B2", 4), T("C2", "Thành phố")) { RowIndex = 2 },
                new Row(N("A4", "4"), S("B4", 5), T("C4", "Phường"), N("D4", "1")) { RowIndex = 4 }));
            wb.Workbook.AppendChild(new Sheets(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = "DS" }));
        }
        var (rows, errors) = AdminUnitFile.Read("danh-muc.xlsx", ms.ToArray());
        Assert.Empty(errors);
        var p = AdminUnitFile.Plan(rows, 1, 1, []);
        Assert.Empty(p.Errors);
        Assert.Equal([("01", 2), ("00004", 4)], p.Changes.Select(c => (c.Unit.Code, c.Unit.Line)).ToArray());
    }

    [Fact]
    public void Stored_codes_are_checked_for_display()
    {
        var d = new DateOnly(2025, 7, 1);
        var provinces = new Dictionary<string, AdminUnitView>
        {
            ["01"] = new("PROVINCE", "01", "Hà Nội", "Thành phố Hà Nội", "THANH_PHO_TRUNG_UONG", null, d, null, true),
            ["30"] = new("PROVINCE", "30", "Hải Dương", "Tỉnh Hải Dương", "TINH", null, new DateOnly(2004, 1, 1), d, false),
        };
        var communes = new Dictionary<string, AdminUnitView>
        {
            ["00004"] = new("COMMUNE", "00004", "Ba Đình", "Phường Ba Đình", "PHUONG", "01", d, null, true),
            ["25920"] = new("COMMUNE", "25920", "Tân Hiệp", "Phường Tân Hiệp", "PHUONG", "79", d, null, true),
        };
        string? Problem(string? p, string? c) => AdminUnitLevels.Check(p, c, provinces, communes).Problem;
        Assert.Equal("NONE", AdminUnitLevels.Check(null, " ", provinces, communes).Status);
        Assert.Equal("VALID", AdminUnitLevels.Check("01", "00004", provinces, communes).Status);
        Assert.Null(Problem("01", null));
        Assert.Equal("PROVINCE_UNKNOWN", Problem("HN", null));
        Assert.Equal("PROVINCE_SUPERSEDED", Problem("30", null));
        Assert.Equal("COMMUNE_UNKNOWN", Problem("01", "99999"));
        Assert.Equal("COMMUNE_NOT_IN_PROVINCE", Problem("01", "25920"));
    }
}
