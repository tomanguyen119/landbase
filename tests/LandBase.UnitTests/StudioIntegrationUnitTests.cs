using System.Text.Json;
using LandBase.Modules.Reporting;
using LandBase.SharedKernel;
using Xunit;

namespace LandBase.UnitTests;

/// <summary>ADR-084: custom-field columns compile to constant joins, labels in files, previous-period arithmetic, KPI comparison config.</summary>
public sealed class StudioIntegrationUnitTests
{
    private static readonly IReadOnlyList<StudioCustomFields.Field> Fields =
    [
        new(41, "LEAD", "MUC", "Mức quan tâm", "SELECT", new Dictionary<string, string> { ["CAO"] = "Cao", ["THAP"] = "Thấp" }),
        new(42, "LEAD", "NGAN_SACH", "Ngân sách", "MONEY", new Dictionary<string, string>()),
        new(43, "PROJECT", "CDT", "Chủ đầu tư phụ", "TEXT", new Dictionary<string, string>()),
        new(44, "PROPERTY", "VIEW", "View", "TEXT", new Dictionary<string, string>()),
    ];

    private static StudioDataset Leads(bool projectFields = true)
    {
        var ds = StudioCompiler.Dataset("LEADS");
        return ds with { Columns = [.. ds.Columns, .. StudioCustomFields.Columns(ds, Fields, projectFields)] };
    }

    [Fact]
    public void Custom_field_columns_join_only_when_used_and_only_with_catalogue_ids()
    {
        var ds = Leads();
        Assert.Contains(ds.Columns, c => c.Key == "cf_MUC" && c.Values!.SequenceEqual(["CAO", "THAP"]));
        Assert.Contains(ds.Columns, c => c.Key == "cfp_CDT" && c.ProjectScoped);
        Assert.DoesNotContain(ds.Columns, c => c.Key == "cf_VIEW");   // a property field is not a lead column
        Assert.DoesNotContain(Leads(projectFields: false).Columns, c => c.Key == "cfp_CDT");

        var plan = StudioCompiler.Compile(ds, new StudioQueryRequest("LEADS", ["cf_MUC"], [new("cf_NGAN_SACH", "sum")],
            [new StudioFilter("cfp_CDT", "contains", JsonSerializer.SerializeToElement("A"))], null, null));
        var sql = StudioCompiler.Sql(plan);
        Assert.Contains("LEFT JOIN rpt.vw_CustomFieldValue cf41 ON cf41.FieldId = 41 AND cf41.EntityId = v.Id", sql);
        Assert.Contains("LEFT JOIN rpt.vw_CustomFieldValue cf42 ON cf42.FieldId = 42 AND cf42.EntityId = v.Id", sql);
        Assert.Contains("cf43.EntityId = v.ProjectId AND (@cfpAll = 1 OR v.ProjectId IN @cfpIds)", sql);
        Assert.Contains("GROUP BY cf41.ValueText", sql);
        Assert.True(plan.UsesProjectFields);
        Assert.DoesNotContain("JOIN", StudioCompiler.Sql(StudioCompiler.Compile(ds, new StudioQueryRequest("LEADS", ["Status"], null, null, null, null))));

        var bad = Assert.Throws<ValidationException>(() => StudioCompiler.Compile(ds, new StudioQueryRequest("LEADS", ["cf_MUC"], null,
            [new StudioFilter("cf_MUC", "eq", JsonSerializer.SerializeToElement("KHAC"))], null, null)));
        Assert.Contains("filters[0].value", bad.Details!.Keys);
    }

    [Fact]
    public void Files_show_labels_and_keep_unknown_codes()
    {
        var result = new StudioResultDto("LEADS", [new("SourceChannel", "Nguồn", "TEXT", "DIMENSION"), new("count_Id", "Số lead", "NUMBER", "MEASURE")],
            [["FACEBOOK", 2L], ["RADIO", 1L]], 2, false, 100,
            Labels: new Dictionary<string, IReadOnlyDictionary<string, string>> { ["SourceChannel"] = new Dictionary<string, string> { ["FACEBOOK"] = "Quảng cáo FB" } });
        var csv = System.Text.Encoding.UTF8.GetString(StudioService.Csv(result));
        Assert.Contains("Quảng cáo FB,2", csv);
        Assert.Contains("RADIO,1", csv);
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-31", "2026-10-31", "2026-11-30")]
    [InlineData("2026-12-18", "2026-12-18", "2026-12-17", "2026-12-17")]
    [InlineData("2026-03-01", "2026-03-07", "2026-02-22", "2026-02-28")]
    public void Previous_period_has_the_same_length_and_ends_the_day_before(string from, string to, string prevFrom, string prevTo)
    {
        var (a, b) = DynamicDashboardService.PreviousPeriod(DateOnly.Parse(from), DateOnly.Parse(to));
        Assert.Equal((DateOnly.Parse(prevFrom), DateOnly.Parse(prevTo)), (a, b));
    }

    [Fact]
    public void Kpi_comparison_is_validated_and_old_visuals_read_without_it()
    {
        var ds = StudioCompiler.Dataset("LEADS");
        var plan = StudioCompiler.Compile(ds, new StudioQueryRequest("LEADS", null, [new("Id", "count")], null, null, null));
        var v = DashboardVisuals.Validate("KPI", JsonSerializer.SerializeToElement(new { comparePrevious = true }), plan.Columns, ds, "visual");
        Assert.True(v.ComparePrevious);
        var inv = StudioCompiler.Dataset("INVENTORY");
        var invPlan = StudioCompiler.Compile(inv, new StudioQueryRequest("INVENTORY", null, [new("Id", "count")], null, null, null));
        Assert.Throws<ValidationException>(() => DashboardVisuals.Validate("KPI", JsonSerializer.SerializeToElement(new { comparePrevious = true }),
            invPlan.Columns, inv, "visual"));
        Assert.False(DashboardVisuals.Read("""{"x":null,"series":null,"measures":["count_Id"],"orientation":"VERTICAL","stacked":false,"area":false,"donut":false,"goodWhen":"UP","dateColumn":null}""").ComparePrevious);
        // a custom DATE column never becomes the default dashboard date column
        var withCustomDate = inv with { Columns = [.. inv.Columns, new StudioColumn("cf_NGAY", "Ngày", StudioType.Date, "cf9.ValueDate", true, []) { CustomEntity = "PROPERTY" }] };
        Assert.Null(DashboardVisuals.DateColumn(withCustomDate, v with { DateColumn = null }));
    }
}
