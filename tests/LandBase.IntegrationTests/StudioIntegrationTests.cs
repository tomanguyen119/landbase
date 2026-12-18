using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-084: Report Studio integration – custom fields as typed columns (never sensitive ones, values only next to rows the viewer may see),
/// tenant catalogue labels in results and files, the agency commission dataset within the agy.commission.view scope, KPI vs the previous period.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class StudioIntegrationTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private const string Defs = "/api/v1/core/custom-fields/definitions";

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserAsync(TenantScenario t, string name, object scope, params long[] roleIds)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        foreach (var roleId in roleIds)
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId, scope }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return (u, id);
    }

    private async Task<long> TenantIdAsync(TenantScenario t)
    {
        await using var c = new SqlConnection(db.AdminDbConnectionString);
        return await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
    }

    private static async Task<long> ProjectAsync(ApiUser u, string code) =>
        (await TenantScenario.Ok(u.Post("/api/v1/prj/projects", new { projectCode = code, projectName = "Dự án " + code,
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;

    private static async Task<ApiUser.Result> Query(ApiUser u, object body) => await TenantScenario.Ok(u.Post("/api/v1/rpt/studio/query", body), Ok);

    private static string Key(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null => "-",
        JsonValueKind.Number => e.GetDecimal().ToString(CultureInfo.InvariantCulture),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => e.ToString(),
    };

    /// <summary>All columns but the last joined by "|" → the last column.</summary>
    private static Dictionary<string, decimal> Rows(ApiUser.Result r) => r.Data.GetProperty("rows").EnumerateArray()
        .ToDictionary(x => string.Join("|", x.EnumerateArray().SkipLast(1).Select(Key)), x => x.EnumerateArray().Last().GetDecimal());

    private static string? Label(ApiUser.Result r, string column, string code) =>
        r.Data.TryGetProperty("labels", out var l) && l.ValueKind == JsonValueKind.Object && l.TryGetProperty(column, out var m)
        && m.TryGetProperty(code, out var v) ? v.GetString() : null;

    private static List<string> Columns(ApiUser.Result datasets, string code) => datasets.Data.EnumerateArray()
        .Single(d => d.GetProperty("code").GetString() == code).GetProperty("columns").EnumerateArray()
        .Select(c => c.GetProperty("key").GetString()!).ToList();

    [SkippableFact]
    public async Task Studio_custom_field_columns_exclude_sensitive_fields_respect_scope_and_show_catalogue_labels()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var analystRole = await RoleAsync(t, "BI_CF", "prj.project.view", "prj.project.create", "prj.project.update", "crm.lead.view", "crm.lead.create",
            "crm.lead.update", "rpt.report.view", "rpt.report.manage", "rpt.report.export");
        var sensitiveRole = await RoleAsync(t, "CF_SENS", "core.customfield.sensitive.view");
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var (analyst, analystId) = await UserAsync(t, "cfanalyst", all, analystRole, sensitiveRole);
        var p1 = await ProjectAsync(analyst, "CFR1");
        var p2 = await ProjectAsync(analyst, "CFR2");

        // Definitions: SELECT, MONEY, USER and a SENSITIVE money field on leads; a text field on projects.
        var admin = t.Admin;
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "LEAD", processingPurpose = "Kiểm thử", fieldCode = "MUC_QUAN_TAM", label = "Mức quan tâm", dataType = "SELECT",
            options = new[] { new { code = "CAO", label = "Cao" }, new { code = "THAP", label = "Thấp" } } }), Created);
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "LEAD", processingPurpose = "Kiểm thử", fieldCode = "NGAN_SACH", label = "Ngân sách dự kiến", dataType = "MONEY" }), Created);
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "LEAD", processingPurpose = "Kiểm thử", fieldCode = "NGUOI_GIOI_THIEU", label = "Người giới thiệu", dataType = "USER" }), Created);
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "LEAD", processingPurpose = "Kiểm thử", fieldCode = "THU_NHAP", label = "Thu nhập tháng", dataType = "MONEY",
            isSensitive = true }), Created);
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "PROJECT", processingPurpose = "Kiểm thử", fieldCode = "CHU_DAU_TU_PHU", label = "Chủ đầu tư thứ cấp", dataType = "TEXT" }), Created);

        // Leads: p1 FACEBOOK ×2 (CAO 2 bn / THAP 1 bn), p2 FACEBOOK (CAO 5 bn).
        var leads = new List<long>();
        var n = 0;
        foreach (var project in new[] { p1, p1, p2 })
            leads.Add((await TenantScenario.Ok(analyst.Post("/api/v1/crm/leads", new { projectId = project, fullName = $"Khách CF {++n}",
                phone = $"0903 000 00{n}", sourceChannel = "FACEBOOK" }), Created)).Id);
        async Task Values(string type, long id, object values) =>
            await TenantScenario.Ok(analyst.Put($"/api/v1/core/custom-fields/values/{type}/{id}", new { values }), Ok);
        await Values("LEAD", leads[0], new { MUC_QUAN_TAM = "CAO", NGAN_SACH = 2_000_000_000m, NGUOI_GIOI_THIEU = analystId, THU_NHAP = 90_000_000m });
        await Values("LEAD", leads[1], new { MUC_QUAN_TAM = "THAP", NGAN_SACH = 1_000_000_000m, THU_NHAP = 50_000_000m });
        await Values("LEAD", leads[2], new { MUC_QUAN_TAM = "CAO", NGAN_SACH = 5_000_000_000m });
        await Values("PROJECT", p1, new { CHU_DAU_TU_PHU = "Công ty Phụ A" });
        await Values("PROJECT", p2, new { CHU_DAU_TU_PHU = "Công ty Phụ B" });

        // The tenant relabels the lead source FACEBOOK (catalogue, ADR-082).
        var sources = await TenantScenario.Ok(admin.Get("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items"), Ok);
        var fb = sources.Data.EnumerateArray().Single(i => i.GetProperty("code").GetString() == "FACEBOOK");
        await TenantScenario.Ok(admin.Put($"/api/v1/core/catalogues/items/{fb.GetProperty("id").GetInt64()}", new { label = "Quảng cáo Facebook",
            sortOrder = fb.GetProperty("sortOrder").GetInt32(), rowVersion = fb.GetProperty("rowVersion").GetString() }), Ok);

        // ------------------------------------------------------------------ catalogue: typed custom columns, never the sensitive one
        var ds = await TenantScenario.Ok(analyst.Get("/api/v1/rpt/studio/datasets"), Ok);
        var cols = Columns(ds, "LEADS");
        Assert.Contains("cf_MUC_QUAN_TAM", cols);
        Assert.Contains("cf_NGAN_SACH", cols);
        Assert.Contains("cf_NGUOI_GIOI_THIEU", cols);
        Assert.Contains("cfp_CHU_DAU_TU_PHU", cols);
        Assert.DoesNotContain("cf_THU_NHAP", cols);   // sensitive: never a column, even for a holder of core.customfield.sensitive.view
        var select = ds.Data.EnumerateArray().Single(d => d.GetProperty("code").GetString() == "LEADS").GetProperty("columns").EnumerateArray()
            .Single(c => c.GetProperty("key").GetString() == "cf_MUC_QUAN_TAM");
        Assert.Equal(("TEXT", "LEAD", "Cao"), (select.GetProperty("type").GetString(), select.GetProperty("customEntity").GetString(),
            select.GetProperty("valueLabels").GetProperty("CAO").GetString()));
        Assert.Equal("CRM_LEAD_SOURCE", ds.Data.EnumerateArray().Single(d => d.GetProperty("code").GetString() == "LEADS").GetProperty("columns")
            .EnumerateArray().Single(c => c.GetProperty("key").GetString() == "SourceChannel").GetProperty("catalogue").GetString());

        // ------------------------------------------------------------------ dimension, measure, filter; labels in the result
        var q = new
        {
            dataset = "LEADS", dimensions = new[] { "SourceChannel", "cf_MUC_QUAN_TAM" },
            measures = new[] { new { column = "Id", agg = "count" }, new { column = "cf_NGAN_SACH", agg = "sum" } },
            filters = Array.Empty<object>(), sort = Array.Empty<object>(), limit = 100,
        };
        var r = await Query(analyst, q);
        var rows = r.Data.GetProperty("rows").EnumerateArray().ToDictionary(x => $"{x[0]}|{x[1]}", x => (x[2].GetInt64(), x[3].GetDecimal()));
        Assert.Equal((2L, 7_000_000_000m), rows["FACEBOOK|CAO"]);
        Assert.Equal((1L, 1_000_000_000m), rows["FACEBOOK|THAP"]);
        Assert.Equal("Quảng cáo Facebook", Label(r, "SourceChannel", "FACEBOOK"));   // the code stays in the rows, the label comes alongside
        Assert.Equal("Cao", Label(r, "cf_MUC_QUAN_TAM", "CAO"));

        var filtered = await Query(analyst, q with { dimensions = new[] { "cfp_CHU_DAU_TU_PHU" }, measures = new[] { new { column = "Id", agg = "count" } },
            filters = new object[] { new { column = "cf_MUC_QUAN_TAM", op = "eq", value = "CAO" }, new { column = "cf_NGAN_SACH", op = "gte", value = 3_000_000_000m } } });
        Assert.Equal(new Dictionary<string, decimal> { ["Công ty Phụ B"] = 1 }, Rows(filtered));
        var byUser = await Query(analyst, q with { dimensions = new[] { "cf_NGUOI_GIOI_THIEU" }, measures = new[] { new { column = "Id", agg = "count" } } });
        Assert.Equal("cfanalyst", Label(byUser, "cf_NGUOI_GIOI_THIEU", analystId.ToString(CultureInfo.InvariantCulture)));

        async Task Bad(object body) => Assert.Equal("VALIDATION_ERROR", (await analyst.Post("/api/v1/rpt/studio/query", body)).ErrorCode);
        await Bad(q with { dimensions = new[] { "cf_THU_NHAP" } });
        await Bad(q with { filters = new object[] { new { column = "cf_THU_NHAP", op = "gte", value = 1 } } });
        await Bad(q with { filters = new object[] { new { column = "cf_MUC_QUAN_TAM", op = "eq", value = "TRUNG_BINH" } } });   // not an option
        await Bad(q with { dimensions = new[] { "cf_CHU_DAU_TU_PHU" } });   // a project field is offered only as a project attribute (cfp_)

        // ------------------------------------------------------------------ viewer scope: a p1-only user sees only p1 values; no prj.project.view ⇒ no project fields
        var scopedRole = await RoleAsync(t, "BI_CF_P1", "prj.project.view", "crm.lead.view", "rpt.report.view");
        var (scoped, _) = await UserAsync(t, "cfscoped", new { v = 1, projectIds = new[] { p1 } }, scopedRole);
        var mine = await Query(scoped, q with { dimensions = new[] { "cfp_CHU_DAU_TU_PHU", "cf_MUC_QUAN_TAM" } });
        Assert.Equal(new[] { "Công ty Phụ A|CAO", "Công ty Phụ A|THAP" },
            mine.Data.GetProperty("rows").EnumerateArray().Select(x => $"{x[0]}|{x[1]}").OrderBy(x => x).ToArray());
        var leadOnlyRole = await RoleAsync(t, "BI_CF_LEAD", "crm.lead.view", "rpt.report.view");
        var (leadOnly, _) = await UserAsync(t, "cfleadonly", all, leadOnlyRole);
        Assert.DoesNotContain("cfp_CHU_DAU_TU_PHU", Columns(await TenantScenario.Ok(leadOnly.Get("/api/v1/rpt/studio/datasets"), Ok), "LEADS"));
        Assert.Equal("VALIDATION_ERROR", (await leadOnly.Post("/api/v1/rpt/studio/query", q with { dimensions = new[] { "cfp_CHU_DAU_TU_PHU" } })).ErrorCode);

        // ------------------------------------------------------------------ list filters on projects and leads (same pattern as properties / customers)
        static long[] ListIds(ApiUser.Result r) => r.Data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Order().ToArray();
        Assert.Equal([p2], ListIds(await TenantScenario.Ok(analyst.Get($"/api/v1/prj/projects?cf.CHU_DAU_TU_PHU={Uri.EscapeDataString("Phụ B")}"), Ok)));
        Assert.Equal([leads[0], leads[2]], ListIds(await TenantScenario.Ok(analyst.Get("/api/v1/crm/leads?cf.MUC_QUAN_TAM=CAO"), Ok)));
        Assert.Equal([leads[0]], ListIds(await TenantScenario.Ok(scoped.Get("/api/v1/crm/leads?cf.MUC_QUAN_TAM=CAO"), Ok)));   // scope still applies
        Assert.Equal([leads[1]], ListIds(await TenantScenario.Ok(analyst.Get("/api/v1/crm/leads?cf.NGAN_SACH.max=1500000000"), Ok)));
        Assert.Equal("FORBIDDEN", (await scoped.Get("/api/v1/crm/leads?cf.THU_NHAP.min=1")).ErrorCode);   // sensitive filter needs the permission
        Assert.Equal("VALIDATION_ERROR", (await analyst.Get("/api/v1/crm/leads?cf.KHONG_CO=1")).ErrorCode);

        // ------------------------------------------------------------------ a field made sensitive later leaves the studio at once
        var defs = await TenantScenario.Ok(admin.Get($"{Defs}?entityType=LEAD"), Ok);
        var budget = defs.Data.EnumerateArray().Single(d => d.GetProperty("fieldCode").GetString() == "NGAN_SACH");
        await TenantScenario.Ok(admin.Put($"{Defs}/{budget.GetProperty("id").GetInt64()}", new { label = "Ngân sách dự kiến", dataType = "MONEY",
            isSensitive = true, rowVersion = budget.GetProperty("rowVersion").GetString() }), Ok);
        await Bad(q);
        Assert.DoesNotContain("cf_NGAN_SACH", Columns(await TenantScenario.Ok(analyst.Get("/api/v1/rpt/studio/datasets"), Ok), "LEADS"));

        // ------------------------------------------------------------------ files carry the labels
        var saved = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/reports", new { name = "Lead theo mức quan tâm", visibility = "PRIVATE",
            query = q with { measures = new[] { new { column = "Id", agg = "count" } } } }), Created);
        var (status, bytes, _) = await analyst.GetRaw($"/api/v1/rpt/studio/reports/{saved.Id}/export.csv");
        Assert.Equal(Ok, status);
        var csv = Encoding.UTF8.GetString(bytes);
        Assert.Contains("Quảng cáo Facebook,Cao,2", csv);
        Assert.DoesNotContain("FACEBOOK,", csv);
    }

    [SkippableFact]
    public async Task Commission_lines_dataset_is_scoped_by_the_agy_commission_view_scope()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var viewRole = await RoleAsync(t, "CM_RPT", "prj.project.view", "prj.project.create", "agy.commission.view", "rpt.report.view");
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var (whole, _) = await UserAsync(t, "cmall", new { v = 1, all = true }, viewRole);
        var p1 = await ProjectAsync(whole, "CMR1");
        var p2 = await ProjectAsync(whole, "CMR2");
        var tenantId = await TenantIdAsync(t);
        var partner = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            var agy = await c.ExecuteScalarAsync<long>("""
                INSERT agy.AgencyPartner (TenantId, PartnerCode, PartnerName, TaxCode) OUTPUT inserted.Id VALUES (@t, 'DLR', N'Đại lý Sao Mai', '0109090909');
                """, new { t = tenantId });
            await c.ExecuteAsync("""
                INSERT agy.CommissionLine (TenantId, LegalEntityId, PartnerId, TransactionId, TransactionNo, ProjectId, LineType, StageKey, LineKey, Amount,
                    BaseAmount, Status, EarnedOn, EvidenceJson)
                VALUES (@t, @le, @agy, 9001, 'GD-R1', @p1, 'STAGE', 'DEPOSIT_PAID', 'R1', 10000000, 1000000000, 'EARNED', '2026-11-05', '{}'),
                       (@t, @le, @agy, 9001, 'GD-R1', @p1, 'STAGE', 'CONTRACT_SIGNED', 'R2', 4000000, 1000000000, 'PENDING', NULL, '{}'),
                       (@t, @le, @agy, 9002, 'GD-R2', @p2, 'STAGE', 'DEPOSIT_PAID', 'R3', 20000000, 2000000000, 'EARNED', '2026-11-20', '{}');
                INSERT agy.CommissionLine (TenantId, LegalEntityId, PartnerId, LineType, PeriodKey, LineKey, Amount, Status, EarnedOn, EvidenceJson)
                VALUES (@t, @le, @agy, 'BONUS', '2026-11', 'R4', 5000000, 'EARNED', '2026-11-30', '{}');
                """, new { t = tenantId, le = t.LegalEntityId, agy, p1, p2 });
            return agy;
        });

        var q = new { dataset = "COMMISSION_LINES", dimensions = new[] { "ProjectId", "Status" },
            measures = new[] { new { column = "Amount", agg = "sum" } }, limit = 100 };
        string P(long? p) => p is { } x ? x.ToString(CultureInfo.InvariantCulture) : "-";
        Assert.Equal(new Dictionary<string, decimal> { [$"{P(p1)}|EARNED"] = 10_000_000, [$"{P(p1)}|PENDING"] = 4_000_000, [$"{P(p2)}|EARNED"] = 20_000_000,
            ["-|EARNED"] = 5_000_000 }, Rows(await Query(whole, q)));
        var byPartner = await Query(whole, new { dataset = "COMMISSION_LINES", dimensions = new[] { "PartnerName", "EarnedMonth" },
            measures = new[] { new { column = "Amount", agg = "sum" } }, filters = new[] { new { column = "Status", op = "eq", value = "EARNED" } } });
        Assert.Equal(new Dictionary<string, decimal> { ["Đại lý Sao Mai|2026-11"] = 35_000_000 }, Rows(byPartner));

        // legal-entity scope: every project of the entity, but not the bonus line without a project (it needs the "all projects" scope)
        var (leUser, _) = await UserAsync(t, "cmle", all, viewRole);
        Assert.Equal(new Dictionary<string, decimal> { [$"{P(p1)}|EARNED"] = 10_000_000, [$"{P(p1)}|PENDING"] = 4_000_000, [$"{P(p2)}|EARNED"] = 20_000_000 },
            Rows(await Query(leUser, q)));
        // project scope: p1 only, and not the bonus line without a project (same rule as the other datasets)
        var (p1User, _) = await UserAsync(t, "cmp1", new { v = 1, projectIds = new[] { p1 } }, viewRole);
        Assert.Equal(new Dictionary<string, decimal> { [$"{P(p1)}|EARNED"] = 10_000_000, [$"{P(p1)}|PENDING"] = 4_000_000 }, Rows(await Query(p1User, q)));
        // an assignment narrowed to agency partners is not anchored for project data yet: it reaches nothing (fail closed, never wider)
        var (agencyScoped, _) = await UserAsync(t, "cmagy", new { v = 1, agencyPartnerIds = new[] { partner } }, viewRole);
        Assert.Empty((await Query(agencyScoped, q)).Data.GetProperty("rows").EnumerateArray());
        // without agy.commission.view: not offered, refused
        var (noCommission, _) = await UserAsync(t, "cmnone", all, await RoleAsync(t, "CM_NONE", "prj.project.view", "rpt.report.view"));
        Assert.DoesNotContain((await TenantScenario.Ok(noCommission.Get("/api/v1/rpt/studio/datasets"), Ok)).Data.EnumerateArray(),
            d => d.GetProperty("code").GetString() == "COMMISSION_LINES");
        Assert.Equal("FORBIDDEN", (await noCommission.Post("/api/v1/rpt/studio/query", q)).ErrorCode);
    }

    [SkippableFact]
    public async Task Kpi_widget_compares_with_the_previous_period_of_the_same_length()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var role = await RoleAsync(t, "KPI_CMP", "prj.project.view", "prj.project.create", "crm.lead.view", "crm.lead.create", "prop.property.view",
            "rpt.report.view", "rpt.report.manage");
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var (u, _) = await UserAsync(t, "kpicmp", all, role);
        var p1 = await ProjectAsync(u, "KPC1");
        var ids = new List<long>();
        for (var i = 1; i <= 5; i++)
            ids.Add((await TenantScenario.Ok(u.Post("/api/v1/crm/leads", new { projectId = p1, fullName = $"Khách KPI {i}", phone = $"0904 000 00{i}",
                sourceChannel = "WEBSITE" }), Created)).Id);
        // two leads were created 10 days ago (Vietnam date), three today
        var tenantId = await TenantIdAsync(t);
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c =>
            c.ExecuteAsync("UPDATE crm.Lead SET CreatedAt = DATEADD(DAY, -10, CreatedAt) WHERE Id IN @ids", new { ids = ids.Take(2).ToArray() }));
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        object Widget(string type, object visual, string dataset = "LEADS", string[]? dims = null) => new
        {
            title = "Lead mới", type, savedReportId = (long?)null,
            query = new { dataset, dimensions = dims ?? Array.Empty<string>(), measures = new[] { new { column = "Id", agg = "count" } } },
            visual, x = 0, y = 0, w = 3, h = 2,
        };
        var kpi = Widget("KPI", new { comparePrevious = true });
        var r = await TenantScenario.Ok(u.Post("/api/v1/rpt/dashboards/preview", new { widget = kpi, from = today.AddDays(-6).ToString("yyyy-MM-dd"),
            to = today.ToString("yyyy-MM-dd") }), Ok);
        var cmp = r.Data.GetProperty("comparison");
        Assert.Equal("OK", cmp.GetProperty("status").GetString());
        Assert.Equal((3m, 2m, 50m), (cmp.GetProperty("current").GetDecimal(), cmp.GetProperty("previous").GetDecimal(), cmp.GetProperty("changePercent").GetDecimal()));
        Assert.Equal((today.AddDays(-13).ToString("yyyy-MM-dd"), today.AddDays(-7).ToString("yyyy-MM-dd")),
            (cmp.GetProperty("previousFrom").GetString(), cmp.GetProperty("previousTo").GetString()));
        Assert.True(r.Data.GetProperty("visual").GetProperty("comparePrevious").GetBoolean());

        // no date range ⇒ no comparison (only the date-range filter defines the period)
        var open = await TenantScenario.Ok(u.Post("/api/v1/rpt/dashboards/preview", new { widget = kpi, from = today.AddDays(-6).ToString("yyyy-MM-dd") }), Ok);
        Assert.Equal("NO_DATE_RANGE", open.Data.GetProperty("comparison").GetProperty("status").GetString());
        // not a KPI, a KPI with a dimension, a dataset without a date column ⇒ 400
        foreach (var w in new[] { Widget("BAR", new { comparePrevious = true }, dims: ["Status"]),
                     Widget("KPI", new { comparePrevious = true }, dims: ["CreatedMonth"]),
                     Widget("KPI", new { comparePrevious = true }, dataset: "INVENTORY") })
            Assert.Equal("VALIDATION_ERROR", (await u.Post("/api/v1/rpt/dashboards/preview", new { widget = w })).ErrorCode);
        // saved with the widget, read back
        var dash = await TenantScenario.Ok(u.Post("/api/v1/rpt/dashboards", new { name = "So kỳ", visibility = "PRIVATE", widgets = new[] { kpi } }), Created);
        var wid = dash.Data.GetProperty("widgets")[0].GetProperty("id").GetInt64();
        var data = await TenantScenario.Ok(u.Get($"/api/v1/rpt/dashboards/{dash.Id}/widgets/{wid}/data?from={today.AddDays(-6):yyyy-MM-dd}&to={today:yyyy-MM-dd}"), Ok);
        Assert.Equal(2m, data.Data.GetProperty("comparison").GetProperty("previous").GetDecimal());
    }
}
