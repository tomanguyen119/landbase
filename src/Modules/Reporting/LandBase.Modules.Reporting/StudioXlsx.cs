using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LandBase.Modules.Reporting;

/// <summary>
/// Excel export of a studio result (ADR-078), written with DocumentFormat.OpenXml (MIT): one sheet, Vietnamese headers in bold, numbers as
/// numbers (money "#,##0", other numbers "#,##0.####", calculated percentages "0.00%" of the value already × 100), dates as real Excel dates
/// (dd/mm/yyyy). Formula injection: no cell is ever a formula – text is an inline string, and text starting with = + - @ also gets the
/// "quote prefix" style so Excel keeps it as text even when the cell is edited.
/// </summary>
internal static class StudioXlsx
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    // Cell style indexes (order of CellFormats below).
    internal const uint Default = 0, Header = 1, Money = 2, Number = 3, Date = 4, Percent = 5, QuotedText = 6, Integer = 7;

    public static byte[] Write(string title, StudioResultDto result, bool withCodes = false)
    {
        var (headers, rows) = StudioService.Tabulate(result, withCodes);
        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var styles = wb.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = Stylesheet();
            var ws = wb.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            var header = new Row { RowIndex = 1 };
            for (var c = 0; c < headers.Count; c++) header.Append(TextCell(c, 1, headers[c].Label, Header));
            data.Append(header);
            for (var r = 0; r < rows.Count; r++)
            {
                var rowIndex = (uint)(r + 2);
                var row = new Row { RowIndex = rowIndex };
                for (var c = 0; c < headers.Count; c++)
                    if (ValueCell(c, rowIndex, rows[r][c], headers[c].Type) is { } cell) row.Append(cell);
                data.Append(row);
            }
            var columns = new Columns();
            for (var c = 0; c < headers.Count; c++)
                columns.Append(new Column { Min = (uint)(c + 1), Max = (uint)(c + 1), Width = Math.Clamp(headers[c].Label.Length + 4, 12, 50), CustomWidth = true });
            ws.Worksheet = new Worksheet(
                new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen })
                    { WorkbookViewId = 0 }),
                columns, data);
            wb.Workbook.AppendChild(new Sheets(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = SheetName(title) }));
            wb.Workbook.Save();
        }
        return stream.ToArray();
    }

    internal static string SheetName(string title)
    {
        var s = new string(Clean(title).Where(ch => !"[]:*?/\\'".Contains(ch)).ToArray()).Trim();
        return s.Length == 0 ? "Báo cáo" : s.Length > 31 ? s[..31] : s;
    }

    internal static string ColumnName(int index)
    {
        var sb = new StringBuilder();
        for (var n = index + 1; n > 0; n = (n - 1) / 26) sb.Insert(0, (char)('A' + (n - 1) % 26));
        return sb.ToString();
    }

    private static Cell TextCell(int col, uint row, string text, uint style)
    {
        text = Clean(text);
        if (style == Default && text.Length > 0 && "=+-@".Contains(text[0])) style = QuotedText;
        return new Cell
        {
            CellReference = ColumnName(col) + row, DataType = CellValues.InlineString, StyleIndex = style,
            InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }),
        };
    }

    private static Cell NumberCell(int col, uint row, double value, uint style) =>
        new() { CellReference = ColumnName(col) + row, CellValue = new CellValue(value), DataType = CellValues.Number, StyleIndex = style };

    private static Cell? ValueCell(int col, uint row, object? v, string type)
    {
        if (v is null) return null;
        switch (type)
        {
            case StudioType.Date when v is string s && DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
                return NumberCell(col, row, d.ToOADate(), Date);
            case StudioType.Money when IsNumber(v): return NumberCell(col, row, Convert.ToDouble(v, CultureInfo.InvariantCulture), Money);
            case StudioType.Percent when IsNumber(v): return NumberCell(col, row, Convert.ToDouble(v, CultureInfo.InvariantCulture) / 100d, Percent);
            case StudioType.Id when IsNumber(v): return NumberCell(col, row, Convert.ToDouble(v, CultureInfo.InvariantCulture), Integer);
            case StudioType.Number when IsNumber(v): return NumberCell(col, row, Convert.ToDouble(v, CultureInfo.InvariantCulture), Number);
        }
        return v switch
        {
            bool b => TextCell(col, row, b ? "Có" : "Không", Default),
            IFormattable f when IsNumber(v) => NumberCell(col, row, Convert.ToDouble(v, CultureInfo.InvariantCulture), Number),
            IFormattable f => TextCell(col, row, f.ToString(null, CultureInfo.InvariantCulture), Default),
            _ => TextCell(col, row, v.ToString() ?? "", Default),
        };
    }

    private static bool IsNumber(object v) => v is decimal or double or float or int or long or short or byte;

    /// <summary>Characters XML 1.0 cannot carry are dropped.</summary>
    private static string Clean(string s) => new(s.Where(ch => ch is '\t' or '\n' or '\r' || ch >= ' ').ToArray());

    private static Stylesheet Stylesheet() => new(
        new NumberingFormats(
            new NumberingFormat { NumberFormatId = 164, FormatCode = "#,##0.####" },
            new NumberingFormat { NumberFormatId = 165, FormatCode = "dd/mm/yyyy" },
            new NumberingFormat { NumberFormatId = 166, FormatCode = "0.00%" }) { Count = 3 },
        new Fonts(new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" }),
            new Font(new Bold(), new FontSize { Val = 11 }, new FontName { Val = "Calibri" })) { Count = 2 },
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
        new Borders(new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder())) { Count = 1 },
        new CellStyleFormats(new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0 }) { Count = 1 },
        new CellFormats(
            new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
            new CellFormat { NumberFormatId = 0, FontId = 1, FillId = 0, BorderId = 0, FormatId = 0, ApplyFont = true },
            new CellFormat { NumberFormatId = 3, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 164, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 165, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 166, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 49, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, QuotePrefix = true, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 1, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true }) { Count = 8 },
        new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1 });
}
