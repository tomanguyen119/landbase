using System.Net;
using System.Text;
using System.Text.Json;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-102 plans / targets: a versioned plan approved through workflow TARGET_PLAN (never by its author), then "vs target" on the executive dashboard,
/// on a dynamic-dashboard KPI widget and in the Report Studio achievement view; a new version supersedes the old one; overlapping approved targets
/// are refused; permissions (403, hidden comparison without rpt.target.view) and RLS (another tenant gets 404).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class TargetPlanTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private static async Task ApproveAsync(ApiUser approver, long planId)
    {
        var inbox = await TenantScenario.Ok(approver.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("documentType").GetString() == "TARGET_PLAN" && x.GetProperty("documentId").GetInt64() == planId);
        await TenantScenario.Ok(approver.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action = "APPROVE" }), Ok);
    }

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static JsonElement Kpi(ApiUser.Result d, string code) =>
        d.Data.GetProperty("kpis").EnumerateArray().Single(k => k.GetProperty("code").GetString() == code);

    [SkippableFact]
    public async Task Approved_targets_show_plan_vs_actual_on_dashboards_and_studio()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var planner = await UserAsync(t, "tgt_planner", await RoleAsync(t, "TGT_PLANNER", "prj.project.view", "prj.project.create", "crm.lead.view",
            "crm.lead.create", "rpt.dashboard.view", "rpt.report.view", "rpt.report.manage", "rpt.target.view", "rpt.target.manage"));
        var approverRole = await RoleAsync(t, "TGT_APPROVER", "rpt.target.view", "rpt.target.approve");
        var approver = await UserAsync(t, "tgt_approver", approverRole);
        var blind = await UserAsync(t, "tgt_blind", await RoleAsync(t, "TGT_BLIND", "crm.lead.view", "rpt.dashboard.view", "rpt.report.view"));
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "TGTPLAN", workflowName = "Duyệt kế hoạch chỉ tiêu",
            documentType = "TARGET_PLAN", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Ban điều hành", approvalMode = "ANY", approverType = "ROLE", approverRoleId = approverRole } } }), Created);

        var p1 = (await TenantScenario.Ok(planner.Post("/api/v1/prj/projects", new { projectCode = "KH1", projectName = "Dự án kế hoạch 1",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        for (var i = 1; i <= 3; i++)
            await TenantScenario.Ok(planner.Post("/api/v1/crm/leads", new { projectId = p1, fullName = $"Khách KH {i}", phone = $"0904 000 00{i}",
                sourceChannel = "FACEBOOK" }), Created);

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var from = new DateOnly(today.Year, today.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var month = from.ToString("yyyy-MM");
        var range = $"from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}";

        // ------------------------------------------------------------------ plan v1 (validation, permission)
        object Line(string metric, long? projectId, decimal value, string? period = null) =>
            new { metricCode = metric, projectId, departmentId = (long?)null, agencyPartnerId = (long?)null, period = period ?? month, targetValue = value };
        var body = new { legalEntityId = t.LegalEntityId, planCode = "KH-NAM", title = "Kế hoạch kinh doanh", periodType = "MONTH", note = (string?)null,
            lines = new[] { Line("CRM_LEADS_NEW", null, 4m), Line("CRM_LEADS_NEW", p1, 2m) }, rowVersion = (string?)null };
        Assert.Equal("VALIDATION_ERROR", (await planner.Post("/api/v1/rpt/targets/plans", body with { lines = new[] { Line("INV_UNITS_TOTAL", null, 1m) } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await planner.Post("/api/v1/rpt/targets/plans", body with { lines = new[] { Line("CRM_LEADS_NEW", null, 1m, "2027-Q1") } })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await approver.Post("/api/v1/rpt/targets/plans", body)).ErrorCode);
        var plan = await TenantScenario.Ok(planner.Post("/api/v1/rpt/targets/plans", body), Created);
        Assert.Equal(("DRAFT", 1, 2), (plan.Data.GetProperty("status").GetString(), plan.Data.GetProperty("versionNo").GetInt32(),
            plan.Data.GetProperty("lines").GetArrayLength()));

        // Not approved yet ⇒ no target on the dashboard.
        var dash = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/dashboard?{range}"), Ok);
        Assert.Equal("NO_TARGET", Kpi(dash, "CRM_LEADS_NEW").GetProperty("target").GetProperty("status").GetString());

        plan = await TenantScenario.Ok(planner.Post($"/api/v1/rpt/targets/plans/{plan.Id}/submit", new { rowVersion = Rv(plan) }), Ok);
        Assert.Equal("PENDING_APPROVAL", plan.Data.GetProperty("status").GetString());
        await ApproveAsync(approver, plan.Id);
        plan = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/targets/plans/{plan.Id}"), Ok);
        Assert.Equal("APPROVED", plan.Data.GetProperty("status").GetString());
        Assert.Equal("RPT_TARGET_LOCKED", (await planner.Put($"/api/v1/rpt/targets/plans/{plan.Id}", body with { rowVersion = Rv(plan) })).ErrorCode);

        // ------------------------------------------------------------------ executive dashboard
        dash = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/dashboard?{range}"), Ok);
        var tg = Kpi(dash, "CRM_LEADS_NEW").GetProperty("target");
        Assert.Equal(("OK", 4m, 3m, 75m, -1m), (tg.GetProperty("status").GetString(), tg.GetProperty("target").GetDecimal(), tg.GetProperty("actual").GetDecimal(),
            tg.GetProperty("achievementPct").GetDecimal(), tg.GetProperty("variance").GetDecimal()));
        dash = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/dashboard?{range}&projectId={p1}"), Ok);
        Assert.Equal(2m, Kpi(dash, "CRM_LEADS_NEW").GetProperty("target").GetProperty("target").GetDecimal());
        dash = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/dashboard?from={from:yyyy-MM-dd}&to={from.AddDays(9):yyyy-MM-dd}"), Ok);
        Assert.Equal("PERIOD_MISMATCH", Kpi(dash, "CRM_LEADS_NEW").GetProperty("target").GetProperty("status").GetString());   // no pro-rating
        dash = await TenantScenario.Ok(blind.Get($"/api/v1/rpt/dashboard?{range}"), Ok);
        Assert.Equal(JsonValueKind.Null, Kpi(dash, "CRM_LEADS_NEW").GetProperty("target").ValueKind);   // no rpt.target.view

        // ------------------------------------------------------------------ dynamic dashboard KPI widget
        object Widget(string targetMetric) => new
        {
            title = "Lead mới vs kế hoạch", type = "KPI", savedReportId = (long?)null,
            query = new { dataset = "LEADS", dimensions = Array.Empty<string>(), measures = new[] { new { column = "Id", agg = "count" } },
                filters = Array.Empty<object>(), sort = Array.Empty<object>(), limit = 100 },
            visual = new { targetMetric }, x = 0, y = 0, w = 4, h = 3,
        };
        Assert.Equal("VALIDATION_ERROR", (await planner.Post("/api/v1/rpt/dashboards", new { name = "Sai", visibility = "PRIVATE",
            widgets = new[] { Widget("SAL_CONTRACT_VALUE") } })).ErrorCode);   // the metric belongs to another dataset
        var d = await TenantScenario.Ok(planner.Post("/api/v1/rpt/dashboards", new { name = "Kế hoạch lead", visibility = "PRIVATE",
            widgets = new[] { Widget("CRM_LEADS_NEW") } }), Created);
        var wid = d.Data.GetProperty("widgets")[0].GetProperty("id").GetInt64();
        var data = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/dashboards/{d.Id}/widgets/{wid}/data?{range}"), Ok);
        Assert.Equal(("OK", 4m, 3m), (data.Data.GetProperty("target").GetProperty("status").GetString(),
            data.Data.GetProperty("target").GetProperty("target").GetDecimal(), data.Data.GetProperty("target").GetProperty("actual").GetDecimal()));
        data = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/dashboards/{d.Id}/widgets/{wid}/data"), Ok);
        Assert.Equal("NO_DATE_RANGE", data.Data.GetProperty("target").GetProperty("status").GetString());

        // ------------------------------------------------------------------ Report Studio achievement
        var ach = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/targets/achievement?metric=CRM_LEADS_NEW&periodType=MONTH&{range}"), Ok);
        Assert.Equal(("OK", 75m), (ach.Data.GetProperty("total").GetProperty("status").GetString(),
            ach.Data.GetProperty("total").GetProperty("achievementPct").GetDecimal()));
        Assert.Equal(HttpStatusCode.Forbidden, (await blind.Get($"/api/v1/rpt/targets/achievement?metric=CRM_LEADS_NEW&periodType=MONTH&{range}")).Status);

        // ------------------------------------------------------------------ overlap, new version, supersede
        var other = await TenantScenario.Ok(planner.Post("/api/v1/rpt/targets/plans", body with { planCode = "KH-KHAC",
            lines = new[] { Line("CRM_LEADS_NEW", null, 9m) } }), Created);
        Assert.Equal("RPT_TARGET_OVERLAP", (await planner.Post($"/api/v1/rpt/targets/plans/{other.Id}/submit", new { rowVersion = Rv(other) })).ErrorCode);
        var v2 = await TenantScenario.Ok(planner.Post($"/api/v1/rpt/targets/plans/{plan.Id}/new-version"), Created);
        Assert.Equal(2, v2.Data.GetProperty("versionNo").GetInt32());
        Assert.Equal("RPT_TARGET_VERSION_OPEN", (await planner.Post($"/api/v1/rpt/targets/plans/{plan.Id}/new-version")).ErrorCode);
        v2 = await TenantScenario.Ok(planner.Put($"/api/v1/rpt/targets/plans/{v2.Id}", body with { title = "Kế hoạch điều chỉnh",
            lines = new[] { Line("CRM_LEADS_NEW", null, 6m) }, rowVersion = Rv(v2) }), Ok);
        v2 = await TenantScenario.Ok(planner.Post($"/api/v1/rpt/targets/plans/{v2.Id}/submit", new { rowVersion = Rv(v2) }), Ok);
        await ApproveAsync(approver, v2.Id);
        Assert.Equal("SUPERSEDED", (await TenantScenario.Ok(planner.Get($"/api/v1/rpt/targets/plans/{plan.Id}"), Ok)).Data.GetProperty("status").GetString());
        dash = await TenantScenario.Ok(planner.Get($"/api/v1/rpt/dashboard?{range}"), Ok);
        Assert.Equal(6m, Kpi(dash, "CRM_LEADS_NEW").GetProperty("target").GetProperty("target").GetDecimal());

        // ------------------------------------------------------------------ import (rows only, nothing stored)
        var csv = Encoding.UTF8.GetBytes($"Mã chỉ số;Kỳ;Giá trị;Mã dự án\nCRM_LEADS_NEW;{month};10;KH1\nSAL_CONTRACT_VALUE;{month};1.500.000.000;\nXYZ;{month};1;\n");
        var imp = await TenantScenario.Ok(planner.Upload("/api/v1/rpt/targets/import", "kehoach.csv", csv,
            new Dictionary<string, string> { ["periodType"] = "MONTH", ["legalEntityId"] = t.LegalEntityId.ToString() }), Ok);
        Assert.Equal(2, imp.Data.GetProperty("lines").GetArrayLength());
        Assert.Equal(p1, imp.Data.GetProperty("lines")[0].GetProperty("projectId").GetInt64());
        Assert.Equal("METRIC", imp.Data.GetProperty("errors")[0].GetProperty("code").GetString());

        // ------------------------------------------------------------------ RLS
        var t2 = await TenantScenario.CreateAsync(db, Api);
        var stranger = await UserAsync(t2, "tgt_stranger", await RoleAsync(t2, "TGT_VIEW", "rpt.target.view"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/rpt/targets/plans/{plan.Id}")).Status);
        Assert.Equal(0, (await TenantScenario.Ok(stranger.Get("/api/v1/rpt/targets/plans"), Ok)).Data.GetArrayLength());
    }
}
