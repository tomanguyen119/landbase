using System.Net;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-088: closing a lead as lost needs a reason from the tenant catalogue CRM_LOST_REASON (2 levels, deactivated items refused, other
/// tenants' items unknown); reopening needs crm.lead.reopen and is audited; both publish Lead.StatusChanged as before. Customer tags
/// (CRM_CUSTOMER_TAG) are added / removed with crm.customer.update, audited, filter the customer list and stay per tenant. The LEADS
/// dataset of the Report Studio carries the lost reason with the tenant's label.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class CrmLostReasonTagTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private async Task<ApiUser> UserAsync(TenantScenario t, string name, params string[] permissions)
    {
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = name.ToUpperInvariant(), name, permissions }), Created)).Id;
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private async Task<long> TenantIdAsync(TenantScenario t)
    {
        await using var c = new SqlConnection(db.AdminDbConnectionString);
        return await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
    }

    /// <summary>System connection: reads across row-level security (audit and outbox rows of the tenant).</summary>
    private async Task<SqlConnection> SystemAsync()
    {
        var c = new SqlConnection(db.SystemConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return c;
    }

    private async Task<List<string>> AuditAsync(long tenantId, string entity, long id)
    {
        await using var c = await SystemAsync();
        return (await c.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE TenantId = @tenantId AND EntityName = @entity AND EntityId = @id ORDER BY Id",
            new { tenantId, entity, id })).ToList();
    }

    /// <summary>(fromStatus, toStatus) of the Lead.StatusChanged events of one lead, in order.</summary>
    private async Task<List<string>> StatusEventsAsync(long tenantId, long leadId)
    {
        await using var c = await SystemAsync();
        return (await c.QueryAsync<string>($"""
                SELECT CONCAT({SqlCompat.JsonValue("PayloadJson", "$.fromStatus")}, '>', {SqlCompat.JsonValue("PayloadJson", "$.toStatus")}) FROM core.OutboxMessage
                WHERE TenantId = @tenantId AND EventType = 'Lead.StatusChanged' AND {SqlCompat.JsonValue("PayloadJson", "$.leadId")} = @leadId ORDER BY Id;
                """, new { tenantId, leadId = leadId.ToString() })).ToList();
    }

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static JsonElement Item(ApiUser.Result r, string code) => r.Data.EnumerateArray().Single(i => i.GetProperty("code").GetString() == code);

    [SkippableFact]
    public async Task Leads_close_lost_with_a_catalogue_reason_reopen_with_permission_and_the_studio_shows_the_label()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var t2 = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t);
        var admin = t.Admin;
        var sales = await UserAsync(t, "lostsales", "crm.lead.view", "crm.lead.create", "crm.lead.update", "prj.project.view", "prj.project.create");
        var manager = await UserAsync(t, "lostmgr", "crm.lead.view", "crm.lead.update", "crm.lead.reopen");
        var analyst = await UserAsync(t, "lostbi", "crm.lead.view", "rpt.report.view");
        var otherTenant = await UserAsync(t2, "lostmgr2", "crm.lead.view", "crm.lead.update", "crm.lead.reopen");

        // Seeded system reasons (2 levels allowed); a tenant adds a detail reason and a reason it later deactivates.
        var reasons = await TenantScenario.Ok(sales.Get("/api/v1/core/catalogues/CRM_LOST_REASON/items"), Ok);
        Assert.Equal(["PRICE", "LOCATION", "LEGAL", "FINANCE", "OTHER_PROJECT", "UNREACHABLE", "OTHER"],
            reasons.Data.EnumerateArray().Select(i => i.GetProperty("code").GetString()).ToArray());
        Assert.Equal("Giá", Item(reasons, "PRICE").GetProperty("label").GetString());
        await TenantScenario.Ok(admin.Post("/api/v1/core/catalogues/CRM_LOST_REASON/items", new { code = "PRICE_TOO_HIGH", label = "Giá cao hơn dự án cạnh tranh",
            parentCode = "PRICE" }), Created);
        var weather = await TenantScenario.Ok(admin.Post("/api/v1/core/catalogues/CRM_LOST_REASON/items", new { code = "WEATHER", label = "Thời tiết" }), Created);
        await TenantScenario.Ok(admin.Post($"/api/v1/core/catalogues/items/{weather.Id}/deactivate"), Ok);
        await TenantScenario.Ok(t2.Admin.Post("/api/v1/core/catalogues/CRM_LOST_REASON/items", new { code = "T2_ONLY", label = "Chỉ tenant 2" }), Created);

        // Leads of a project (the studio shows leads without a project only to viewers of every project).
        var project = (await TenantScenario.Ok(sales.Post("/api/v1/prj/projects", new { projectCode = "LOST1", projectName = "Dự án LOST1",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        async Task<ApiUser.Result> LeadAsync(string email) => await TenantScenario.Ok(sales.Post("/api/v1/crm/leads",
            new { projectId = project, fullName = "Khách " + email, email, sourceChannel = "WEBSITE" }), Created);
        var lead = await LeadAsync("a@lost.vn");
        var lead2 = await LeadAsync("b@lost.vn");
        await LeadAsync("c@lost.vn");

        // ------------------------------------------------------------------ the reason is required, must be active and of this tenant
        var close = $"/api/v1/crm/leads/{lead.Id}/close-lost";
        Assert.Equal("VALIDATION_ERROR", (await sales.Post(close, new { note = "Không mua", rowVersion = Rv(lead) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post(close, new { lostReasonCode = "NOPE", rowVersion = Rv(lead) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post(close, new { lostReasonCode = "WEATHER", rowVersion = Rv(lead) })).ErrorCode);   // deactivated
        Assert.Equal("VALIDATION_ERROR", (await sales.Post(close, new { lostReasonCode = "T2_ONLY", rowVersion = Rv(lead) })).ErrorCode);  // other tenant
        Assert.Equal("FORBIDDEN", (await analyst.Post(close, new { lostReasonCode = "PRICE", rowVersion = Rv(lead) })).ErrorCode);
        var lost = await TenantScenario.Ok(sales.Post(close, new { lostReasonCode = "price_too_high", note = "So với dự án bên cạnh", rowVersion = Rv(lead) }), Ok);
        Assert.Equal(("LOST", "PRICE_TOO_HIGH", "So với dự án bên cạnh"), (lost.Data.GetProperty("status").GetString(),
            lost.Data.GetProperty("lostReasonCode").GetString(), lost.Data.GetProperty("statusReason").GetString()));
        // the generic status endpoint follows the same rule (a top-level reason, no note)
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/leads/{lead2.Id}/status", new { status = "LOST", reason = "x", rowVersion = Rv(lead2) })).ErrorCode);
        await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{lead2.Id}/status", new { status = "LOST", lostReasonCode = "PRICE", rowVersion = Rv(lead2) }), Ok);

        // ------------------------------------------------------------------ reopen: own permission, audited, Lead.StatusChanged published
        Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/crm/leads/{lead.Id}/reopen", new { reason = "Gọi lại", rowVersion = Rv(lost) })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/crm/leads/{lead.Id}/status", new { status = "CONTACTING", rowVersion = Rv(lost) })).ErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherTenant.Post($"/api/v1/crm/leads/{lead.Id}/reopen", new { rowVersion = Rv(lost) })).Status);
        var reopened = await TenantScenario.Ok(manager.Post($"/api/v1/crm/leads/{lead.Id}/reopen", new { reason = "Khách gọi lại", rowVersion = Rv(lost) }), Ok);
        Assert.Equal("CONTACTING", reopened.Data.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, reopened.Data.GetProperty("lostReasonCode").ValueKind);
        Assert.Equal("INVALID_TRANSITION", (await manager.Post($"/api/v1/crm/leads/{lead.Id}/reopen", new { rowVersion = Rv(reopened) })).ErrorCode);
        Assert.Equal(["CREATE", "CLOSE_LOST", "REOPEN"], await AuditAsync(tenantId, "crm.Lead", lead.Id));
        Assert.Equal(["NEW>LOST", "LOST>CONTACTING"], await StatusEventsAsync(tenantId, lead.Id));
        Assert.Equal(["NEW>LOST"], await StatusEventsAsync(tenantId, lead2.Id));
        // used reasons can no longer be deleted
        var priceId = Item(reasons, "PRICE").GetProperty("id").GetInt64();
        Assert.Equal("CATALOGUE_ITEM_IN_USE", (await admin.Delete($"/api/v1/core/catalogues/items/{priceId}")).ErrorCode);

        // ------------------------------------------------------------------ Report Studio: LostReasonCode with the tenant label
        var ds = await TenantScenario.Ok(analyst.Get("/api/v1/rpt/studio/datasets"), Ok);
        var col = ds.Data.EnumerateArray().Single(d => d.GetProperty("code").GetString() == "LEADS").GetProperty("columns").EnumerateArray()
            .Single(c => c.GetProperty("key").GetString() == "LostReasonCode");
        Assert.Equal("CRM_LOST_REASON", col.GetProperty("catalogue").GetString());
        var r = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/query", new
        {
            dataset = "LEADS", dimensions = new[] { "LostReasonCode" }, measures = new[] { new { column = "Id", agg = "count" } },
            filters = Array.Empty<object>(), sort = Array.Empty<object>(), limit = 100,
        }), Ok);
        Assert.True(r.Data.GetProperty("rows").GetArrayLength() > 0, r.ToString());
        var rows = r.Data.GetProperty("rows").EnumerateArray().ToDictionary(x => x[0].ValueKind == JsonValueKind.Null ? "-" : x[0].GetString()!, x => x[1].GetInt64());
        Assert.Equal(new Dictionary<string, long> { ["PRICE"] = 1, ["-"] = 2 }, rows);
        Assert.Equal("Giá", r.Data.GetProperty("labels").GetProperty("LostReasonCode").GetProperty("PRICE").GetString());
    }

    [SkippableFact]
    public async Task Customer_tags_are_added_removed_audited_filter_the_list_and_stay_per_tenant()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var t2 = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t);
        var sales = await UserAsync(t, "tagsales", "crm.customer.view", "crm.customer.create", "crm.customer.update", "crm.consent.view", "crm.consent.manage");
        var reader = await UserAsync(t, "tagreader", "crm.customer.view");
        var otherTenant = await UserAsync(t2, "tagsales2", "crm.customer.view", "crm.customer.update");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_CRM", workflowName = "Duyệt quy tắc CRM",
            documentType = "BUSINESS_RULE", variant = "CRM", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "DPO", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        var rule = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "CRM_CONSENT_PURPOSES",
            scopeLegalEntityId = t.LegalEntityId, value = new { policyVersion = "2026.1", purposes = new object[]
                { new { code = "CONTRACT", name = "Hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE" } } } },
            legalReference = "Luật BVDLCN 91/2025/QH15, Nghị định 356/2025/NĐ-CP (test)", effectiveFrom = DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd") }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{rule.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{rule.Id}/approve"), Ok);
        async Task<long> CustomerAsync(string name, string phone) =>
            (await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new { customerType = "INDIVIDUAL", fullName = name, nationalityCode = "VN",
                contactPoints = new[] { new { channel = "PHONE", value = phone, isPrimary = true } },
                consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } } }), Created)).Id;
        var c1 = await CustomerAsync("Nguyễn Văn Thẻ", "0913000001");
        var c2 = await CustomerAsync("Trần Thị Nhãn", "0913000002");
        var c3 = await CustomerAsync("Lê Không Thẻ", "0913000003");

        // Tags are tenant catalogue items with a colour; none are seeded.
        Assert.Equal(0, (await TenantScenario.Ok(sales.Get("/api/v1/core/catalogues/CRM_CUSTOMER_TAG/items"), Ok)).Data.GetArrayLength());
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/catalogues/CRM_CUSTOMER_TAG/items", new { code = "VIP", label = "Khách VIP", colorHex = "#C0392B" }), Created);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/catalogues/CRM_CUSTOMER_TAG/items", new { code = "INVESTOR", label = "Nhà đầu tư" }), Created);
        var old = await TenantScenario.Ok(t.Admin.Post("/api/v1/core/catalogues/CRM_CUSTOMER_TAG/items", new { code = "OLD", label = "Thẻ cũ" }), Created);
        await TenantScenario.Ok(t2.Admin.Post("/api/v1/core/catalogues/CRM_CUSTOMER_TAG/items", new { code = "T2_TAG", label = "Tenant 2" }), Created);

        string Tags(string path) => "/api/v1/crm/customers/" + path;
        Assert.Equal("FORBIDDEN", (await reader.Post(Tags($"{c1}/tags"), new { tagCode = "VIP" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post(Tags($"{c1}/tags"), new { tagCode = "NOPE" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post(Tags($"{c1}/tags"), new { tagCode = "T2_TAG" })).ErrorCode);   // other tenant's item
        Assert.Equal(["VIP"], (await TenantScenario.Ok(sales.Post(Tags($"{c1}/tags"), new { tagCode = "vip" }), Ok)).Data.EnumerateArray()
            .Select(x => x.GetString()).ToArray());
        await TenantScenario.Ok(sales.Post(Tags($"{c1}/tags"), new { tagCode = "VIP" }), Ok);   // again: no change, no duplicate
        await TenantScenario.Ok(sales.Post(Tags($"{c1}/tags"), new { tagCode = "INVESTOR" }), Ok);
        await TenantScenario.Ok(sales.Post(Tags($"{c2}/tags"), new { tagCode = "INVESTOR" }), Ok);
        await TenantScenario.Ok(sales.Post(Tags($"{c2}/tags"), new { tagCode = "OLD" }), Ok);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/catalogues/items/{old.Id}/deactivate"), Ok);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post(Tags($"{c3}/tags"), new { tagCode = "OLD" })).ErrorCode);   // deactivated: not for new entry

        // Detail and list carry the tags; the list filters by any / all of them (codes, even of a deactivated tag).
        var detail = await TenantScenario.Ok(reader.Get(Tags($"{c1}")), Ok);
        Assert.Equal(["INVESTOR", "VIP"], detail.Data.GetProperty("tags").EnumerateArray().Select(x => x.GetString()).ToArray());
        static long[] Ids(ApiUser.Result r) => r.Data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Order().ToArray();
        Assert.Equal([c1], Ids(await TenantScenario.Ok(reader.Get("/api/v1/crm/customers?tags=VIP"), Ok)));
        Assert.Equal([c1, c2], Ids(await TenantScenario.Ok(reader.Get("/api/v1/crm/customers?tags=VIP,INVESTOR"), Ok)));
        Assert.Equal([c1], Ids(await TenantScenario.Ok(reader.Get("/api/v1/crm/customers?tags=VIP,INVESTOR&tagMatch=ALL"), Ok)));
        Assert.Equal([c2], Ids(await TenantScenario.Ok(reader.Get("/api/v1/crm/customers?tags=OLD"), Ok)));
        Assert.Equal("VALIDATION_ERROR", (await reader.Get("/api/v1/crm/customers?tags=VIP&tagMatch=SOME")).ErrorCode);
        var list = await TenantScenario.Ok(reader.Get("/api/v1/crm/customers"), Ok);
        Assert.Equal(["INVESTOR", "OLD"], list.Data.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == c2)
            .GetProperty("tags").EnumerateArray().Select(x => x.GetString()).ToArray());

        // Remove (also a deactivated tag); removing a tag the customer does not have is NOT_FOUND; re-adding works.
        Assert.Equal("FORBIDDEN", (await reader.Delete(Tags($"{c1}/tags/VIP"))).ErrorCode);
        Assert.Equal(["INVESTOR"], (await TenantScenario.Ok(sales.Delete(Tags($"{c1}/tags/VIP")), Ok)).Data.EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal(HttpStatusCode.NotFound, (await sales.Delete(Tags($"{c1}/tags/VIP"))).Status);
        await TenantScenario.Ok(sales.Delete(Tags($"{c2}/tags/OLD")), Ok);
        Assert.Empty(Ids(await TenantScenario.Ok(reader.Get("/api/v1/crm/customers?tags=VIP"), Ok)));
        await TenantScenario.Ok(sales.Post(Tags($"{c1}/tags"), new { tagCode = "VIP" }), Ok);
        Assert.Equal([c1], Ids(await TenantScenario.Ok(reader.Get("/api/v1/crm/customers?tags=VIP"), Ok)));
        Assert.Equal(["TAG_ADD", "TAG_ADD", "TAG_REMOVE", "TAG_ADD"], (await AuditAsync(tenantId, "crm.Customer", c1)).Where(a => a.StartsWith("TAG_")).ToList());

        // Tenant isolation: another tenant neither sees nor tags the customer, and its list filter finds nothing.
        Assert.Equal(HttpStatusCode.NotFound, (await otherTenant.Post(Tags($"{c1}/tags"), new { tagCode = "T2_TAG" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await otherTenant.Delete(Tags($"{c1}/tags/VIP"))).Status);
        Assert.Empty(Ids(await TenantScenario.Ok(otherTenant.Get("/api/v1/crm/customers?tags=VIP"), Ok)));
    }
}
