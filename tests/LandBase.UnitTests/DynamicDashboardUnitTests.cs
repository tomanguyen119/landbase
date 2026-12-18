using System.Text.Json;
using LandBase.Modules.Reporting;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>ADR-077: visual config validation, dashboard filter merging, and every code-defined template compiling against the studio catalogue.</summary>
public sealed class DynamicDashboardUnitTests
{
    private static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
    private static StudioCompiler.Plan Plan(string dataset, string[] dims, params string[] counts) =>
        StudioCompiler.Compile(StudioCompiler.Dataset(dataset), new StudioQueryRequest(dataset, dims, counts.Select(c => new StudioMeasure(c, "count")).ToList(), [], [], 100));

    [Fact]
    public void Visual_defaults_and_shape_rules()
    {
        var ds = StudioCompiler.Dataset("LEADS");
        var bar = Plan("LEADS", ["CreatedMonth", "SourceChannel"], "Id");
        var v = DashboardVisuals.Validate("BAR", J("""{"stacked":true}"""), bar.Columns, ds, "visual");
        Assert.Equal(("CreatedMonth", "SourceChannel", true, "VERTICAL"), (v.X, v.Series, v.Stacked, v.Orientation));
        Assert.Equal(["count_Id"], v.Measures);
        Assert.Equal("CreatedDate", DashboardVisuals.DateColumn(ds, v));

        var line = DashboardVisuals.Validate("LINE", null, Plan("LEADS", ["CreatedMonth"], "Id").Columns, ds, "visual");
        Assert.Equal("CreatedMonth", line.X);
        Assert.Throws<ValidationException>(() => DashboardVisuals.Validate("LINE", null, Plan("LEADS", ["Status"], "Id").Columns, ds, "visual"));
        Assert.Throws<ValidationException>(() => DashboardVisuals.Validate("PIE", null, bar.Columns, ds, "visual"));
        Assert.Throws<ValidationException>(() => DashboardVisuals.Validate("TABLE", J("""{"x":"Status"}"""), bar.Columns, ds, "visual"));
        Assert.Throws<ValidationException>(() => DashboardVisuals.Validate("BAR", J("""{"dateColumn":"Status"}"""), bar.Columns, ds, "visual"));
        Assert.Throws<ValidationException>(() => DashboardVisuals.Validate("BAR", J("[]"), bar.Columns, ds, "visual"));
        var kpi = DashboardVisuals.Validate("KPI", J("""{"goodWhen":"down"}"""), Plan("LEADS", [], "Id").Columns, ds, "visual");
        Assert.Equal((null, "DOWN"), (kpi.X, kpi.GoodWhen));
    }

    [Fact]
    public void Dashboard_filters_apply_only_where_the_dataset_has_the_column()
    {
        var v = new DashboardVisual(null, null, [], "VERTICAL", false, false, false, "UP", null);
        var f = new DashboardFilter(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 31), 7, 3);
        var (leads, applied, ignored) = DynamicDashboardService.Merge(StudioCompiler.Dataset("LEADS"), v, [], f);
        Assert.Equal(["DATE", "PROJECT", "LEGAL_ENTITY"], applied);
        Assert.Empty(ignored);
        Assert.Equal(("CreatedDate", "between"), (leads[0].Column, leads[0].Op));
        var (inv, _, ignoredInv) = DynamicDashboardService.Merge(StudioCompiler.Dataset("INVENTORY"), v, [], f);
        Assert.Equal(["DATE"], ignoredInv);
        Assert.Equal(2, inv.Count);
        var (onlyFrom, _, _) = DynamicDashboardService.Merge(StudioCompiler.Dataset("RECEIPTS"), v, [], new DashboardFilter(new DateOnly(2026, 1, 1), null, null, null));
        Assert.Equal(("ReceiptDate", "gte", "2026-01-01"), (onlyFrom[0].Column, onlyFrom[0].Op, onlyFrom[0].Value!.Value.GetString()));
    }

    [Fact]
    public void Every_template_widget_compiles_and_has_a_valid_visual()
    {
        Assert.Equal(4, DashboardTemplates.List.Count);
        foreach (var t in DashboardTemplates.List)
        foreach (var w in t.Widgets)
        {
            var ds = StudioCompiler.Dataset(w.Query.Dataset);
            var plan = StudioCompiler.Compile(ds, w.Query);
            DashboardVisuals.Validate(w.Type, J(w.Visual), plan.Columns, ds, $"{t.Code}.{w.Title}");
            Assert.True(w.X + w.W <= 12, $"{t.Code}.{w.Title}");
        }
    }
}
