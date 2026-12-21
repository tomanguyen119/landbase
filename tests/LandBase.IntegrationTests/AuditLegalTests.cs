using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Modules.Legal;
using LandBase.Modules.Project;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.Platform.Identity;
using LandBase.Platform.Jobs;
using LandBase.Platform.Notifications;
using LandBase.Platform.Rules;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-115 (audit A04 – legal &amp; compliance): a subdivision is never eligible for sale without the required documents AND the approved decision;
/// legally mandatory conditions cannot be waived as "not applicable" (internal steps can); the checklist is tenant configuration (kind, project
/// types); a revoked/expired document lowers the effective sales level at once and alerts; expiry alerts are sent once per milestone; the risk
/// dashboard and eligibility endpoints need their permissions.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AuditLegalTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static DateOnly TodayVn => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string Today => TodayVn.ToString("yyyy-MM-dd");

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; set; } = DateTime.UtcNow;
        public DateOnly BusinessToday => DateOnly.FromDateTime(UtcNow.AddHours(7));
        public DateOnly ToBusinessDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));
    }

    private sealed record Setup(TenantScenario T, ApiUser Clerk, ApiUser Head, ApiUser Director, ApiUser Maker, ApiUser Approver, long Project,
        long Tower, long DocType, long ExpiringType);

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserWithRoleAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private static async Task<ApiUser.Result> ApproveRuleAsync(ApiUser maker, ApiUser approver, TenantScenario t, string ruleCode, object value)
    {
        var v = await maker.Post("/api/v1/core/rules/versions", new { ruleCode, scopeLegalEntityId = t.LegalEntityId, value,
            legalReference = "Danh mục do pháp chế doanh nghiệp ban hành (test)", effectiveFrom = Today });
        if (v.Status != Created) return v;
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        return await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
    }

    private static async Task<ApiUser.Result> ActAsync(ApiUser approver, string documentType, long documentId, string action, string? comment = null)
    {
        var inbox = await TenantScenario.Ok(approver.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("documentType").GetString() == documentType && x.GetProperty("documentId").GetInt64() == documentId);
        return await approver.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action, comment });
    }

    private static JsonElement Check(JsonElement gate, string level, string code) =>
        gate.GetProperty("checks").EnumerateArray().Single(c => c.GetProperty("gateLevel").GetString() == level && c.GetProperty("requirementCode").GetString() == code);

    private async Task<Setup> SetupAsync()
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var clerkRole = await RoleAsync(t, "LEGAL_CLERK", "prj.project.view", "prj.project.create", "prj.structure.manage", "lgl.document.view",
            "lgl.document.manage", "lgl.doctype.manage", "lgl.salesgate.view", "lgl.salesgate.prepare", "lgl.salesgate.submit", "lgl.risk.view",
            "doc.document.view", "doc.document.upload");
        var headRole = await RoleAsync(t, "LEGAL_HEAD", "prj.project.view", "lgl.document.view", "lgl.document.verify", "lgl.salesgate.view",
            "lgl.salesgate.confirm");
        var directorRole = await RoleAsync(t, "DIRECTOR", "prj.project.view", "lgl.salesgate.view", "lgl.salesgate.approve");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_LGL", (string?)"LEGAL", "BUSINESS_RULE", t.ApproverRoleId), ("GATE", null, "SALES_GATE", directorRole),
                 })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var clerk = await UserWithRoleAsync(t, "clerk", clerkRole);
        var head = await UserWithRoleAsync(t, "head", headRole);
        var director = await UserWithRoleAsync(t, "director", directorRole);
        await head.StepUp(TenantScenario.NewPassword);
        await director.StepUp(TenantScenario.NewPassword);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);

        var project = (await TenantScenario.Ok(clerk.Post("/api/v1/prj/projects", new { projectCode = "AUD", projectName = "Dự án kiểm toán pháp lý",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var tower = (await TenantScenario.Ok(clerk.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER" }), Created)).Id;
        var docType = (await TenantScenario.Ok(clerk.Post("/api/v1/lgl/document-types", new { typeCode = "INVEST_POLICY",
            typeName = "Chủ trương đầu tư", category = "INVESTMENT" }), Created)).Id;
        var expiringType = (await TenantScenario.Ok(clerk.Post("/api/v1/lgl/document-types", new { typeCode = "BANK_GUARANTEE",
            typeName = "Bảo lãnh ngân hàng", category = "GUARANTEE", hasExpiry = true }), Created)).Id;
        return new Setup(t, clerk, head, director, maker, approver, project, tower, docType, expiringType);
    }

    /// <summary>Uploads a file and enters + verifies (second person) a legal document.</summary>
    private static async Task<ApiUser.Result> VerifiedDocumentAsync(Setup s, long typeId, string no, string? expiry = null)
    {
        var file = (await TenantScenario.Ok(s.Clerk.Upload("/api/v1/doc/documents", $"{no}.pdf", DocumentTests.Pdf(no),
            new Dictionary<string, string> { ["title"] = no, ["category"] = "LEGAL", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        var d = await TenantScenario.Ok(s.Clerk.Post("/api/v1/lgl/legal-documents", new { projectId = s.Project, typeId, documentNo = no,
            issuedBy = "UBND TP.HCM", issuedDate = TodayVn.AddDays(-30).ToString("yyyy-MM-dd"), expiryDate = expiry, documentId = file }), Created);
        return await TenantScenario.Ok(s.Head.Post($"/api/v1/lgl/legal-documents/{d.Id}/verify",
            new { rowVersion = d.Data.GetProperty("rowVersion").GetString() }), Ok);
    }

    private static async Task<List<JsonElement>> NotificationsAsync(ApiUser u, string category) =>
        (await TenantScenario.Ok(u.Get("/api/v1/me/notifications?take=200"), Ok)).Data.GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("category").GetString() == category).ToList();

    [SkippableFact]
    public async Task Audit_legal_gate_stays_closed_until_mandatory_documents_and_approval_then_drops_when_a_document_is_revoked()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        await ApproveRuleAsync(s.Maker, s.Approver, s.T, "SAL_GATE_REQUIREMENTS", new Dictionary<string, object>
        {
            ["HOLD"] = new object[]
            {
                new { code = "INVEST", name = "Chủ trương đầu tư", kind = "LEGAL_MANDATORY" },
                new { code = "POLICY", name = "Duyệt chính sách bán hàng nội bộ", kind = "INTERNAL" },
                new { code = "LANDPLOT", name = "Chỉ cho dự án đất nền", projectTypes = new[] { "LAND_PLOT" } },
            },
        });

        // Checklist configuration: the item for another project type is not part of this project's checklist; kinds are reported.
        var gate = await TenantScenario.Ok(s.Clerk.Post($"/api/v1/lgl/subdivisions/{s.Tower}/sales-gate/sync"), Ok);
        Assert.Equal(["INVEST", "POLICY"], gate.Data.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("requirementCode").GetString()).Order());
        Assert.Equal("LEGAL_MANDATORY", Check(gate.Data, "HOLD", "INVEST").GetProperty("requirementKind").GetString());
        Assert.Equal("INTERNAL", Check(gate.Data, "HOLD", "POLICY").GetProperty("requirementKind").GetString());
        Assert.Equal("CLOSED", gate.Data.GetProperty("effectiveLevel").GetString());
        Assert.Equal("LGL_GATE_REQUIREMENTS_UNMET", (await s.Clerk.Post("/api/v1/lgl/sales-gate-decisions",
            new { subdivisionId = s.Tower, toLevel = "HOLD", reason = "Mở giữ chỗ" })).ErrorCode);

        // A legally mandatory condition cannot be waived with a note; an internal step can (four-eyes).
        var invest = Check(gate.Data, "HOLD", "INVEST");
        Assert.Equal("LGL_GATE_MANDATORY_NOT_APPLICABLE", (await s.Clerk.Post($"/api/v1/lgl/sales-gate-checks/{invest.GetProperty("id").GetInt64()}/prepare",
            new { status = "NOT_APPLICABLE", note = "Không cần", rowVersion = invest.GetProperty("rowVersion").GetString() })).ErrorCode);
        var policy = Check(gate.Data, "HOLD", "POLICY");
        var policyNa = await TenantScenario.Ok(s.Clerk.Post($"/api/v1/lgl/sales-gate-checks/{policy.GetProperty("id").GetInt64()}/prepare",
            new { status = "NOT_APPLICABLE", note = "Chính sách bán hàng dùng chung của tập đoàn", rowVersion = policy.GetProperty("rowVersion").GetString() }), Ok);
        await TenantScenario.Ok(s.Head.Post($"/api/v1/lgl/sales-gate-checks/{policyNa.Id}/confirm",
            new { rowVersion = policyNa.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal("LGL_GATE_REQUIREMENTS_UNMET", (await s.Clerk.Post("/api/v1/lgl/sales-gate-decisions",
            new { subdivisionId = s.Tower, toLevel = "HOLD", reason = "Mở giữ chỗ" })).ErrorCode);

        // Documents complete and confirmed: the dossier is ready, but nothing is eligible before the decision is approved.
        var doc = await VerifiedDocumentAsync(s, s.DocType, "123/QĐ-UBND");
        var prepared = await TenantScenario.Ok(s.Clerk.Post($"/api/v1/lgl/sales-gate-checks/{invest.GetProperty("id").GetInt64()}/prepare",
            new { status = "SATISFIED", legalDocumentId = doc.Id, rowVersion = invest.GetProperty("rowVersion").GetString() }), Ok);
        await TenantScenario.Ok(s.Head.Post($"/api/v1/lgl/sales-gate-checks/{prepared.Id}/confirm",
            new { rowVersion = prepared.Data.GetProperty("rowVersion").GetString() }), Ok);
        gate = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-gate"), Ok);
        Assert.Equal(("HOLD", "CLOSED", "CLOSED"), (gate.Data.GetProperty("readyLevel").GetString(), gate.Data.GetProperty("currentLevel").GetString(),
            gate.Data.GetProperty("effectiveLevel").GetString()));
        var elig = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-eligibility"), Ok);
        Assert.Equal(("CLOSED", "HOLD", "CLOSED"), (elig.Data.GetProperty("storedLevel").GetString(), elig.Data.GetProperty("readyLevel").GetString(),
            elig.Data.GetProperty("effectiveLevel").GetString()));

        var decision = await TenantScenario.Ok(s.Clerk.Post("/api/v1/lgl/sales-gate-decisions", new { subdivisionId = s.Tower, toLevel = "HOLD",
            reason = "Đủ điều kiện giữ chỗ" }), Created);
        elig = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-eligibility"), Ok);
        Assert.Equal("CLOSED", elig.Data.GetProperty("effectiveLevel").GetString()); // submitted, not approved
        await TenantScenario.Ok(ActAsync(s.Director, "SALES_GATE", decision.Id, "APPROVE", "Đồng ý"), Ok);
        elig = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-eligibility"), Ok);
        Assert.Equal(("HOLD", "HOLD"), (elig.Data.GetProperty("storedLevel").GetString(), elig.Data.GetProperty("effectiveLevel").GetString()));

        // The authority revokes the document: the effective level drops at once (the stored gate moves only by a decision) and the people who
        // submit gate decisions are told.
        await TenantScenario.Ok(s.Head.Post($"/api/v1/lgl/legal-documents/{doc.Id}/revoke",
            new { reason = "Quyết định thu hồi của UBND", rowVersion = doc.Data.GetProperty("rowVersion").GetString() }), Ok);
        elig = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-eligibility"), Ok);
        Assert.Equal(("HOLD", "CLOSED", "CLOSED"), (elig.Data.GetProperty("storedLevel").GetString(), elig.Data.GetProperty("readyLevel").GetString(),
            elig.Data.GetProperty("effectiveLevel").GetString()));
        Assert.Contains("HOLD/INVEST:DOCUMENT_NOT_VERIFIED", elig.Data.GetProperty("problems").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(("RESTRICT", true), (elig.Data.GetProperty("lapsePolicy").GetString(), elig.Data.GetProperty("dossierLapsed").GetBoolean()));
        Assert.Contains(await NotificationsAsync(s.Clerk, "LEGAL_GATE_AT_RISK"), n => n.GetProperty("title").GetString()!.Contains("123/QĐ-UBND"));
        Assert.Contains(await NotificationsAsync(s.Director, "LEGAL_GATE_AT_RISK"), n => n.GetProperty("entityId").GetInt64() == doc.Id);

        // Risk dashboard: the open gate above its dossier and the revoked evidence are HIGH.
        var risk = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/risk-dashboard?projectId={s.Project}"), Ok);
        var items = risk.Data.GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("severity").GetString(), i.GetProperty("code").GetString())).ToList();
        Assert.Contains(("H", "GATE_ABOVE_DOSSIER"), items);
        Assert.Contains(("H", "DOCUMENT_REVOKED"), items);
        var proj = risk.Data.GetProperty("projects").EnumerateArray().Single();
        Assert.Equal(("H", 1, 1), (proj.GetProperty("riskLevel").GetString(), proj.GetProperty("gatesOpen").GetInt32(), proj.GetProperty("gatesAboveDossier").GetInt32()));

        // A withdrawn closing decision is audited under the subdivision's legal entity (not tenant-wide).
        var closing = await TenantScenario.Ok(s.Clerk.Post("/api/v1/lgl/sales-gate-decisions", new { subdivisionId = s.Tower, toLevel = "CLOSED",
            reason = "Giấy tờ bị thu hồi" }), Created);
        await TenantScenario.Ok(s.Clerk.Post($"/api/v1/lgl/sales-gate-decisions/{closing.Id}/cancel", new { reason = "Trình lại sau" }), Ok);
        long? auditLe;
        await using (var c = new SqlConnection(db.AdminDbConnectionString))
        {
            var tid = await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { s.T.Code });
            auditLe = await c.ExecuteScalarAsync<long?>($"""
                EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tid;
                SELECT TOP 1 LegalEntityId FROM core.AuditLog
                WHERE TenantId = @tid AND EntityName = 'lgl.SalesGateDecision' AND EntityId = @Id AND Action = 'WITHDRAW';
                """, new { tid, Id = closing.Id });
        }
        Assert.Equal(s.T.LegalEntityId, auditLe);

        // Configurable (BQ-38/79): onLapse WARN keeps the approved level effective but still reports the lapse; the gate itself never moves.
        await ApproveRuleAsync(s.Maker, s.Approver, s.T, "LGL_EXPIRY_ALERT_DAYS", new { daysBefore = new[] { 30 }, onLapse = "WARN" });
        elig = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-eligibility"), Ok);
        Assert.Equal(("HOLD", "CLOSED", "HOLD", "WARN", true), (elig.Data.GetProperty("storedLevel").GetString(), elig.Data.GetProperty("readyLevel").GetString(),
            elig.Data.GetProperty("effectiveLevel").GetString(), elig.Data.GetProperty("lapsePolicy").GetString(), elig.Data.GetProperty("dossierLapsed").GetBoolean()));
        Assert.Contains(("H", "GATE_ABOVE_DOSSIER"), (await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/risk-dashboard?projectId={s.Project}"), Ok)).Data
            .GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("severity").GetString(), i.GetProperty("code").GetString())));
    }

    [SkippableFact]
    public async Task Audit_legal_expiry_alert_is_sent_once_per_milestone_and_marks_the_document_expired()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        var doc = await VerifiedDocumentAsync(s, s.ExpiringType, "BL-001/2026", TodayVn.AddDays(5).ToString("yyyy-MM-dd"));
        long tenantId;
        await using (var c = new SqlConnection(db.AdminDbConnectionString))
            tenantId = await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { s.T.Code });

        var clock = new TestClock();
        await using var worker = Worker(clock);
        var runner = worker.GetRequiredService<ScheduledJobRunner>();
        Assert.Contains("alerts=", await runner.RunNowAsync(LegalExpiryAlertJob.JobId));
        await runner.RunNowAsync(LegalExpiryAlertJob.JobId); // idempotent: the D30 milestone is announced once
        var expiring = (await NotificationsAsync(s.Clerk, "LEGAL_EXPIRY")).Where(n => n.GetProperty("entityId").GetInt64() == doc.Id).ToList();
        Assert.Single(expiring);
        Assert.Contains("5 ngày", expiring[0].GetProperty("title").GetString());
        Assert.Single((await NotificationsAsync(s.Head, "LEGAL_EXPIRY")).Where(n => n.GetProperty("entityId").GetInt64() == doc.Id));

        // Ten days later (this tenant only): the document is past its expiry date ⇒ EXPIRED + one more alert; still listed as expiring/expired.
        clock.UtcNow = DateTime.UtcNow.AddDays(10);
        var (alerts, expired) = await SystemScopes.ForTenantAsync(worker.GetRequiredService<IServiceScopeFactory>(), tenantId, "test:lgl-expiry",
            sp => sp.GetRequiredService<LegalExpiryAlerter>().RunAsync(CancellationToken.None));
        Assert.Equal((1, 1), (alerts, expired));
        Assert.Equal((0, 0), await SystemScopes.ForTenantAsync(worker.GetRequiredService<IServiceScopeFactory>(), tenantId, "test:lgl-expiry-2",
            sp => sp.GetRequiredService<LegalExpiryAlerter>().RunAsync(CancellationToken.None)));
        var after = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/legal-documents/{doc.Id}"), Ok);
        Assert.Equal("EXPIRED", after.Data.GetProperty("status").GetString());
        Assert.Equal(2, (await NotificationsAsync(s.Clerk, "LEGAL_EXPIRY")).Count(n => n.GetProperty("entityId").GetInt64() == doc.Id));
        var list = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/legal-documents?expiringWithinDays=30&projectId={s.Project}"), Ok);
        Assert.Contains(list.Data.GetProperty("items").EnumerateArray(), d => d.GetProperty("id").GetInt64() == doc.Id);
        // An expired document can no longer satisfy a checklist item.
        var guarRule = await ApproveRuleAsync(s.Maker, s.Approver, s.T, "SAL_GATE_REQUIREMENTS", new Dictionary<string, object> { ["HOLD"] = new[] { new { code = "GUAR", name = "Bảo lãnh" } } });
        Assert.True(guarRule.Status == Ok, guarRule.ToString());
        var gate = await TenantScenario.Ok(s.Clerk.Post($"/api/v1/lgl/subdivisions/{s.Tower}/sales-gate/sync"), Ok);
        var item = Check(gate.Data, "HOLD", "GUAR");
        Assert.Equal("LGL_DOCUMENT_NOT_VERIFIED", (await s.Clerk.Post($"/api/v1/lgl/sales-gate-checks/{item.GetProperty("id").GetInt64()}/prepare",
            new { status = "SATISFIED", legalDocumentId = doc.Id, rowVersion = item.GetProperty("rowVersion").GetString() })).ErrorCode);
    }

    [SkippableFact]
    public async Task Audit_legal_checklist_config_is_validated_and_the_risk_views_need_permissions()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        // The checklist is tenant configuration: an unknown kind is refused by the rule's schema (no guessing).
        Assert.Equal("RULE_SCHEMA_INVALID", (await ApproveRuleAsync(s.Maker, s.Approver, s.T, "SAL_GATE_REQUIREMENTS",
            new Dictionary<string, object> { ["HOLD"] = new[] { new { code = "X", name = "X", kind = "OPTIONAL" } } })).ErrorCode);
        // Lead times of the expiry alert are configurable (and validated).
        Assert.Equal("RULE_SCHEMA_INVALID", (await ApproveRuleAsync(s.Maker, s.Approver, s.T, "LGL_EXPIRY_ALERT_DAYS", new { daysBefore = new[] { 900 } })).ErrorCode);
        await ApproveRuleAsync(s.Maker, s.Approver, s.T, "LGL_EXPIRY_ALERT_DAYS", new { daysBefore = new[] { 90, 30, 7 } });

        // No rule ⇒ the gate cannot be eligible; the views need their permissions.
        var elig = await TenantScenario.Ok(s.Clerk.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-eligibility"), Ok);
        Assert.Equal(("CLOSED", false), (elig.Data.GetProperty("effectiveLevel").GetString(), elig.Data.GetProperty("ruleConfigured").GetBoolean()));
        Assert.Equal("FORBIDDEN", (await s.Head.Get("/api/v1/lgl/risk-dashboard")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await s.Maker.Get($"/api/v1/lgl/subdivisions/{s.Tower}/sales-eligibility")).ErrorCode);
        var risk = await TenantScenario.Ok(s.Clerk.Get("/api/v1/lgl/risk-dashboard"), Ok);
        Assert.Equal(0, risk.Data.GetProperty("high").GetInt32());
        Assert.Equal("RULE_SCHEMA_INVALID", (await ApproveRuleAsync(s.Maker, s.Approver, s.T, "LGL_EXPIRY_ALERT_DAYS",
            new { daysBefore = new[] { 30 }, onLapse = "CLOSE" })).ErrorCode); // auto-close is not an option (BQ-38/79)
    }

    /// <summary>The Worker's composition for the legal expiry job (system actor).</summary>
    private ServiceProvider Worker(IClock clock)
    {
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddLandBaseData(db.Options(db.SystemConnectionString));
        s.AddSingleton(clock);
        s.AddLandBaseUserDirectory();
        s.AddLandBaseNotifications();
        s.AddScoped<IPermissionDirectory, PermissionDirectory>();
        s.AddScoped<IBusinessRules, BusinessRuleService>();
        s.AddProjectDirectory();
        s.AddLegalJobs();
        s.AddSingleton<ScheduledJobRunner>();
        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
