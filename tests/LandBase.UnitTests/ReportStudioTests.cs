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
        Assert.InRange(StudioCatalogue.Datasets.Length, 4, 10);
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
}
