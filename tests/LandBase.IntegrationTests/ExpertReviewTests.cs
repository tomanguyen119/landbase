using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Notifications;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-096 – the real-estate expert's recommendations (BQ-170 … BQ-181): dashboards shared with chosen roles, receivable aging buckets and
/// export-with-codes as tenant choices, custom-field classification / purpose / blocked keywords, automation quiet hours, hourly cap and the
/// SET_FIELD whitelist, automation consent purposes switched off, unqualified-lead reasons and reopen counting, and supplier bank changes
/// guarded against the creator of the supplier's portal account, with the periodic portal account review.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class ExpertReviewTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");

    private static async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserAsync(TenantScenario t, string name, params long[] roleIds)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        foreach (var r in roleIds)
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
                new { roleId = r, scope = new { v = 1, all = true } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return (u, id);
    }

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;

    private async Task<SqlConnection> SystemAsync()
    {
        var c = new SqlConnection(db.SystemConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return c;
    }

    private async Task<long> TenantIdAsync(TenantScenario t)
    {
        await using var sys = await SystemAsync();
        return await sys.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
    }

    private static object LeadWidget(string title) => new
    {
        title, type = "BAR", savedReportId = (long?)null,
        query = new { dataset = "LEADS", dimensions = new[] { "SourceChannel" }, measures = new[] { new { column = "Id", agg = "count" } },
            filters = Array.Empty<object>(), sort = Array.Empty<object>(), limit = 100 },
        visual = new { }, x = 0, y = 0, w = 6, h = 4,
    };

    // ------------------------------------------------------------------------------------------------ BQ-170 / BQ-171 / BQ-178

    [SkippableFact]
    public async Task Dashboards_are_shared_with_chosen_roles_and_aging_buckets_and_export_codes_follow_the_tenant()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var ownerRole = await RoleAsync(t, "DASH_OWNER", "prj.project.view", "crm.lead.view", "crm.lead.create", "rpt.report.view", "rpt.report.manage",
            "rpt.report.export");
        var viewerRole = await RoleAsync(t, "DASH_VIEWER", "prj.project.view", "crm.lead.view", "rpt.report.view");
        var otherRole = await RoleAsync(t, "DASH_OTHER", "prj.project.view", "crm.lead.view", "rpt.report.view");
        var ruleRole = await RoleAsync(t, "AGING_RULE", "rpt.report.view", "core.rule.manage");
        var (owner, _) = await UserAsync(t, "dashowner", ownerRole);
        var (viewer, viewerId) = await UserAsync(t, "dashviewer", viewerRole);
        var (other, _) = await UserAsync(t, "dashother", otherRole);
        var (accountant, _) = await UserAsync(t, "agingrule", ruleRole);
        await TenantScenario.Ok(owner.Post("/api/v1/crm/leads", new { fullName = "Khách chia sẻ", phone = "0903 111 222", sourceChannel = "FACEBOOK" }), Created);

        // ------------------------------------------------------------------ targeted sharing (BQ-170)
        var targets = await TenantScenario.Ok(owner.Get("/api/v1/rpt/dashboards/share-targets"), Ok);
        Assert.Contains(targets.Data.GetProperty("roles").EnumerateArray(), r => r.GetProperty("id").GetInt64() == viewerRole);
        object Body(string visibility, object[]? shares) => new { name = "Lead theo nguồn", description = (string?)null, visibility,
            widgets = new[] { LeadWidget("Lead theo nguồn") }, shares };
        Assert.Equal("VALIDATION_ERROR", (await owner.Post("/api/v1/rpt/dashboards", Body("SHARED_TARGETED", []))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await owner.Post("/api/v1/rpt/dashboards",
            Body("PRIVATE", [new { targetType = "ROLE", targetId = viewerRole }]))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await owner.Post("/api/v1/rpt/dashboards",
            Body("SHARED_TARGETED", [new { targetType = "USER", targetId = 999_999_999L }]))).ErrorCode);
        var dash = await TenantScenario.Ok(owner.Post("/api/v1/rpt/dashboards", Body("SHARED_TARGETED", [new { targetType = "ROLE", targetId = viewerRole }])),
            Created);
        Assert.Equal("SHARED_TARGETED", dash.Data.GetProperty("visibility").GetString());
        Assert.Equal(viewerRole, Assert.Single(dash.Data.GetProperty("shares").EnumerateArray()).GetProperty("targetId").GetInt64());
        Assert.Equal(dash.Id, (await TenantScenario.Ok(viewer.Get($"/api/v1/rpt/dashboards/{dash.Id}"), Ok)).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Get($"/api/v1/rpt/dashboards/{dash.Id}")).Status);
        Assert.Contains((await TenantScenario.Ok(viewer.Get("/api/v1/rpt/dashboards"), Ok)).Data.EnumerateArray(), d => d.GetProperty("id").GetInt64() == dash.Id);
        Assert.DoesNotContain((await TenantScenario.Ok(other.Get("/api/v1/rpt/dashboards"), Ok)).Data.EnumerateArray(), d => d.GetProperty("id").GetInt64() == dash.Id);
        // re-targeted to one person: the role loses it, the person keeps it
        var retargeted = await TenantScenario.Ok(owner.Put($"/api/v1/rpt/dashboards/{dash.Id}", new { name = "Lead theo nguồn", visibility = "SHARED_TARGETED",
            widgets = new[] { LeadWidget("Lead theo nguồn") }, shares = new[] { new { targetType = "USER", targetId = viewerId } }, rowVersion = Rv(dash) }), Ok);
        Assert.Equal("USER", Assert.Single(retargeted.Data.GetProperty("shares").EnumerateArray()).GetProperty("targetType").GetString());
        await TenantScenario.Ok(viewer.Get($"/api/v1/rpt/dashboards/{dash.Id}"), Ok);
        // the default date column of the dataset is what the dashboard date filter uses
        var datasets = await TenantScenario.Ok(owner.Get("/api/v1/rpt/studio/datasets"), Ok);
        Assert.Equal("CreatedDate", datasets.Data.EnumerateArray().Single(d => d.GetProperty("code").GetString() == "LEADS")
            .GetProperty("defaultDateColumn").GetString());

        // ------------------------------------------------------------------ aging buckets from the due date, thresholds per tenant (BQ-171)
        var aging = await TenantScenario.Ok(owner.Get("/api/v1/rpt/settings/aging"), Ok);
        Assert.Equal([30, 60, 90, 180], aging.Data.GetProperty("thresholds").EnumerateArray().Select(x => x.GetInt32()));
        Assert.True(aging.Data.GetProperty("isDefault").GetBoolean());
        Assert.Equal("FORBIDDEN", (await owner.Put("/api/v1/rpt/settings/aging", new { thresholds = new[] { 15, 45 } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await accountant.Put("/api/v1/rpt/settings/aging", new { thresholds = new[] { 60, 30 } })).ErrorCode);
        var saved = await TenantScenario.Ok(accountant.Put("/api/v1/rpt/settings/aging", new { thresholds = new[] { 15, 45 } }), Ok);
        Assert.Equal(["NOT_DUE", "D0_15", "D16_45", "D46_PLUS", "NO_DUE_DATE"], saved.Data.GetProperty("buckets").EnumerateArray().Select(x => x.GetString()));
        var agingDataset = (await TenantScenario.Ok(owner.Get("/api/v1/rpt/studio/datasets"), Ok)).Data.EnumerateArray()
            .FirstOrDefault(d => d.GetProperty("code").GetString() == "RECEIVABLE_AGING");
        if (agingDataset.ValueKind == JsonValueKind.Object)   // only listed for holders of the collection permission
            Assert.Contains("D16_45", agingDataset.GetRawText());

        // ------------------------------------------------------------------ export with codes (BQ-178): the code column next to the label
        var report = await TenantScenario.Ok(owner.Post("/api/v1/rpt/studio/reports", new { name = "Lead theo nguồn", visibility = "PRIVATE",
            query = new { dataset = "LEADS", dimensions = new[] { "SourceChannel" }, measures = new[] { new { column = "Id", agg = "count" } },
                filters = Array.Empty<object>(), sort = Array.Empty<object>(), limit = 100 } }), Created);
        var plain = Encoding.UTF8.GetString((await owner.GetRaw($"/api/v1/rpt/studio/reports/{report.Id}/export.csv")).Bytes);
        var coded = Encoding.UTF8.GetString((await owner.GetRaw($"/api/v1/rpt/studio/reports/{report.Id}/export.csv?withCodes=true")).Bytes);
        Assert.DoesNotContain("(mã)", plain);
        Assert.Contains("(mã)", coded.Split((char)10)[0]);
        Assert.Contains("FACEBOOK", coded);
    }

    // ------------------------------------------------------------------------------------------------ BQ-172

    [SkippableFact]
    public async Task Custom_fields_declare_classification_and_purpose_and_refuse_more_personal_data_keywords()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        const string defs = "/api/v1/core/custom-fields/definitions";
        foreach (var code in new[] { "SO_BHXH", "MST_CA_NHAN", "SO_BHYT", "GPLX", "TON_GIAO", "TIEN_AN", "SUC_KHOE", "DINH_VI" })
            Assert.Equal("CF_PII_NOT_ALLOWED", (await t.Admin.Post(defs, new { entityType = "CUSTOMER", processingPurpose = "Thử", fieldCode = code,
                label = "Trường " + code, dataType = "TEXT" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post(defs, new { entityType = "CUSTOMER", fieldCode = "NGHE_NGHIEP2", label = "Nghề nghiệp",
            dataType = "TEXT" })).ErrorCode);                                                                       // no processing purpose
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post(defs, new { entityType = "CUSTOMER", processingPurpose = "Tư vấn sản phẩm phù hợp",
            fieldCode = "THU_NHAP2", label = "Thu nhập", dataType = "MONEY", isSensitive = true, dataClassification = "THONG_THUONG" })).ErrorCode);
        var income = await TenantScenario.Ok(t.Admin.Post(defs, new { entityType = "CUSTOMER", processingPurpose = "Tư vấn sản phẩm phù hợp khả năng tài chính",
            fieldCode = "THU_NHAP2", label = "Thu nhập", dataType = "MONEY", dataClassification = "NHAY_CAM" }), Created);
        Assert.Equal(("NHAY_CAM", true, "Tư vấn sản phẩm phù hợp khả năng tài chính", true), (income.Data.GetProperty("dataClassification").GetString(),
            income.Data.GetProperty("isSensitive").GetBoolean(), income.Data.GetProperty("processingPurpose").GetString(),
            income.Data.GetProperty("lockAfterSign").GetBoolean()));
        var job = await TenantScenario.Ok(t.Admin.Post(defs, new { entityType = "CUSTOMER", processingPurpose = "Phân nhóm khách", fieldCode = "NGHE_NGHIEP2",
            label = "Nghề nghiệp", dataType = "TEXT" }), Created);
        Assert.Equal(("THONG_THUONG", false), (job.Data.GetProperty("dataClassification").GetString(), job.Data.GetProperty("isSensitive").GetBoolean()));
        // an edit that gives no purpose keeps the stored one; an empty purpose is refused
        var edited = await TenantScenario.Ok(t.Admin.Put($"{defs}/{job.Id}", new { label = "Nghề nghiệp hiện tại", dataType = "TEXT", rowVersion = Rv(job) }), Ok);
        Assert.Equal("Phân nhóm khách", edited.Data.GetProperty("processingPurpose").GetString());
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Put($"{defs}/{job.Id}", new { label = "Nghề nghiệp", dataType = "TEXT", processingPurpose = " ",
            rowVersion = Rv(edited) })).ErrorCode);
    }

    // ------------------------------------------------------------------------------------------------ BQ-174

    [SkippableFact]
    public async Task Automation_sending_limits_are_bounded_set_field_is_whitelisted_and_automation_consents_start_switched_off()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t);
        var le = t.LegalEntityId;
        var salesRole = await RoleAsync(t, "SALES", "prj.project.view", "crm.customer.view", "crm.customer.create", "crm.consent.view", "crm.consent.manage",
            "crm.lead.view", "crm.lead.create", "crm.lead.update", "crm.activity.view");
        var authorRole = await RoleAsync(t, "AUTO_AUTHOR", "automation.rule.view", "automation.rule.manage");
        var activatorRole = await RoleAsync(t, "AUTO_ACTIVATOR", "automation.rule.view", "automation.rule.manage", "automation.rule.activate");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_CRM", workflowName = "Duyệt quy tắc CRM",
            documentType = "BUSINESS_RULE", variant = "CRM", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "DPO", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var (sales, _) = await UserAsync(t, "autosales", salesRole);
        var (author, _) = await UserAsync(t, "autoauthor", authorRole);
        var (activator, _) = await UserAsync(t, "autoactivator", activatorRole);

        // ------------------------------------------------------------------ the automation purposes are offered switched off
        var template = await TenantScenario.Ok(sales.Get("/api/v1/crm/consent-purposes/template"), Ok);
        Assert.Equal(["AUTOMATION_MARKETING", "AUTOMATION_SERVICE"], template.Data.EnumerateArray().Select(p => p.GetProperty("code").GetString()).Order());
        Assert.All(template.Data.EnumerateArray(), p => Assert.False(p.GetProperty("active").GetBoolean()));
        Assert.All(template.Data.EnumerateArray(), p => Assert.Contains("91/2025", p.GetProperty("legalBasis").GetString()));
        // declared but inactive: never required, not grantable
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        var rule = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "CRM_CONSENT_PURPOSES", scopeLegalEntityId = le,
            value = new { policyVersion = "2026.1", purposes = new object[]
            {
                new { code = "CONTRACT", name = "Hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE" } },
                new { code = "AUTOMATION_MARKETING", name = "Nhắn tin quảng cáo tự động", requiredFor = new[] { "CUSTOMER_CREATE", "AUTOMATION_MARKETING" },
                    active = false },
            } },
            legalReference = "Luật BVDLCN 91/2025/QH15, Nghị định 356/2025/NĐ-CP (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{rule.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{rule.Id}/approve"), Ok);
        object Consent(string code) => new { purposeCode = code, policyVersion = "2026.1", granted = true, channel = "PAPER" };
        await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new { customerType = "INDIVIDUAL", fullName = "Khách không quảng cáo", nationalityCode = "VN",
            contactPoints = new[] { new { channel = "PHONE", value = "0912 300 001", isPrimary = true } }, consents = new[] { Consent("CONTRACT") } }), Created);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/crm/customers", new { customerType = "INDIVIDUAL", fullName = "Khách đồng ý quảng cáo",
            nationalityCode = "VN", contactPoints = new[] { new { channel = "PHONE", value = "0912 300 002", isPrimary = true } },
            consents = new[] { Consent("CONTRACT"), Consent("AUTOMATION_MARKETING") } })).ErrorCode);

        // ------------------------------------------------------------------ quiet hours and the hourly cap: per tenant, inside hard bounds
        var sending = await TenantScenario.Ok(author.Get("/api/v1/automation/settings/sending"), Ok);
        Assert.Equal((21, 7, 60, false, true), (sending.Data.GetProperty("quietFromHour").GetInt32(), sending.Data.GetProperty("quietUntilHour").GetInt32(),
            sending.Data.GetProperty("maxMessagesPerHour").GetInt32(), sending.Data.GetProperty("allowServiceInQuietHours").GetBoolean(),
            sending.Data.GetProperty("isDefault").GetBoolean()));
        Assert.Equal("FORBIDDEN", (await author.Put("/api/v1/automation/settings/sending", new { quietFromHour = 22 })).ErrorCode);
        await activator.StepUp(TenantScenario.NewPassword);
        Assert.Equal("VALIDATION_ERROR", (await activator.Put("/api/v1/automation/settings/sending", new { quietFromHour = 23 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await activator.Put("/api/v1/automation/settings/sending", new { maxMessagesPerHour = 5000 })).ErrorCode);
        var narrowed = await TenantScenario.Ok(activator.Put("/api/v1/automation/settings/sending",
            new { quietFromHour = 20, quietUntilHour = 8, maxMessagesPerHour = 30 }), Ok);
        Assert.Equal((20, 8, 30), (narrowed.Data.GetProperty("quietFromHour").GetInt32(), narrowed.Data.GetProperty("quietUntilHour").GetInt32(),
            narrowed.Data.GetProperty("maxMessagesPerHour").GetInt32()));
        Assert.Equal(DateTime.Parse("2026-12-19T01:00:00Z").ToUniversalTime(),
            AutomationEngine.OutsideQuietHours(DateTime.Parse("2026-12-18T13:30:00Z").ToUniversalTime(), 20, 8));   // 20:30 VN → 08:00 VN next day

        // ------------------------------------------------------------------ SET_FIELD: only lead priority / lead tag / system note, only on lead events
        object Rule(string trigger, object[] actions) => new { legalEntityId = le, name = "Đặt trường " + trigger, triggerCode = trigger, condition = (object?)null,
            actions, maxPerHour = 10 };
        Assert.Equal("AUTOMATION_FIELD_NOT_ALLOWED", (await author.Post("/api/v1/automation/rules",
            Rule("LEAD_CREATED", [new { type = "SET_FIELD", field = "LEAD_STATUS", value = "QUALIFIED" }]))).ErrorCode);
        Assert.Equal("AUTOMATION_FIELD_NOT_ALLOWED", (await author.Post("/api/v1/automation/rules",
            Rule("LEAD_CREATED", [new { type = "SET_FIELD", field = "ASSIGNED_USER", value = "1" }]))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules",
            Rule("LEAD_CREATED", [new { type = "SET_FIELD", field = "LEAD_PRIORITY", value = "SUPER" }]))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules",
            Rule("TICKET_CREATED", [new { type = "SET_FIELD", field = "LEAD_PRIORITY", value = "HIGH" }]))).ErrorCode);
        var r = await TenantScenario.Ok(author.Post("/api/v1/automation/rules", Rule("LEAD_CREATED",
        [
            new { type = "SET_FIELD", field = "LEAD_PRIORITY", value = "high" },
            new { type = "SET_FIELD", field = "SYSTEM_NOTE", value = "Lead {lead_code} đến từ {source_channel}" },
            new { type = "SET_FIELD", field = "LEAD_TAG", value = "VIP" },   // not in the tenant's CRM_LEAD_TAG catalogue → the action fails, nothing else
        ])), Created);
        await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{r.Id}/submit"), Ok);
        await TenantScenario.Ok(activator.Post($"/api/v1/automation/rules/{r.Id}/activate"), Ok);
        var lead = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { fullName = "Lead tự động", phone = "0905 123 456", sourceChannel = "ZALO" }), Created);
        Assert.Equal(JsonValueKind.Null, lead.Data.GetProperty("priority").ValueKind);
        await using (var scope = Api.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(null, "test-adr096"));
            await scope.ServiceProvider.GetRequiredService<AutomationRuleJob>().RunAsync(tenantId, default);
        }
        await using (var sys = await SystemAsync())
        {
            var ex = (await sys.QueryAsync<(short ActionNo, string Status)>("""
                SELECT ActionNo, Status FROM core.AutomationExecution WHERE TenantId = @tenantId AND RuleId = @Id AND EntityId = @lead ORDER BY ActionNo;
                """, new { tenantId, r.Id, lead = lead.Id })).ToList();
            Assert.Equal([((short)1, "DONE"), ((short)2, "DONE"), ((short)3, "FAILED")], ex);
        }
        var after = await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/{lead.Id}"), Ok);
        Assert.Equal(("HIGH", "ZALO"), (after.Data.GetProperty("priority").GetString(), after.Data.GetProperty("sourceChannel").GetString()));
        Assert.Equal("NEW", after.Data.GetProperty("status").GetString());   // nothing outside the whitelist changed
        var note = Assert.Single(after.Data.GetProperty("activities").EnumerateArray(), a => a.GetProperty("activityType").GetString() == "NOTE");
        Assert.Equal(("SYSTEM", $"Lead {lead.Data.GetProperty("leadCode").GetString()} đến từ ZALO"),
            (note.GetProperty("source").GetString(), note.GetProperty("content").GetString()));
    }

    // ------------------------------------------------------------------------------------------------ BQ-180

    [SkippableFact]
    public async Task Unqualified_leads_need_a_catalogue_reason_and_reopening_needs_a_reason_and_is_counted()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var salesRole = await RoleAsync(t, "SALES", "prj.project.view", "crm.lead.view", "crm.lead.create", "crm.lead.update", "crm.activity.view",
            "crm.activity.manage");
        var leadRole = await RoleAsync(t, "SALES_LEAD", "prj.project.view", "crm.lead.view", "crm.lead.update", "crm.lead.reopen", "rpt.report.view");
        var (sales, _) = await UserAsync(t, "uqsales", salesRole);
        var (teamLead, _) = await UserAsync(t, "uqlead", leadRole);
        var reasons = await TenantScenario.Ok(sales.Get("/api/v1/core/catalogues/CRM_LEAD_UNQUALIFIED_REASON/items"), Ok);
        Assert.Equal(7, reasons.Data.GetArrayLength());

        var lead = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { fullName = "Khách không đạt", phone = "0906 555 111", sourceChannel = "FACEBOOK" }), Created);
        await TenantScenario.Ok(sales.Post("/api/v1/crm/activities", new { leadId = lead.Id, activityType = "CALL", subject = "Gọi lần đầu", done = true }), Created);
        var current = await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/{lead.Id}"), Ok);
        Assert.Equal("CONTACTING", current.Data.GetProperty("status").GetString());
        for (var round = 1; round <= 3; round++)
        {
            Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/leads/{lead.Id}/status", new { status = "UNQUALIFIED", reason = "Không nghe máy",
                rowVersion = Rv(current) })).ErrorCode);                                                        // the catalogue reason is mandatory
            current = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{lead.Id}/status", new { status = "UNQUALIFIED",
                unqualifiedReasonCode = round == 1 ? "wrong_number" : "NO_NEED", rowVersion = Rv(current) }), Ok);
            Assert.Equal(round == 1 ? "WRONG_NUMBER" : "NO_NEED", current.Data.GetProperty("unqualifiedReasonCode").GetString());
            Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/crm/leads/{lead.Id}/reopen", new { reason = "Gọi lại", rowVersion = Rv(current) })).ErrorCode);
            Assert.Equal("VALIDATION_ERROR", (await teamLead.Post($"/api/v1/crm/leads/{lead.Id}/reopen", new { rowVersion = Rv(current) })).ErrorCode);
            current = await TenantScenario.Ok(teamLead.Post($"/api/v1/crm/leads/{lead.Id}/reopen", new { reason = $"Khách gọi lại lần {round}",
                rowVersion = Rv(current) }), Ok);
            Assert.Equal(("CONTACTING", round), (current.Data.GetProperty("status").GetString(), current.Data.GetProperty("reopenCount").GetInt32()));
            Assert.Equal(JsonValueKind.Null, current.Data.GetProperty("unqualifiedReasonCode").ValueKind);
        }
        // the report shows the leads reopened more than twice
        var q = await TenantScenario.Ok(teamLead.Post("/api/v1/rpt/studio/query", new { dataset = "LEADS", dimensions = new[] { "ReopenedMoreThanTwice" },
            measures = new[] { new { column = "Id", agg = "count" } } }), Ok);
        var row = Assert.Single(q.Data.GetProperty("rows").EnumerateArray());
        Assert.Equal((1m, 1m), (row[0].GetDecimal(), row[1].GetDecimal()));
    }

    // ------------------------------------------------------------------------------------------------ BQ-181

    [SkippableFact]
    public async Task Supplier_bank_changes_need_another_person_who_did_not_create_the_supplier_portal_account()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var buyerRole = await RoleAsync(t, "PUR_BUYER", "pur.supplier.view", "pur.supplier.manage", "pur.supplier.bank.request");
        var approverRole = await RoleAsync(t, "PUR_BANK_APPROVER", "pur.supplier.view", "pur.supplier.bank.approve");
        var bothRole = await RoleAsync(t, "PUR_BANK_BOTH", "pur.supplier.view", "pur.supplier.bank.request", "pur.supplier.bank.approve");
        var userAdminRole = await RoleAsync(t, "USER_ADMIN", "core.user.view", "core.user.manage", "pur.supplier.view", "pur.supplier.bank.approve");
        var (buyer, _) = await UserAsync(t, "bankbuyer", buyerRole);
        var (approver, _) = await UserAsync(t, "bankapprover", approverRole);
        var (both, _) = await UserAsync(t, "bankboth", bothRole);
        var (userAdmin, _) = await UserAsync(t, "bankuseradm", userAdminRole);
        await userAdmin.StepUp(TenantScenario.NewPassword);
        await both.StepUp(TenantScenario.NewPassword);

        var supA = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCC-NH-A", supplierName = "Công ty Thép A",
            taxCode = "0109991001" }), Created);
        var supB = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCC-NH-B", supplierName = "Công ty Cát B",
            taxCode = "0109991002" }), Created);
        await TenantScenario.Ok(userAdmin.Post("/api/v1/core/portal-users", new { userType = "VENDOR", partnerId = supA.Id, userName = "ncc.nh.a",
            email = "ncc.nh.a@example.test", fullName = "Cổng NCC A", initialPassword = TenantScenario.Password, legalEntityIds = new[] { t.LegalEntityId } }),
            Created);

        // ------------------------------------------------------------------ request
        Assert.Equal("FORBIDDEN", (await approver.Post($"/api/v1/pur/suppliers/{supA.Id}/bank-changes", new { bankName = "VCB", bankAccountNo = "0011001234567",
            bankAccountName = "CONG TY THEP A", reason = "Đổi ngân hàng" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await buyer.Post($"/api/v1/pur/suppliers/{supA.Id}/bank-changes", new { bankName = "VCB", bankAccountNo = "12",
            bankAccountName = "CONG TY THEP A", reason = "Đổi ngân hàng" })).ErrorCode);
        var change = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/suppliers/{supA.Id}/bank-changes", new { bankName = "Vietcombank",
            bankAccountNo = "0011 0012 34567", bankAccountName = "CONG TY THEP A", reason = "Nhà cung cấp gửi công văn đổi tài khoản" }), Created);
        Assert.Equal(("PENDING", "0011001234567"), (change.Data.GetProperty("status").GetString(), change.Data.GetProperty("bankAccountNo").GetString()));
        Assert.Equal("PUR_BANK_CHANGE_PENDING", (await buyer.Post($"/api/v1/pur/suppliers/{supA.Id}/bank-changes", new { bankName = "BIDV",
            bankAccountNo = "9999888877", bankAccountName = "CONG TY THEP A", reason = "Lần hai" })).ErrorCode);
        var beforeApproval = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/suppliers/{supA.Id}"), Ok);
        Assert.Equal(JsonValueKind.Null, beforeApproval.Data.GetProperty("bankAccountNoMasked").ValueKind);   // nothing applies before approval

        // ------------------------------------------------------------------ segregation of duties
        Assert.Equal("FORBIDDEN", (await buyer.Post($"/api/v1/pur/supplier-bank-changes/{change.Id}/approve")).ErrorCode);
        Assert.Equal("STEP_UP_REQUIRED", (await approver.Post($"/api/v1/pur/supplier-bank-changes/{change.Id}/approve")).ErrorCode);
        Assert.Equal("SOD_PORTAL_ACCOUNT_CREATOR", (await userAdmin.Post($"/api/v1/pur/supplier-bank-changes/{change.Id}/approve")).ErrorCode);
        var own = await TenantScenario.Ok(both.Post($"/api/v1/pur/suppliers/{supB.Id}/bank-changes", new { bankName = "ACB", bankAccountNo = "55556666",
            bankAccountName = "CONG TY CAT B", reason = "Đổi tài khoản" }), Created);
        Assert.Equal("SOD_VIOLATION", (await both.Post($"/api/v1/pur/supplier-bank-changes/{own.Id}/approve")).ErrorCode);
        await approver.StepUp(TenantScenario.NewPassword);
        var approved = await TenantScenario.Ok(approver.Post($"/api/v1/pur/supplier-bank-changes/{change.Id}/approve"), Ok);
        Assert.Equal("APPROVED", approved.Data.GetProperty("status").GetString());
        var supplier = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/suppliers/{supA.Id}"), Ok);
        Assert.Equal(("Vietcombank", "*********4567", "CONG TY THEP A"), (supplier.Data.GetProperty("bankName").GetString(),
            supplier.Data.GetProperty("bankAccountNoMasked").GetString(), supplier.Data.GetProperty("bankAccountName").GetString()));
        Assert.Equal("INVALID_TRANSITION", (await approver.Post($"/api/v1/pur/supplier-bank-changes/{change.Id}/approve")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await approver.Post($"/api/v1/pur/supplier-bank-changes/{own.Id}/reject", new { })).ErrorCode);
        var rejected = await TenantScenario.Ok(approver.Post($"/api/v1/pur/supplier-bank-changes/{own.Id}/reject", new { reason = "Chưa có công văn gốc" }), Ok);
        Assert.Equal("REJECTED", rejected.Data.GetProperty("status").GetString());
        // a viewer without the bank permissions sees the number masked
        var viewerRole = await RoleAsync(t, "PUR_VIEW", "pur.supplier.view");
        var (viewer, _) = await UserAsync(t, "bankviewer", viewerRole);
        var listed = await TenantScenario.Ok(viewer.Get($"/api/v1/pur/suppliers/{supA.Id}/bank-changes"), Ok);
        Assert.Equal("*********4567", Assert.Single(listed.Data.EnumerateArray()).GetProperty("bankAccountNo").GetString());

        // ------------------------------------------------------------------ the database refuses an approval by the requester too
        var tenantId = await TenantIdAsync(t);
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("""
                UPDATE pur.SupplierBankChange SET Status = 'APPROVED', ReviewedBy = CreatedBy, ReviewedAt = SYSUTCDATETIME() WHERE Id = @Id;
                """, new { own.Id }));
            Assert.Equal(547, e.Number);
            return 0;
        });

        // ------------------------------------------------------------------ periodic review of portal accounts: creator and last sign-in
        Assert.Equal("FORBIDDEN", (await buyer.Get("/api/v1/core/portal-users/review")).ErrorCode);
        var review = await TenantScenario.Ok(userAdmin.Get("/api/v1/core/portal-users/review?userType=VENDOR"), Ok);
        var account = Assert.Single(review.Data.EnumerateArray());
        Assert.Equal(("ncc.nh.a", supA.Id, "VENDOR"), (account.GetProperty("userName").GetString(), account.GetProperty("partnerId").GetInt64(),
            account.GetProperty("userType").GetString()));
        Assert.Equal("bankuseradm", account.GetProperty("createdByName").GetString());
        Assert.Equal(JsonValueKind.Null, account.GetProperty("lastLoginAt").ValueKind);
        await t.SignInAsync(Api, "ncc.nh.a");
        var again = Assert.Single((await TenantScenario.Ok(userAdmin.Get("/api/v1/core/portal-users/review?userType=VENDOR"), Ok)).Data.EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, again.GetProperty("lastLoginAt").ValueKind);
        Assert.Equal("VALIDATION_ERROR", (await userAdmin.Get("/api/v1/core/portal-users/review?userType=INTERNAL")).ErrorCode);
    }
}
