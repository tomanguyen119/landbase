using System.Text;
using System.Text.Json;
using LandBase.Modules.Reporting;
using LandBase.SharedKernel;
using Xunit;

namespace LandBase.UnitTests;

/// <summary>Report Studio compiler (ADR-073): only catalogue identifiers reach the SQL, values are parameters, the whitelist is enforced.</summary>
public sealed class ReportStudioTests
{
    private static JsonElement J(object v) => JsonSerializer.SerializeToElement(v);
    private static StudioQueryRequest Q(string dataset, string[]? dims = null, StudioMeasure[]? measures = null, StudioFilter[]? filters = null,
        StudioSort[]? sort = null, int? limit = null) => new(dataset, dims, measures, filters, sort, limit);

    [Fact]
    public void Every_dataset_reads_one_rpt_view_with_a_source_permission_and_a_count()
    {
        Assert.InRange(StudioCatalogue.Datasets.Length, 4, 20);
        foreach (var d in StudioCatalogue.Datasets)
        {
            Assert.StartsWith("vw_", d.View);
            Assert.Matches("^[a-z]+\\.[a-z]+\\.view$", d.Permission);
            Assert.Contains(d.Columns, c => c.Key == "ProjectId" && c.Dimension);
            Assert.Contains(d.Columns, c => c.Key == "Id" && c.Aggregations.SequenceEqual(["count"]));
            Assert.Equal(d.Columns.Length, d.Columns.Select(c => c.Key).Distinct().Count());
            Assert.All(d.Columns, c => Assert.False(string.IsNullOrWhiteSpace(c.Label)));
        }
    }

    [Fact]
    public void Compiles_to_parameterised_sql_over_whitelisted_expressions()
    {
        var ds = StudioCompiler.Dataset("installments");
        var plan = StudioCompiler.Compile(ds, Q("INSTALLMENTS", ["dueMonth", "Status"],
            [new("OutstandingAmount", "SUM"), new("AmountDue", "avg"), new("Id", "count")],
            [new("Status", "in", J(new[] { "DUE", "OVERDUE" })), new("DueDate", "between", J(new[] { "2026-01-01", "2026-12-31" })),
             new("OutstandingAmount", "gte", J(1000))],
            [new("sum_OutstandingAmount", "DESC")], 50));
        var sql = StudioCompiler.Sql(plan);
        Assert.Contains("FROM rpt.vw_Installment v", sql);
        Assert.Contains("CONVERT(char(7), v.DueDate, 126) AS [d0]", sql);
        Assert.Contains("CAST(SUM(v.OutstandingAmount) AS decimal(19,4)) AS [m0]", sql);
        Assert.Contains("v.Status IN (@f0_0, @f0_1)", sql);
        Assert.Contains("v.DueDate BETWEEN @f1a AND @f1b", sql);
        Assert.Contains("v.OutstandingAmount >= @f2", sql);
        Assert.Contains("GROUP BY CONVERT(char(7), v.DueDate, 126), v.Status", sql);
        Assert.Contains("ORDER BY [m0] DESC, [d0] ASC, [d1] ASC", sql);
        Assert.Contains("(@scopeAll = 1 OR v.ProjectId IN @scopeIds)", sql);
        Assert.DoesNotContain("OVERDUE", sql);   // values travel as parameters
        Assert.Equal(new DateOnly(2026, 1, 1), plan.Parameters["f1a"]);
        Assert.Equal(["DueMonth", "Status"], plan.Definition.Dimensions);
        Assert.Equal(["sum_OutstandingAmount", "avg_AmountDue", "count_Id"], plan.Columns.Skip(2).Select(c => c.Key));
        Assert.Equal(("MONEY", "NUMBER"), (plan.Columns[2].Type, plan.Columns[4].Type));
        Assert.Equal(50, plan.Definition.Limit);
    }

    [Fact]
    public void Contains_escapes_like_wildcards()
    {
        var plan = StudioCompiler.Compile(StudioCompiler.Dataset("LEADS"), Q("LEADS", ["SourceChannel"], filters: [new("Status", "eq", J("NEW"))]));
        Assert.Equal("NEW", plan.Parameters["f0"]);
        Assert.Equal("a\\%b\\_c\\[d\\\\", StudioCompiler.EscapeLike("a%b_c[d\\"));
    }

    [Theory]
    [InlineData("{\"dataset\":\"NOPE\",\"dimensions\":[\"ProjectId\"]}", "dataset")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Phone\"]}", "dimensions[0]")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"ProjectId\",\"ProjectId\"]}", "dimensions[1]")]
    [InlineData("{\"dataset\":\"LEADS\",\"measures\":[{\"column\":\"Id\",\"agg\":\"sum\"}]}", "measures[0].agg")]
    [InlineData("{\"dataset\":\"LEADS\",\"measures\":[{\"column\":\"Id\",\"agg\":\"max\"}]}", "measures[0].agg")]
    [InlineData("{\"dataset\":\"LEADS\",\"measures\":[{\"column\":\"Status\",\"agg\":\"count\"}]}", "measures[0].column")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"filters\":[{\"column\":\"Status\",\"op\":\"gte\",\"value\":\"NEW\"}]}", "filters[0].op")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"filters\":[{\"column\":\"x\",\"op\":\"eq\",\"value\":\"NEW\"}]}", "filters[0].column")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"filters\":[{\"column\":\"CreatedDate\",\"op\":\"eq\",\"value\":\"18/12/2026\"}]}", "filters[0].value")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"filters\":[{\"column\":\"ProjectId\",\"op\":\"in\",\"value\":[]}]}", "filters[0].value")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"filters\":[{\"column\":\"Status\",\"op\":\"eq\"}]}", "filters[0].value")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"sort\":[{\"key\":\"SourceChannel\"}]}", "sort[0].key")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"sort\":[{\"key\":\"Status\",\"dir\":\"up\"}]}", "sort[0].dir")]
    [InlineData("{\"dataset\":\"LEADS\",\"dimensions\":[\"Status\"],\"limit\":5001}", "limit")]
    [InlineData("{\"dataset\":\"LEADS\"}", "dimensions")]
    public void Rejects_anything_outside_the_whitelist(string json, string field)
    {
        var r = JsonSerializer.Deserialize<StudioQueryRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var e = Assert.Throws<ValidationException>(() => StudioCompiler.Compile(StudioCompiler.Dataset(r.Dataset), r));
        Assert.Contains(field, e.Details!.Keys);
    }

    [Fact]
    public void Csv_is_utf8_with_bom_quoted_and_guarded_against_formulas()
    {
        var result = new StudioResultDto("LEADS", [new("A", "Tên, kiểu", "TEXT", "DIMENSION"), new("B", "Số", "NUMBER", "MEASURE")],
            [["=HYPERLINK(\"x\")", 1.5m], [null, -2m]], 2, false, 10);
        var bytes = StudioService.Csv(result);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal("\"Tên, kiểu\",Số\r\n\"'=HYPERLINK(\"\"x\"\")\",1.5\r\n,-2\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    // ------------------------------------------------------------------------------------------------------------------ slice 2 (ADR-078)

    private static StudioCompiler.Plan C(string json) =>
        JsonSerializer.Deserialize<StudioQueryRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) is { } r
            ? StudioCompiler.Compile(StudioCompiler.Dataset(r.Dataset), r) : throw new InvalidOperationException();

    [Theory]
    [InlineData("day", "v.DueDate AS [d0]", "DATE")]
    [InlineData("week", "DATEADD(DAY, -(DATEDIFF(DAY, CAST('19000101' AS date), v.DueDate) % 7), v.DueDate) AS [d0]", "DATE")]
    [InlineData("month", "CONVERT(char(7), v.DueDate, 126) AS [d0]", "MONTH")]
    [InlineData("quarter", "CONCAT(YEAR(v.DueDate), '-Q', DATEPART(QUARTER, v.DueDate)) AS [d0]", "QUARTER")]
    [InlineData("year", "CAST(YEAR(v.DueDate) AS char(4)) AS [d0]", "YEAR")]
    public void Date_dimensions_bucket_with_constant_sql(string bucket, string expected, string type)
    {
        var plan = C($$"""{"dataset":"INSTALLMENTS","dimensions":["DueDate:{{bucket.ToUpperInvariant()}}"],"measures":[{"column":"AmountDue","agg":"sum"}]}""");
        Assert.Contains(expected, StudioCompiler.Sql(plan));
        Assert.Equal(($"DueDate:{bucket}", type), (plan.Columns[0].Key, plan.Columns[0].Type));
        Assert.Equal($"DueDate:{bucket}", plan.Definition.Dimensions[0]);
    }

    [Fact]
    public void New_aggregations_follow_the_column_whitelist()
    {
        var plan = C("""{"dataset":"INSTALLMENTS","dimensions":["Status"],"measures":[{"column":"TransactionId","agg":"count_distinct"},{"column":"AmountDue","agg":"min"},{"column":"AmountDue","agg":"max"},{"column":"DueDate","agg":"max"}]}""");
        var sql = StudioCompiler.Sql(plan);
        Assert.Contains("COUNT(DISTINCT v.TransactionId) AS [m0]", sql);
        Assert.Contains("CAST(MIN(v.AmountDue) AS decimal(19,4)) AS [m1]", sql);
        Assert.Contains("MAX(v.DueDate) AS [m3]", sql);
        Assert.Equal(["count_distinct_TransactionId", "min_AmountDue", "max_AmountDue", "max_DueDate"], plan.Columns.Skip(1).Select(c => c.Key));
        Assert.Equal("DATE", plan.Columns[4].Type);
        Assert.Throws<ValidationException>(() => C("""{"dataset":"INSTALLMENTS","measures":[{"column":"Status","agg":"count_distinct"}]}"""));
        Assert.Throws<ValidationException>(() => C("""{"dataset":"INSTALLMENTS","measures":[{"column":"Id","agg":"count_distinct"}]}"""));
        Assert.Throws<ValidationException>(() => C("""{"dataset":"INSTALLMENTS","dimensions":["Status:month"]}"""));
        Assert.Throws<ValidationException>(() => C("""{"dataset":"INSTALLMENTS","dimensions":["DueDate:hour"]}"""));
    }

    [Fact]
    public void Calculated_measures_are_parsed_and_re_emitted_with_null_on_division_by_zero()
    {
        var plan = C("""{"dataset":"INSTALLMENTS","dimensions":["Status"],"measures":[{"column":"AmountPaid","agg":"sum"},{"column":"AmountDue","agg":"sum"}],"calculated":[{"label":"Tỷ lệ thu","expression":"sum_AmountPaid ÷ sum_AmountDue","format":"percent"},{"label":"Chênh lệch","expression":"(sum_AmountDue − sum_AmountPaid) × 1.5 - 2"}],"sort":[{"key":"calc_1","dir":"desc"}]}""");
        var sql = StudioCompiler.Sql(plan);
        Assert.Contains("CAST(ROUND(100 * ((CAST(CAST(CAST(SUM(v.AmountPaid) AS decimal(19,4)) AS decimal(38,6)) AS float) / NULLIF(CAST(CAST(CAST(SUM(v.AmountDue) AS decimal(19,4)) AS decimal(38,6)) AS float), 0))), 4) AS decimal(38,4)) AS [c0]", sql);
        Assert.Contains("ORDER BY [c0] DESC", sql);
        Assert.Equal(1.5m, plan.Parameters["k1_0"]);
        Assert.Equal(2m, plan.Parameters["k1_1"]);
        Assert.Equal(("calc_1", "PERCENT", "Tỷ lệ thu"), (plan.Columns[3].Key, plan.Columns[3].Type, plan.Columns[3].Label));
        Assert.Equal("(sum_AmountPaid / sum_AmountDue)", plan.Definition.Calculated![0].Expression);
        Assert.Equal("(((sum_AmountDue - sum_AmountPaid) * 1.5) - 2)", plan.Definition.Calculated![1].Expression);
        Assert.Contains("/ NULLIF(CAST(CAST(@k2_0 AS decimal(38,6)) AS float), 0)", StudioCompiler.Sql(C("""{"dataset":"INSTALLMENTS","measures":[{"column":"AmountDue","agg":"sum"}],"calculated":[{"label":"x","expression":"sum_AmountDue/0"},{"label":"y","expression":"-sum_AmountDue"},{"label":"z","expression":"sum_AmountDue / 0"}]}""")));
    }

    [Theory]
    [InlineData("sum_AmountPaid; DROP TABLE rpt.SavedReport")]
    [InlineData("sum_AmountPaid -- comment")]
    [InlineData("sum_AmountPaid / (SELECT 1)")]
    [InlineData("v.AmountPaid / 2")]
    [InlineData("SUM(v.AmountPaid)")]
    [InlineData("sum_AmountPaid + 'x'")]
    [InlineData("sum_Secret / 2")]
    [InlineData("sum_AmountPaid +")]
    [InlineData("(sum_AmountPaid")]
    [InlineData("1e9 * sum_AmountPaid")]
    [InlineData("sum_AmountPaid % 2")]
    [InlineData("@k0_0")]
    [InlineData("")]
    public void Injection_like_or_malformed_expressions_are_refused(string expression)
    {
        var body = JsonSerializer.Serialize(new
        {
            dataset = "INSTALLMENTS", measures = new[] { new { column = "AmountPaid", agg = "sum" } },
            calculated = new[] { new { label = "x", expression } },
        });
        var e = Assert.Throws<ValidationException>(() => C(body));
        Assert.Contains("calculated[0].expression", e.Details!.Keys);
    }

    [Fact]
    public void Top_n_and_pivot_compile_to_order_and_grouping_sets()
    {
        var top = C("""{"dataset":"LEADS","dimensions":["SourceChannel"],"measures":[{"column":"Id","agg":"count"}],"top":{"key":"count_Id","n":3}}""");
        Assert.Contains("ORDER BY [m0] DESC", StudioCompiler.Sql(top));
        Assert.Equal(3, StudioCompiler.RowsToRead(top));
        var pivot = C("""{"dataset":"LEADS","dimensions":["SourceChannel","CreatedDate:quarter"],"measures":[{"column":"Id","agg":"count"}],"pivot":{"column":"CreatedDate:quarter"}}""");
        var sql = StudioCompiler.Sql(pivot);
        Assert.Contains("GROUP BY GROUPING SETS ((v.SourceChannel, CONCAT(YEAR(v.CreatedDate), '-Q', DATEPART(QUARTER, v.CreatedDate))), (v.SourceChannel), (CONCAT(YEAR(v.CreatedDate), '-Q', DATEPART(QUARTER, v.CreatedDate))), ())", sql);
        Assert.Contains("ORDER BY [gr] DESC, [gc] DESC", sql);
        Assert.Throws<ValidationException>(() => C("""{"dataset":"LEADS","dimensions":["SourceChannel"],"measures":[{"column":"Id","agg":"count"}],"pivot":{"column":"Status"}}"""));
        Assert.Throws<ValidationException>(() => C("""{"dataset":"LEADS","dimensions":["SourceChannel"],"measures":[{"column":"Id","agg":"count"}],"top":{"key":"Status","n":3}}"""));
        Assert.Throws<ValidationException>(() => C("""{"dataset":"LEADS","dimensions":["SourceChannel"],"measures":[{"column":"Id","agg":"count"}],"top":{"key":"count_Id","n":0}}"""));
    }

    [Fact]
    public void Pivot_rows_cells_and_totals_are_arranged_from_grouping_sets()
    {
        var plan = C("""{"dataset":"LEADS","dimensions":["SourceChannel","Status"],"measures":[{"column":"Id","agg":"count"}],"pivot":{"column":"Status"}}""");
        // (gr, gc): grand total, column totals, row totals, cells – the order of the SQL.
        object?[][] rows = [[null, null, 5], [null, "NEW", 3], [null, "LOST", 2], ["FACEBOOK", null, 4], ["ZALO", null, 1],
            ["FACEBOOK", "NEW", 3], ["FACEBOOK", "LOST", 1], ["ZALO", "LOST", 1]];
        (int, int)[] flags = [(1, 1), (1, 0), (1, 0), (0, 1), (0, 1), (0, 0), (0, 0), (0, 0)];
        var (pv, cells) = StudioService.BuildPivot(plan, rows, flags);
        Assert.Equal(3, cells.Count);
        Assert.Equal(["NEW", "LOST"], pv.ColumnValues);
        Assert.Equal(["FACEBOOK", "ZALO"], pv.Rows.Select(r => r.Keys[0]));
        Assert.Equal([3, 1], pv.Rows[0].Cells.Select(c => c[0]));
        Assert.Null(pv.Rows[1].Cells[0][0]);   // ZALO × NEW: no row
        Assert.Equal([4, 1], pv.Rows.Select(r => r.Total[0]));
        Assert.Equal([3, 2], pv.ColumnTotals.Select(c => c[0]));
        Assert.Equal(5, pv.GrandTotal[0]);
        var (headers, table) = StudioService.Tabulate(new StudioResultDto("LEADS", plan.Columns, cells, cells.Count, false, 1000, pv));
        Assert.Equal(["Nguồn", "NEW", "LOST", "Tổng"], headers.Select(h => h.Label));
        Assert.Equal(["Tổng cộng", 3, 2, 5], table[^1]);
    }

    [Theory]
    [InlineData("DAILY", null, null, 7, "2026-03-31T00:30:00Z", "2026-04-01T00:00:00Z")]   // 07:30 VN on 31/3 ⇒ 07:00 VN on 1/4
    [InlineData("DAILY", null, null, 7, "2026-03-30T23:59:00Z", "2026-03-31T00:00:00Z")]   // 06:59 VN ⇒ the same morning
    [InlineData("WEEKLY", 1, null, 8, "2026-12-18T02:00:00Z", "2026-12-21T01:00:00Z")]     // Friday ⇒ next Monday 08:00 VN
    [InlineData("MONTHLY", null, 1, 0, "2026-12-31T17:30:00Z", "2027-01-31T17:00:00Z")]    // 00:30 VN on 1/1 ⇒ 00:00 VN on 1/2
    [InlineData("MONTHLY", null, 28, 9, "2027-02-27T03:00:00Z", "2027-02-28T02:00:00Z")]
    public void Next_run_is_computed_in_vietnam_time(string frequency, int? dow, int? dom, int hour, string after, string expected)
    {
        var next = ReportScheduleService.NextRun(frequency, dow, dom, hour, DateTime.Parse(after, null, System.Globalization.DateTimeStyles.AdjustToUniversal));
        Assert.Equal(DateTime.Parse(expected, null, System.Globalization.DateTimeStyles.AdjustToUniversal), next);
    }

    [Fact]
    public void Xlsx_has_typed_cells_vietnamese_headers_and_no_formulas()
    {
        var result = new StudioResultDto("INSTALLMENTS",
            [new("Status", "Trạng thái đợt", "TEXT", "DIMENSION"), new("DueDate", "Ngày đến hạn", "DATE", "DIMENSION"),
             new("sum_AmountDue", "Tổng – Số phải thu", "MONEY", "MEASURE"), new("calc_1", "Tỷ lệ thu", "PERCENT", "MEASURE")],
            [["=HYPERLINK(\"http://x\")", "2026-04-01", 1234567.5m, 50.25m], ["DUE", null, 0m, null]], 2, false, 1000);
        var bytes = StudioXlsx.Write("Công nợ: [tháng] 4/2026", result);
        using var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var wb = doc.WorkbookPart!;
        Assert.Equal("Công nợ tháng 42026", wb.Workbook.Descendants<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Single().Name!.Value);
        var sheet = wb.WorksheetParts.Single().Worksheet;
        Assert.Empty(sheet.Descendants<DocumentFormat.OpenXml.Spreadsheet.CellFormula>());
        var cells = sheet.Descendants<DocumentFormat.OpenXml.Spreadsheet.Cell>().ToDictionary(c => c.CellReference!.Value!);
        Assert.Equal("Trạng thái đợt", cells["A1"].InnerText);
        Assert.Equal("Tổng – Số phải thu", cells["C1"].InnerText);
        Assert.Equal("=HYPERLINK(\"http://x\")", cells["A2"].InnerText);
        Assert.Equal(DocumentFormat.OpenXml.Spreadsheet.CellValues.InlineString, cells["A2"].DataType!.Value);
        Assert.Equal(StudioXlsx.QuotedText, cells["A2"].StyleIndex!.Value);
        Assert.Equal(new DateTime(2026, 4, 1).ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture), cells["B2"].CellValue!.Text);
        Assert.Equal(StudioXlsx.Date, cells["B2"].StyleIndex!.Value);
        Assert.Equal("1234567.5", cells["C2"].CellValue!.Text);
        Assert.Equal(StudioXlsx.Money, cells["C2"].StyleIndex!.Value);
        Assert.Equal("0.5025", cells["D2"].CellValue!.Text);
        Assert.False(cells.ContainsKey("B3"));
        Assert.Equal(StudioXlsx.Default, cells["A3"].StyleIndex!.Value);
    }
}
