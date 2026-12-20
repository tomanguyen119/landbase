using System.Net;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// M19 Report Studio slice 1 (ADR-073): queries only over the code-defined datasets and their whitelisted columns (anything else is a 400), within
/// the caller's project scope of the dataset's source permission, at most 5000 rows; saved reports edited / deleted only by their owner, shared
/// ones visible to holders of the dataset permission; CSV export UTF-8 with BOM, audited.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class StudioTests(SqlFixture db)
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

    private static Dictionary<string, long> Counts(ApiUser.Result r) => r.Data.GetProperty("rows").EnumerateArray()
        .ToDictionary(x => $"{(x[0].ValueKind == System.Text.Json.JsonValueKind.Null ? "-" : x[0].GetInt64().ToString())}|{x[1].GetString()}",
            x => x[2].GetInt64());

    [SkippableFact]
    public async Task Report_studio_whitelists_scopes_saves_and_exports()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var analystRole = await RoleAsync(t, "BI_ANALYST", "prj.project.view", "prj.project.create", "crm.lead.view", "crm.lead.create",
            "rpt.report.view", "rpt.report.manage", "rpt.report.export");
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var analyst = await UserAsync(t, "analyst", analystRole, all);

        var p1 = (await TenantScenario.Ok(analyst.Post("/api/v1/prj/projects", new { projectCode = "BI1", projectName = "Dự án BI 1",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var p2 = (await TenantScenario.Ok(analyst.Post("/api/v1/prj/projects", new { projectCode = "BI2", projectName = "Dự án BI 2",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var n = 0;
        foreach (var (project, channel) in new (long?, string)[] { (p1, "FACEBOOK"), (p1, "FACEBOOK"), (p1, "ZALO"), (p2, "FACEBOOK"), (null, "HOTLINE") })
            await TenantScenario.Ok(analyst.Post("/api/v1/crm/leads", new { projectId = project, fullName = $"Khách BI {++n}",
                phone = $"0902 000 00{n}", sourceChannel = channel }), Created);

        // ------------------------------------------------------------------ catalogue and query
        var datasets = (await TenantScenario.Ok(analyst.Get("/api/v1/rpt/studio/datasets"), Ok)).Data.EnumerateArray()
            .Select(d => d.GetProperty("code").GetString()!).ToList();
        Assert.Equal(["LEADS"], datasets);   // only the dataset whose source permission is held

        var query = new { dataset = "LEADS", dimensions = new[] { "ProjectId", "SourceChannel" }, measures = new[] { new { column = "Id", agg = "count" } },
            filters = Array.Empty<object>(), sort = new[] { new { key = "count_Id", dir = "desc" } }, limit = 100 };
        var res = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/query", query), Ok);
        var counts = Counts(res);
        Assert.Equal(new Dictionary<string, long> { [$"{p1}|FACEBOOK"] = 2, [$"{p1}|ZALO"] = 1, [$"{p2}|FACEBOOK"] = 1 }, counts);
        // the lead without a project is left out for a scope that is not "all projects" – the dashboard rule (ADR-025)
        Assert.Equal(2, res.Data.GetProperty("rows")[0][2].GetInt64());   // sorted by count desc
        Assert.Equal("Số lead", res.Data.GetProperty("columns")[2].GetProperty("label").GetString());

        var filtered = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/query", query with {
            filters = new object[] { new { column = "SourceChannel", op = "in", value = new[] { "FACEBOOK" } }, new { column = "ProjectId", op = "eq", value = p1 } } }), Ok);
        Assert.Equal(new Dictionary<string, long> { [$"{p1}|FACEBOOK"] = 2 }, Counts(filtered));
        var total = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/query", new { dataset = "LEADS", measures = new[] { new { column = "Id", agg = "count" } },
            filters = new[] { new { column = "CreatedMonth", op = "gte", value = "2020-01" } } }), Ok);
        Assert.Equal(4, total.Data.GetProperty("rows")[0][0].GetInt64());

        // ------------------------------------------------------------------ whitelist: unknown dataset / column / aggregation / operator ⇒ 400
        async Task Bad(object body)
        {
            var r = await analyst.Post("/api/v1/rpt/studio/query", body);
            Assert.Equal((HttpStatusCode.BadRequest, "VALIDATION_ERROR"), (r.Status, r.ErrorCode));
        }
        await Bad(query with { dataset = "crm.Lead" });
        await Bad(query with { dimensions = new[] { "FullName" } });
        await Bad(query with { dimensions = new[] { "ProjectId; DROP TABLE rpt.SavedReport --" } });
        await Bad(query with { measures = new[] { new { column = "Id", agg = "sum" } } });
        await Bad(query with { measures = new[] { new { column = "Id", agg = "max" } } });
        await Bad(query with { measures = new[] { new { column = "SourceChannel", agg = "count" } } });
        await Bad(query with { filters = new object[] { new { column = "SourceChannel", op = "like", value = "F%" } } });
        await Bad(query with { filters = new object[] { new { column = "Status", op = "eq", value = "RADIO" } } });   // lead source is a tenant catalogue (ADR-082): any code; status stays fixed
        await Bad(query with { filters = new object[] { new { column = "ProjectId", op = "contains", value = "1" } } });
        await Bad(query with { filters = new object[] { new { column = "CreatedDate", op = "between", value = new[] { "2026-01-01" } } } });
        await Bad(query with { sort = new[] { new { key = "Status", dir = "asc" } } });
        await Bad(query with { limit = 5001 });
        await Bad(query with { limit = 0 });
        await Bad(new { dataset = "LEADS" });
        var limited = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/query", query with { limit = 2 }), Ok);
        Assert.Equal((2, true), (limited.Data.GetProperty("rowCount").GetInt32(), limited.Data.GetProperty("truncated").GetBoolean()));

        // ------------------------------------------------------------------ per-dataset permission and data scope
        Assert.Equal("FORBIDDEN", (await analyst.Post("/api/v1/rpt/studio/query", query with { dataset = "INVENTORY",
            dimensions = new[] { "SalesStatus" } })).ErrorCode);
        var scopedRole = await RoleAsync(t, "BI_P1", "prj.project.view", "crm.lead.view", "rpt.report.view", "rpt.report.manage");
        var scoped = await UserAsync(t, "bi_p1", scopedRole, new { v = 1, projectIds = new[] { p1 } });
        Assert.Equal(new Dictionary<string, long> { [$"{p1}|FACEBOOK"] = 2, [$"{p1}|ZALO"] = 1 },
            Counts(await TenantScenario.Ok(scoped.Post("/api/v1/rpt/studio/query", query), Ok)));
        var noData = await UserAsync(t, "bi_nolead", await RoleAsync(t, "BI_NOLEAD", "rpt.report.view"), all);
        Assert.Empty((await TenantScenario.Ok(noData.Get("/api/v1/rpt/studio/datasets"), Ok)).Data.EnumerateArray());
        Assert.Equal("FORBIDDEN", (await noData.Post("/api/v1/rpt/studio/query", query)).ErrorCode);
        var leadOnly = await UserAsync(t, "lead_only", await RoleAsync(t, "LEAD_ONLY", "crm.lead.view"), all);
        Assert.Equal("FORBIDDEN", (await leadOnly.Post("/api/v1/rpt/studio/query", query)).ErrorCode);   // no rpt.report.view

        // ------------------------------------------------------------------ saved reports: owner rules, sharing
        var body = new { name = "Lead theo nguồn", description = (string?)"Theo dự án và kênh", visibility = "PRIVATE", query = (object)query,
            rowVersion = (string?)null };
        var saved = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/reports", body), Created);
        Assert.Equal(("LEADS", true), (saved.Data.GetProperty("dataset").GetString(), saved.Data.GetProperty("isOwner").GetBoolean()));
        Assert.Equal("count", saved.Data.GetProperty("definition").GetProperty("measures")[0].GetProperty("agg").GetString());
        Assert.Equal("RPT_REPORT_EXISTS", (await analyst.Post("/api/v1/rpt/studio/reports", body)).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await analyst.Post("/api/v1/rpt/studio/reports", body with { name = "Sai", query = query with {
            measures = new[] { new { column = "Amount", agg = "sum" } } } })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await noData.Post("/api/v1/rpt/studio/reports", body with { name = "Không quyền" })).ErrorCode);

        Assert.Equal("NOT_FOUND", (await scoped.Get($"/api/v1/rpt/studio/reports/{saved.Id}")).ErrorCode);   // private
        Assert.Empty((await TenantScenario.Ok(scoped.Get("/api/v1/rpt/studio/reports"), Ok)).Data.EnumerateArray());
        var rv = saved.Data.GetProperty("rowVersion").GetString();
        saved = await TenantScenario.Ok(analyst.Put($"/api/v1/rpt/studio/reports/{saved.Id}", body with { visibility = "SHARED", rowVersion = rv }), Ok);
        Assert.Equal("SHARED", saved.Data.GetProperty("visibility").GetString());
        var seen = await TenantScenario.Ok(scoped.Get($"/api/v1/rpt/studio/reports/{saved.Id}"), Ok);
        Assert.False(seen.Data.GetProperty("isOwner").GetBoolean());
        Assert.Single((await TenantScenario.Ok(scoped.Get("/api/v1/rpt/studio/reports"), Ok)).Data.EnumerateArray());
        Assert.Equal("NOT_FOUND", (await noData.Get($"/api/v1/rpt/studio/reports/{saved.Id}")).ErrorCode);   // no dataset permission
        Assert.Equal("RPT_REPORT_NOT_OWNER", (await scoped.Put($"/api/v1/rpt/studio/reports/{saved.Id}", body with { name = "Đổi tên",
            rowVersion = saved.Data.GetProperty("rowVersion").GetString() })).ErrorCode);
        Assert.Equal("RPT_REPORT_NOT_OWNER",
            (await scoped.Delete($"/api/v1/rpt/studio/reports/{saved.Id}?rowVersion={Uri.EscapeDataString(saved.Data.GetProperty("rowVersion").GetString()!)}")).ErrorCode);
        Assert.Equal("CONCURRENCY_CONFLICT", (await analyst.Put($"/api/v1/rpt/studio/reports/{saved.Id}", body with { rowVersion = rv })).ErrorCode);

        // ------------------------------------------------------------------ CSV export: UTF-8 BOM, labels, the exporter's own scope, audited
        var (status, bytes, _) = await analyst.GetRaw($"/api/v1/rpt/studio/reports/{saved.Id}/export.csv");
        Assert.Equal(Ok, status);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Dự án,Nguồn,Số lead", lines[0]);
        Assert.Equal($"{p1},Facebook,2", lines[1]);   // catalogue label in files (ADR-084)
        Assert.Equal(4, lines.Length);
        Assert.Equal(HttpStatusCode.Forbidden, (await scoped.GetRaw($"/api/v1/rpt/studio/reports/{saved.Id}/export.csv")).Status);   // no rpt.report.export
        await using (var sys = new SqlConnection(db.SystemConnectionString))
        {
            await sys.OpenAsync();
            await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
            var actions = (await sys.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE EntityName = 'rpt.SavedReport' AND EntityId = @Id ORDER BY Id",
                new { saved.Id })).ToList();
            Assert.Equal(["CREATE", "UPDATE", "EXPORT"], actions);
        }

        // ------------------------------------------------------------------ soft delete by the owner
        await TenantScenario.Ok(analyst.Delete($"/api/v1/rpt/studio/reports/{saved.Id}?rowVersion={Uri.EscapeDataString(saved.Data.GetProperty("rowVersion").GetString()!)}"), Ok);
        Assert.Equal("NOT_FOUND", (await analyst.Get($"/api/v1/rpt/studio/reports/{saved.Id}")).ErrorCode);
        Assert.Empty((await TenantScenario.Ok(scoped.Get("/api/v1/rpt/studio/reports"), Ok)).Data.EnumerateArray());
        // the name is free again after the delete
        await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/reports", body), Created);

        // ------------------------------------------------------------------ another tenant never sees the report
        var other = await TenantScenario.CreateAsync(db, Api);
        var stranger = await UserAsync(other, "analyst", await RoleAsync(other, "BI_ANALYST", "crm.lead.view", "rpt.report.view"),
            new { v = 1, legalEntityIds = new[] { other.LegalEntityId } });
        Assert.Empty((await TenantScenario.Ok(stranger.Get("/api/v1/rpt/studio/reports"), Ok)).Data.EnumerateArray());
        Assert.Empty((await TenantScenario.Ok(stranger.Post("/api/v1/rpt/studio/query", query), Ok)).Data.GetProperty("rows").EnumerateArray());
    }
}
