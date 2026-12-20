using System.Net;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 19 end-to-end (M07 slice 1, ADR-026): campaigns DRAFT → ACTIVE ⇄ PAUSED → ENDED; costs recorded only on a campaign that has run and
/// voided, never edited; leads attributed to a running campaign of their own legal entity / project at creation (fixed); cost per lead /
/// conversion from the recorded costs only.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class MarketingTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");
    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserWithRoleAsync(TenantScenario t, string name, long roleId, long le)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, le);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { le } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = le.ToString();
        return u;
    }

    [SkippableFact]
    public async Task Campaigns_record_costs_and_attribute_leads()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var le2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        var mktRole = await RoleAsync(t, "MARKETING", "prj.project.view", "prj.project.create", "mkt.campaign.view", "mkt.campaign.manage",
            "mkt.cost.manage", "crm.lead.view", "crm.lead.create", "crm.lead.update");
        var viewRole = await RoleAsync(t, "MKT_VIEW", "mkt.campaign.view");
        var mkt = await UserWithRoleAsync(t, "mkt", mktRole, t.LegalEntityId);
        var mkt2 = await UserWithRoleAsync(t, "mkt2", mktRole, le2);
        var viewer = await UserWithRoleAsync(t, "mktview", viewRole, t.LegalEntityId);

        var project = (await TenantScenario.Ok(mkt.Post("/api/v1/prj/projects", new { projectCode = "MKT1", projectName = "Dự án MKT",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var other = (await TenantScenario.Ok(mkt.Post("/api/v1/prj/projects", new { projectCode = "MKT2", projectName = "Dự án khác",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;

        // ------------------------------------------------------------------ campaign lifecycle
        var body = new { projectId = (long?)project, campaignCode = "FB-T12", campaignName = "Facebook tháng 12", channel = "FACEBOOK",
            utmCampaign = (string?)"fb_t12", startDate = Today, endDate = (string?)null, plannedBudget = 100_000_000m, rowVersion = (string?)null };
        var c = await TenantScenario.Ok(mkt.Post("/api/v1/mkt/campaigns", body), Created);
        Assert.Equal("DRAFT", c.Data.GetProperty("status").GetString());
        Assert.Equal("MKT_CAMPAIGN_EXISTS", (await mkt.Post("/api/v1/mkt/campaigns", body with { campaignCode = "FB-T12B" })).ErrorCode);   // same UTM
        Assert.Equal("VALIDATION_ERROR", (await mkt.Post("/api/v1/mkt/campaigns", body with { campaignCode = "X1", channel = "RADIO" })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await viewer.Post("/api/v1/mkt/campaigns", body with { campaignCode = "X2", utmCampaign = "x2" })).ErrorCode);

        // A draft takes neither costs nor leads.
        Assert.Equal("MKT_CAMPAIGN_NOT_RUN", (await mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/costs", new { costDate = Today, amount = 5_000_000m,
            description = "Quảng cáo" })).ErrorCode);
        var leadBody = new { projectId = (long?)project, fullName = "Khách chiến dịch", phone = "0901 000 001", sourceChannel = "FACEBOOK",
            campaignId = (long?)c.Id };
        Assert.Equal("VALIDATION_ERROR", (await mkt.Post("/api/v1/crm/leads", leadBody)).ErrorCode);

        c = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/activate", new { rowVersion = Rv(c) }), Ok);
        Assert.Equal("ACTIVE", c.Data.GetProperty("status").GetString());
        Assert.Equal("MKT_CAMPAIGN_LOCKED", (await mkt.Put($"/api/v1/mkt/campaigns/{c.Id}", body with { channel = "GOOGLE", rowVersion = Rv(c) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/pause", new { rowVersion = Rv(c) })).ErrorCode);   // reason
        c = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/pause", new { rowVersion = Rv(c), reason = "Tạm dừng chờ nội dung mới" }), Ok);
        c = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/resume", new { rowVersion = Rv(c) }), Ok);

        // ------------------------------------------------------------------ leads are attributed at creation, within legal entity and project
        var l1 = await TenantScenario.Ok(mkt.Post("/api/v1/crm/leads", leadBody), Created);
        Assert.Equal(c.Id, l1.Data.GetProperty("campaignId").GetInt64());
        await TenantScenario.Ok(mkt.Post("/api/v1/crm/leads", leadBody with { fullName = "Khách 2", phone = "0901 000 002" }), Created);
        await TenantScenario.Ok(mkt.Post("/api/v1/crm/leads", leadBody with { fullName = "Khách 3", phone = "0901 000 003", projectId = null }), Created);
        Assert.Equal("VALIDATION_ERROR", (await mkt.Post("/api/v1/crm/leads", leadBody with { phone = "0901 000 004", projectId = other })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await mkt2.Post("/api/v1/crm/leads", leadBody with { phone = "0901 000 005", projectId = null })).ErrorCode);
        Assert.Equal(3, (await TenantScenario.Ok(mkt.Get($"/api/v1/crm/leads?campaignId={c.Id}"), Ok)).Data.GetProperty("total").GetInt64());
        Assert.Equal("NOT_FOUND", (await mkt2.Get($"/api/v1/mkt/campaigns/{c.Id}")).ErrorCode);   // other legal entity

        // ------------------------------------------------------------------ costs: recorded, voided, never edited
        c = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/costs", new { costDate = Today, amount = 6_000_000m,
            description = "Quảng cáo Facebook tuần 1", vendorName = "Agency ABC" }), Ok);
        c = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/costs", new { costDate = Today, amount = 9_999_999m,
            description = "Nhập nhầm" }), Ok);
        Assert.Equal("VALIDATION_ERROR", (await mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/costs", new { costDate = DateTime.UtcNow.AddDays(5).ToString("yyyy-MM-dd"),
            amount = 1m, description = "Tương lai" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/costs", new { costDate = Today, amount = -1m, description = "Âm" })).ErrorCode);
        var wrong = c.Data.GetProperty("costs").EnumerateArray().First(x => x.GetProperty("description").GetString() == "Nhập nhầm").GetProperty("id").GetInt64();
        c = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/costs/{wrong}/void", new { reason = "Nhập sai số tiền" }), Ok);
        Assert.Equal("MKT_COST_VOIDED", (await mkt.Post($"/api/v1/mkt/costs/{wrong}/void", new { reason = "Nhập sai số tiền" })).ErrorCode);

        var stats = c.Data.GetProperty("stats");
        Assert.Equal(6_000_000m, stats.GetProperty("costTotal").GetDecimal());
        Assert.Equal(3, stats.GetProperty("leads").GetInt32());
        Assert.Equal(2_000_000m, stats.GetProperty("costPerLead").GetDecimal());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, stats.GetProperty("costPerConversion").ValueKind);
        Assert.Equal(6m, stats.GetProperty("budgetUsedPct").GetDecimal());
        var listed = await TenantScenario.Ok(viewer.Get($"/api/v1/mkt/campaigns?projectId={project}"), Ok);
        Assert.Equal(1, listed.Data.GetProperty("total").GetInt64());

        // ------------------------------------------------------------------ end: final; a draft is cancelled with a reason
        c = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/end", new { rowVersion = Rv(c) }), Ok);
        Assert.Equal(("ENDED", Today), (c.Data.GetProperty("status").GetString(), c.Data.GetProperty("endDate").GetString()));
        Assert.Equal("INVALID_TRANSITION", (await mkt.Post($"/api/v1/mkt/campaigns/{c.Id}/resume", new { rowVersion = Rv(c) })).ErrorCode);
        await TenantScenario.Ok(mkt.Post("/api/v1/crm/leads", leadBody with { fullName = "Khách muộn", phone = "0901 000 006" }), Created);  // late lead
        var d = await TenantScenario.Ok(mkt.Post("/api/v1/mkt/campaigns", body with { campaignCode = "EV-01", channel = "EVENT", utmCampaign = (string?)null }), Created);
        Assert.Equal("VALIDATION_ERROR", (await mkt.Post($"/api/v1/mkt/campaigns/{d.Id}/cancel", new { rowVersion = Rv(d) })).ErrorCode);
        d = await TenantScenario.Ok(mkt.Post($"/api/v1/mkt/campaigns/{d.Id}/cancel", new { rowVersion = Rv(d), reason = "Sự kiện bị hoãn" }), Ok);
        Assert.Equal("CANCELLED", d.Data.GetProperty("status").GetString());

        // ------------------------------------------------------------------ guards below the application
        long tenantId;
        await using (var adm = new SqlConnection(db.AdminDbConnectionString))
            tenantId = await adm.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
        await using var sql = new SqlConnection(db.RuntimeConnectionString);
        await sql.OpenAsync();
        await sql.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId, le = t.LegalEntityId.ToString() });
        var e1 = await Assert.ThrowsAsync<SqlException>(() => sql.ExecuteAsync("UPDATE mkt.CampaignCost SET Amount = 1 WHERE Id = @wrong;", new { wrong }));
        Assert.Equal(230, e1.Number);
        var e2 = await Assert.ThrowsAsync<SqlException>(() => sql.ExecuteAsync("DELETE FROM mkt.Campaign WHERE Id = @Id;", new { d.Id }));
        Assert.Equal(229, e2.Number);
        var e3 = await Assert.ThrowsAsync<SqlException>(() => sql.ExecuteAsync("UPDATE crm.Lead SET CampaignId = NULL WHERE Id = @Id;", new { l1.Id }));
        Assert.Equal(230, e3.Number);
    }
}
