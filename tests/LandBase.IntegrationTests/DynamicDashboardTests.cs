using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Dynamic dashboards (ADR-077): owner-only edit, SHARED for every rpt.report.view holder, widget sources validated through the studio, visual
/// config checked server-side, widget data always computed with the viewer's own permissions and project scope, dashboard filters, templates,
/// duplicate, per-widget CSV export, home choice, audit.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class DynamicDashboardTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserAsync(TenantScenario t, string name, long roleId, object scope)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId, scope }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private static Dictionary<string, long> Rows(ApiUser.Result r) => r.Data.GetProperty("result").GetProperty("rows").EnumerateArray()
        .ToDictionary(x => x[0].ValueKind == JsonValueKind.Null ? "-" : x[0].ToString(), x => x[1].GetInt64());

    private static object LeadWidget(string title, string type, string dim, object visual, int x = 0, int y = 0) => new
    {
        title, type, savedReportId = (long?)null,
        query = new { dataset = "LEADS", dimensions = new[] { dim }, measures = new[] { new { column = "Id", agg = "count" } },
            filters = Array.Empty<object>(), sort = Array.Empty<object>(), limit = 100 },
        visual, x, y, w = 6, h = 4,
    };

    [SkippableFact]
    public async Task Dynamic_dashboards_share_layout_never_data_and_validate_widgets()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var analyst = await UserAsync(t, "dash_owner", await RoleAsync(t, "DASH_OWNER", "prj.project.view", "prj.project.create", "crm.lead.view",
            "crm.lead.create", "rpt.report.view", "rpt.report.manage", "rpt.report.export"), all);

        var p1 = (await TenantScenario.Ok(analyst.Post("/api/v1/prj/projects", new { projectCode = "DB1", projectName = "Dự án DB 1",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var p2 = (await TenantScenario.Ok(analyst.Post("/api/v1/prj/projects", new { projectCode = "DB2", projectName = "Dự án DB 2",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var n = 0;
        foreach (var (project, channel) in new (long, string)[] { (p1, "FACEBOOK"), (p1, "ZALO"), (p2, "FACEBOOK"), (p2, "FACEBOOK"), (p2, "GOOGLE") })
            await TenantScenario.Ok(analyst.Post("/api/v1/crm/leads", new { projectId = project, fullName = $"Khách DB {++n}",
                phone = $"0903 000 00{n}", sourceChannel = channel }), Created);

        // ------------------------------------------------------------------ create (inline query + saved report source)
        var report = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/reports", new { name = "Lead theo dự án", visibility = "PRIVATE",
            query = new { dataset = "LEADS", dimensions = new[] { "ProjectId" }, measures = new[] { new { column = "Id", agg = "count" } },
                filters = Array.Empty<object>(), sort = Array.Empty<object>(), limit = 100 } }), Created);
        var body = new
        {
            name = "Lead tổng hợp", description = (string?)"Theo nguồn và dự án", visibility = "PRIVATE", rowVersion = (string?)null,
            widgets = new object[]
            {
                LeadWidget("Lead theo nguồn", "BAR", "SourceChannel", new { orientation = "HORIZONTAL" }),
                new { title = "Lead theo dự án", type = "PIE", savedReportId = (long?)report.Id, query = (object?)null, visual = new { donut = true },
                    x = 6, y = 0, w = 6, h = 4 },
            },
        };
        var dash = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/dashboards", body), Created);
        var widgets = dash.Data.GetProperty("widgets");
        Assert.Equal(2, widgets.GetArrayLength());
        Assert.True(dash.Data.GetProperty("isOwner").GetBoolean());
        Assert.Equal("HORIZONTAL", widgets[0].GetProperty("visual").GetProperty("orientation").GetString());
        Assert.Equal(["DATE", "PROJECT", "LEGAL_ENTITY"], widgets[0].GetProperty("filters").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal("RPT_DASHBOARD_EXISTS", (await analyst.Post("/api/v1/rpt/dashboards", body)).ErrorCode);
        var w0 = widgets[0].GetProperty("id").GetInt64();

        var data = await TenantScenario.Ok(analyst.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data"), Ok);
        Assert.Equal(new Dictionary<string, long> { ["FACEBOOK"] = 3, ["GOOGLE"] = 1, ["ZALO"] = 1 }, Rows(data));
        // dashboard filter: project (the widget's dataset has ProjectId), date range far in the past ⇒ nothing
        Assert.Equal(new Dictionary<string, long> { ["FACEBOOK"] = 1, ["ZALO"] = 1 },
            Rows(await TenantScenario.Ok(analyst.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data?projectId={p1}"), Ok)));
        var past = await TenantScenario.Ok(analyst.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data?from=2001-01-01&to=2001-12-31"), Ok);
        Assert.Empty(Rows(past));
        Assert.Equal(["DATE"], past.Data.GetProperty("appliedFilters").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal("VALIDATION_ERROR", (await analyst.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data?from=2026-02-01&to=2026-01-01")).ErrorCode);

        // ------------------------------------------------------------------ invalid widgets are refused (400 naming the field)
        async Task Bad(object widget, string field)
        {
            var r = await analyst.Post("/api/v1/rpt/dashboards", new { name = "Sai", visibility = "PRIVATE", widgets = new[] { widget } });
            Assert.Equal((HttpStatusCode.BadRequest, "VALIDATION_ERROR"), (r.Status, r.ErrorCode));
            Assert.True(r.Body.GetProperty("error").GetProperty("details").TryGetProperty(field, out _), $"{field} expected in {r.Body}");
        }
        await Bad(LeadWidget("Sai loại", "GAUGE", "SourceChannel", new { }), "widgets[0].type");
        await Bad(LeadWidget("Thuộc tính lạ", "BAR", "SourceChannel", new { color = "#ff0000" }), "widgets[0].visual.color");
        await Bad(LeadWidget("Trục sai", "BAR", "SourceChannel", new { x = "FullName" }), "widgets[0].visual.x");
        await Bad(LeadWidget("Đường không theo thời gian", "LINE", "SourceChannel", new { }), "widgets[0].visual.x");
        await Bad(LeadWidget("KPI có chiều thường", "KPI", "SourceChannel", new { }), "widgets[0].visual");
        await Bad(LeadWidget("Chỉ số sai", "PIE", "SourceChannel", new { measures = new[] { "sum_Amount" } }), "widgets[0].visual.measures[0]");
        await Bad(new { title = "Cột ngoài danh mục", type = "TABLE", query = new { dataset = "LEADS", dimensions = new[] { "Phone" }, measures = Array.Empty<object>() },
            visual = new { }, x = 0, y = 0, w = 6, h = 4 }, "widgets[0].query.dimensions[0]");
        await Bad(LeadWidget("Lưới tràn", "BAR", "SourceChannel", new { }, x: 8), "widgets[0].w");
        await Bad(new { title = "Hai nguồn", type = "TABLE", savedReportId = report.Id, query = new { dataset = "LEADS", dimensions = new[] { "Status" } },
            visual = new { }, x = 0, y = 0, w = 6, h = 4 }, "widgets[0].query");
        // a SHARED dashboard may not use a PRIVATE saved report (its viewers could not open it)
        var sharedBad = await analyst.Post("/api/v1/rpt/dashboards", body with { name = "Chia sẻ sai", visibility = "SHARED" });
        Assert.Equal("VALIDATION_ERROR", sharedBad.ErrorCode);
        // a dataset the owner may not read is forbidden
        Assert.Equal("FORBIDDEN", (await analyst.Post("/api/v1/rpt/dashboards", new { name = "Kho", visibility = "PRIVATE", widgets = new[] {
            new { title = "Kho", type = "TABLE", query = new { dataset = "INVENTORY", dimensions = new[] { "SalesStatus" }, measures = new[] { new { column = "Id", agg = "count" } } },
                visual = new { }, x = 0, y = 0, w = 6, h = 4 } } })).ErrorCode);
        // live preview: same validation, same viewer-scoped run
        var preview = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/dashboards/preview", new { widget = LeadWidget("Xem trước", "PIE", "Status", new { }),
            projectId = p2 }), Ok);
        Assert.Equal(new Dictionary<string, long> { ["NEW"] = 3 }, Rows(preview));

        // ------------------------------------------------------------------ share: layout yes, data no (viewer's own scope)
        await TenantScenario.Ok(analyst.Put($"/api/v1/rpt/studio/reports/{report.Id}", new { name = "Lead theo dự án", visibility = "SHARED",
            query = new { dataset = "LEADS", dimensions = new[] { "ProjectId" }, measures = new[] { new { column = "Id", agg = "count" } } },
            rowVersion = report.Data.GetProperty("rowVersion").GetString() }), Ok);
        var rv = dash.Data.GetProperty("rowVersion").GetString();
        dash = await TenantScenario.Ok(analyst.Put($"/api/v1/rpt/dashboards/{dash.Id}", body with { visibility = "SHARED", rowVersion = rv }), Ok);
        Assert.Equal("SHARED_ALL", dash.Data.GetProperty("visibility").GetString());
        Assert.Equal("CONCURRENCY_CONFLICT", (await analyst.Put($"/api/v1/rpt/dashboards/{dash.Id}", body with { rowVersion = rv })).ErrorCode);
        widgets = dash.Data.GetProperty("widgets");
        w0 = widgets[0].GetProperty("id").GetInt64();
        var w1 = widgets[1].GetProperty("id").GetInt64();

        var scoped = await UserAsync(t, "dash_p1", await RoleAsync(t, "DASH_P1", "prj.project.view", "crm.lead.view", "rpt.report.view", "rpt.report.manage"),
            new { v = 1, projectIds = new[] { p1 } });
        var seen = await TenantScenario.Ok(scoped.Get($"/api/v1/rpt/dashboards/{dash.Id}"), Ok);
        Assert.False(seen.Data.GetProperty("isOwner").GetBoolean());
        Assert.Contains((await TenantScenario.Ok(scoped.Get("/api/v1/rpt/dashboards"), Ok)).Data.EnumerateArray(), d => d.GetProperty("id").GetInt64() == dash.Id);
        Assert.Equal(new Dictionary<string, long> { ["FACEBOOK"] = 1, ["ZALO"] = 1 },
            Rows(await TenantScenario.Ok(scoped.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data"), Ok)));   // only project 1
        Assert.Equal(new Dictionary<string, long> { [p1.ToString()] = 2 },
            Rows(await TenantScenario.Ok(scoped.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w1}/data"), Ok)));
        // asking for the other project through the dashboard filter does not widen the scope
        Assert.Empty(Rows(await TenantScenario.Ok(scoped.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data?projectId={p2}"), Ok)));
        // the owner still sees everything
        Assert.Equal(5, Rows(await TenantScenario.Ok(analyst.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data"), Ok)).Values.Sum());

        // a viewer without the dataset permission sees the layout, no definition, and no data
        var noLead = await UserAsync(t, "dash_nolead", await RoleAsync(t, "DASH_NOLEAD", "rpt.report.view"), all);
        var blind = await TenantScenario.Ok(noLead.Get($"/api/v1/rpt/dashboards/{dash.Id}"), Ok);
        Assert.False(blind.Data.GetProperty("widgets")[0].GetProperty("accessible").GetBoolean());
        Assert.Equal(JsonValueKind.Null, blind.Data.GetProperty("widgets")[0].GetProperty("definition").ValueKind);
        Assert.Equal("FORBIDDEN", (await noLead.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/data")).ErrorCode);
        Assert.Equal("NOT_FOUND", (await noLead.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w1}/data")).ErrorCode);
        var noRpt = await UserAsync(t, "dash_norpt", await RoleAsync(t, "DASH_NORPT", "crm.lead.view"), all);
        Assert.Equal("FORBIDDEN", (await noRpt.Get($"/api/v1/rpt/dashboards/{dash.Id}")).ErrorCode);

        // ------------------------------------------------------------------ owner rules: others may not edit / delete, may duplicate
        var srv = dash.Data.GetProperty("rowVersion").GetString()!;
        Assert.Equal("RPT_DASHBOARD_NOT_OWNER", (await scoped.Put($"/api/v1/rpt/dashboards/{dash.Id}", body with { name = "Đổi", rowVersion = srv })).ErrorCode);
        Assert.Equal("RPT_DASHBOARD_NOT_OWNER", (await scoped.Delete($"/api/v1/rpt/dashboards/{dash.Id}?rowVersion={Uri.EscapeDataString(srv)}")).ErrorCode);
        var copy = await TenantScenario.Ok(scoped.Post($"/api/v1/rpt/dashboards/{dash.Id}/duplicate", new { name = (string?)null }), Created);
        Assert.Equal(("Lead tổng hợp (bản sao)", "PRIVATE", true), (copy.Data.GetProperty("name").GetString(), copy.Data.GetProperty("visibility").GetString(),
            copy.Data.GetProperty("isOwner").GetBoolean()));
        Assert.Equal(2, copy.Data.GetProperty("widgets").GetArrayLength());
        Assert.Equal("NOT_FOUND", (await analyst.Get($"/api/v1/rpt/dashboards/{copy.Id}")).ErrorCode);   // the copy is private to its new owner
        Assert.Equal("FORBIDDEN", (await noLead.Post($"/api/v1/rpt/dashboards/{dash.Id}/duplicate", new { })).ErrorCode);   // no rpt.report.manage

        // ------------------------------------------------------------------ CSV export per widget (viewer scope, rpt.report.export, audited)
        var (status, bytes, _) = await analyst.GetRaw($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/export.csv?projectId={p1}");
        Assert.Equal(Ok, status);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["Nguồn,Số lead", "Facebook,1", "Zalo,1"], lines);   // tenant catalogue labels in files (ADR-084)
        Assert.Equal(HttpStatusCode.Forbidden, (await scoped.GetRaw($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{w0}/export.csv")).Status);

        // ------------------------------------------------------------------ home choice
        Assert.Equal(JsonValueKind.Null, (await TenantScenario.Ok(scoped.Get("/api/v1/rpt/dashboards/home"), Ok)).Data.GetProperty("dashboardId").ValueKind);
        await TenantScenario.Ok(scoped.Put("/api/v1/rpt/dashboards/home", new { dashboardId = dash.Id }), Ok);
        Assert.Equal(dash.Id, (await TenantScenario.Ok(scoped.Get("/api/v1/rpt/dashboards/home"), Ok)).Data.GetProperty("dashboardId").GetInt64());
        Assert.True((await TenantScenario.Ok(scoped.Get($"/api/v1/rpt/dashboards/{dash.Id}"), Ok)).Data.GetProperty("isHome").GetBoolean());
        Assert.Equal("NOT_FOUND", (await noLead.Put("/api/v1/rpt/dashboards/home", new { dashboardId = copy.Id })).ErrorCode);   // someone's private one

        // ------------------------------------------------------------------ templates: only the widgets whose dataset the caller may read
        var templates = (await TenantScenario.Ok(scoped.Get("/api/v1/rpt/dashboards/templates"), Ok)).Data.EnumerateArray()
            .ToDictionary(x => x.GetProperty("code").GetString()!, x => x.GetProperty("availableWidgetCount").GetInt32());
        Assert.Equal(0, templates["SALES"]);
        Assert.True(templates["MARKETING"] > 0);
        Assert.Equal("RPT_TEMPLATE_NO_DATASET", (await scoped.Post("/api/v1/rpt/dashboards/from-template", new { templateCode = "SALES" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await scoped.Post("/api/v1/rpt/dashboards/from-template", new { templateCode = "NOPE" })).ErrorCode);
        var mkt = await TenantScenario.Ok(scoped.Post("/api/v1/rpt/dashboards/from-template", new { templateCode = "MARKETING" }), Created);
        Assert.Equal(("Marketing & lead", "MARKETING", templates["MARKETING"]), (mkt.Data.GetProperty("name").GetString(),
            mkt.Data.GetProperty("templateCode").GetString(), mkt.Data.GetProperty("widgets").GetArrayLength()));
        var mkt2 = await TenantScenario.Ok(scoped.Post("/api/v1/rpt/dashboards/from-template", new { templateCode = "MARKETING" }), Created);
        Assert.Equal("Marketing & lead (2)", mkt2.Data.GetProperty("name").GetString());
        foreach (var w in mkt.Data.GetProperty("widgets").EnumerateArray())
            await TenantScenario.Ok(scoped.Get($"/api/v1/rpt/dashboards/{mkt.Id}/widgets/{w.GetProperty("id").GetInt64()}/data"), Ok);

        // every template compiles and runs for a user who may read every dataset
        var bi = await UserAsync(t, "dash_all", await RoleAsync(t, "DASH_ALL", "prop.property.view", "sal.transaction.view", "ctr.contract.view",
            "col.schedule.view", "pay.receipt.view", "crm.lead.view", "rpt.report.view", "rpt.report.manage"), all);
        foreach (var code in new[] { "SALES", "COLLECTION", "INVENTORY", "MARKETING" })
        {
            var d = await TenantScenario.Ok(bi.Post("/api/v1/rpt/dashboards/from-template", new { templateCode = code }), Created);
            Assert.True(d.Data.GetProperty("widgets").GetArrayLength() >= 6);
            foreach (var w in d.Data.GetProperty("widgets").EnumerateArray())
                await TenantScenario.Ok(bi.Get($"/api/v1/rpt/dashboards/{d.Id}/widgets/{w.GetProperty("id").GetInt64()}/data?from=2020-01-01&to=2030-12-31&projectId={p1}"), Ok);
        }

        // ------------------------------------------------------------------ soft delete by the owner; audit trail
        dash = await TenantScenario.Ok(analyst.Get($"/api/v1/rpt/dashboards/{dash.Id}"), Ok);
        await TenantScenario.Ok(analyst.Delete($"/api/v1/rpt/dashboards/{dash.Id}?rowVersion={Uri.EscapeDataString(dash.Data.GetProperty("rowVersion").GetString()!)}"), Ok);
        Assert.Equal("NOT_FOUND", (await scoped.Get($"/api/v1/rpt/dashboards/{dash.Id}")).ErrorCode);
        Assert.Equal(JsonValueKind.Null, (await TenantScenario.Ok(scoped.Get("/api/v1/rpt/dashboards/home"), Ok)).Data.GetProperty("dashboardId").ValueKind);
        await using (var sys = new SqlConnection(db.SystemConnectionString))
        {
            await sys.OpenAsync();
            await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
            var actions = (await sys.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE EntityName = 'rpt.Dashboard' AND EntityId = @Id ORDER BY Id",
                new { dash.Id })).ToList();
            Assert.Equal(["CREATE", "UPDATE", "EXPORT", "DELETE"], actions);
        }

        // ------------------------------------------------------------------ another tenant never sees it
        var other = await TenantScenario.CreateAsync(db, Api);
        var stranger = await UserAsync(other, "dash_owner", await RoleAsync(other, "DASH_X", "crm.lead.view", "rpt.report.view"),
            new { v = 1, legalEntityIds = new[] { other.LegalEntityId } });
        Assert.Empty((await TenantScenario.Ok(stranger.Get("/api/v1/rpt/dashboards"), Ok)).Data.EnumerateArray());
        Assert.Equal("NOT_FOUND", (await stranger.Get($"/api/v1/rpt/dashboards/{mkt.Id}")).ErrorCode);
    }
}
