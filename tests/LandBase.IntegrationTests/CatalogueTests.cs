using System.Net;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-082 part A: tenant catalogues. System items are seeded on first use (the old enum values, so existing data stays valid); a tenant adds,
/// relabels, reorders and deactivates items; the code never changes; deactivated items are refused for new entry but stay readable; only an item
/// never used is deleted; the ticket categories are locked system items with tenant sub-categories; tenants never see each other's items.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class CatalogueTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private async Task<ApiUser> UserWithRoleAsync(TenantScenario t, string name, params string[] permissions)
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

    private static string[] Codes(ApiUser.Result r) => r.Data.EnumerateArray().Select(i => i.GetProperty("code").GetString()!).ToArray();
    private static JsonElement Item(ApiUser.Result r, string code) => r.Data.EnumerateArray().Single(i => i.GetProperty("code").GetString() == code);

    [SkippableFact]
    public async Task Catalogues_keep_codes_immutable_hide_deactivated_items_delete_only_unused_ones_and_stay_per_tenant()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;   // core.catalogue.manage is implicit for tenant administrators
        var sales = await UserWithRoleAsync(t, "catsales", "crm.lead.view", "crm.lead.create", "crm.activity.view", "crm.activity.manage",
            "mkt.campaign.view", "mkt.campaign.manage");

        // ------------------------------------------------------------------ types and seeded system items (the former enum values)
        var types = await TenantScenario.Ok(admin.Get("/api/v1/core/catalogues/types"), Ok);
        Assert.Contains("CRM_LEAD_SOURCE", types.Data.EnumerateArray().Select(x => x.GetProperty("typeCode").GetString()));
        Assert.Equal("FORBIDDEN", (await sales.Get("/api/v1/core/catalogues/types")).ErrorCode);
        var sources = await TenantScenario.Ok(sales.Get("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items"), Ok);   // reading: any internal user
        Assert.Equal(12, sources.Data.GetArrayLength());
        Assert.Equal("WEBSITE", Codes(sources)[0]);
        Assert.True(Item(sources, "HOTLINE").GetProperty("isSystem").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Get("/api/v1/core/catalogues/NO_SUCH_TYPE/items")).Status);

        // An old value still works for new records (migrated field accepts it).
        var lead1 = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { legalEntityId = t.LegalEntityId, fullName = "Khách cũ", email = "a@cat.vn",
            sourceChannel = "website" }), Created);
        Assert.Equal("WEBSITE", lead1.Data.GetProperty("sourceChannel").GetString());

        // ------------------------------------------------------------------ create, validation, duplicate
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items", new { code = "RADIO", label = "Radio" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items", new { code = "có dấu", label = "x" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items", new { code = "RADIO", label = "" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items",
            new { code = "RADIO", label = "Radio", colorHex = "red" })).ErrorCode);
        Assert.Equal("CATALOGUE_CHILDREN_NOT_ALLOWED", (await admin.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items",
            new { code = "RADIO_FM", label = "FM", parentCode = "WEBSITE" })).ErrorCode);
        var radio = await TenantScenario.Ok(admin.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items",
            new { code = "radio", label = "Đài phát thanh", sortOrder = 5, colorHex = "#aa3300" }), Created);
        Assert.Equal(("RADIO", "#AA3300", false, false), (radio.Data.GetProperty("code").GetString(), radio.Data.GetProperty("colorHex").GetString(),
            radio.Data.GetProperty("isSystem").GetBoolean(), radio.Data.GetProperty("isUsed").GetBoolean()));
        Assert.Equal("CATALOGUE_CODE_EXISTS", (await admin.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items", new { code = "RADIO", label = "Trùng" })).ErrorCode);
        Assert.Equal("RADIO", Codes(await TenantScenario.Ok(sales.Get("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items"), Ok))[0]);   // sort order 5 first

        // ------------------------------------------------------------------ relabel / reorder; the code cannot change
        var relabelled = await TenantScenario.Ok(admin.Put($"/api/v1/core/catalogues/items/{radio.Id}", new { code = "TV", label = "Radio FM", sortOrder = 200,
            rowVersion = radio.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal(("RADIO", "Radio FM", 200), (relabelled.Data.GetProperty("code").GetString(), relabelled.Data.GetProperty("label").GetString(),
            relabelled.Data.GetProperty("sortOrder").GetInt32()));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.Put($"/api/v1/core/catalogues/items/{radio.Id}", new { label = "Cũ",
            rowVersion = radio.Data.GetProperty("rowVersion").GetString() })).Status);   // stale row version
        long tenantId;
        await using (var sys = new SqlConnection(db.SystemConnectionString))
        {
            await sys.OpenAsync();
            await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
            tenantId = await sys.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
        }
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId;", new { tenantId });
            var denied = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE core.CatalogueItem SET ItemCode = N'TV' WHERE Id = @Id", new { radio.Id }));
            Assert.Contains("denied", denied.Message, StringComparison.OrdinalIgnoreCase);   // DENY UPDATE (ItemCode) for the runtime account
            await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE core.CatalogueItem WHERE Id = @Id", new { radio.Id }));
        }

        // ------------------------------------------------------------------ use → cannot delete; deactivate → refused for new entry, history kept
        var lead2 = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { legalEntityId = t.LegalEntityId, fullName = "Khách nghe đài", email = "b@cat.vn",
            sourceChannel = "RADIO" }), Created);
        Assert.Equal("CATALOGUE_ITEM_IN_USE", (await admin.Delete($"/api/v1/core/catalogues/items/{radio.Id}")).ErrorCode);
        Assert.Equal("CATALOGUE_ITEM_IN_USE", (await admin.Delete($"/api/v1/core/catalogues/items/{Item(sources, "OTHER").GetProperty("id").GetInt64()}")).ErrorCode);
        var off = await TenantScenario.Ok(admin.Post($"/api/v1/core/catalogues/items/{radio.Id}/deactivate"), Ok);
        Assert.False(off.Data.GetProperty("isActive").GetBoolean());
        Assert.DoesNotContain("RADIO", Codes(await TenantScenario.Ok(sales.Get("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items"), Ok)));
        Assert.Contains("RADIO", Codes(await TenantScenario.Ok(sales.Get("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items?includeInactive=true"), Ok)));
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/crm/leads", new { legalEntityId = t.LegalEntityId, fullName = "Mới", email = "c@cat.vn",
            sourceChannel = "RADIO" })).ErrorCode);
        Assert.Equal("RADIO", (await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/{lead2.Id}"), Ok)).Data.GetProperty("sourceChannel").GetString());
        await TenantScenario.Ok(admin.Post($"/api/v1/core/catalogues/items/{radio.Id}/activate"), Ok);

        // An unused tenant item is deleted (soft) and disappears; its code may be created again.
        var tv = await TenantScenario.Ok(admin.Post("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items", new { code = "TV", label = "Truyền hình" }), Created);
        await TenantScenario.Ok(admin.Delete($"/api/v1/core/catalogues/items/{tv.Id}"), Ok);
        Assert.DoesNotContain("TV", Codes(await TenantScenario.Ok(admin.Get("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items?includeInactive=true"), Ok)));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Delete($"/api/v1/core/catalogues/items/{tv.Id}")).Status);

        // Campaign channel shares the lead-source list; activity types and outcomes are catalogues too.
        var camp = await TenantScenario.Ok(sales.Post("/api/v1/mkt/campaigns", new { legalEntityId = t.LegalEntityId, campaignCode = "RADIO26",
            campaignName = "Quảng cáo radio", channel = "RADIO", startDate = DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd") }), Created);
        Assert.Equal("RADIO", camp.Data.GetProperty("channel").GetString());
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/mkt/campaigns", new { legalEntityId = t.LegalEntityId, campaignCode = "X26",
            campaignName = "Kênh lạ", channel = "PIGEON", startDate = DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd") })).ErrorCode);
        await TenantScenario.Ok(admin.Post("/api/v1/core/catalogues/CRM_ACTIVITY_OUTCOME/items", new { code = "INTERESTED", label = "Quan tâm" }), Created);
        var act = await TenantScenario.Ok(sales.Post("/api/v1/crm/activities", new { leadId = lead2.Id, activityType = "SITE_VISIT", subject = "Xem nhà mẫu" }), Created);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/activities/{act.Id}/done", new { outcomeCode = "NOPE" })).ErrorCode);
        var done = await TenantScenario.Ok(sales.Post($"/api/v1/crm/activities/{act.Id}/done", new { outcomeCode = "INTERESTED" }), Ok);
        Assert.Equal("INTERESTED", done.Data.GetProperty("outcomeCode").GetString());
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/crm/activities", new { leadId = lead2.Id, activityType = "TELEPATHY", subject = "x" })).ErrorCode);

        // ------------------------------------------------------------------ two levels, locked system items (ticket categories)
        var cats = await TenantScenario.Ok(admin.Get("/api/v1/core/catalogues/CS_TICKET_CATEGORY/items"), Ok);
        Assert.Equal(9, cats.Data.GetArrayLength());
        var complaint = Item(cats, "COMPLAINT").GetProperty("id").GetInt64();
        Assert.Equal("CATALOGUE_SYSTEM_LOCKED", (await admin.Post($"/api/v1/core/catalogues/items/{complaint}/deactivate")).ErrorCode);
        Assert.Equal("CATALOGUE_CUSTOM_NOT_ALLOWED", (await admin.Post("/api/v1/core/catalogues/CS_TICKET_CATEGORY/items", new { code = "NEW_ROOT", label = "x" })).ErrorCode);
        var noise = await TenantScenario.Ok(admin.Post("/api/v1/core/catalogues/CS_TICKET_CATEGORY/items",
            new { code = "NOISE", label = "Tiếng ồn", parentCode = "COMPLAINT" }), Created);
        Assert.Equal("COMPLAINT", noise.Data.GetProperty("parentCode").GetString());
        var tree = Codes(await TenantScenario.Ok(admin.Get("/api/v1/core/catalogues/CS_TICKET_CATEGORY/items"), Ok)).ToList();
        Assert.Equal(tree.IndexOf("COMPLAINT") + 1, tree.IndexOf("NOISE"));   // children follow their parent
        await TenantScenario.Ok(admin.Put($"/api/v1/core/catalogues/items/{complaint}", new { label = "Phàn nàn / khiếu nại",
            rowVersion = Item(cats, "COMPLAINT").GetProperty("rowVersion").GetString() }), Ok);   // system item: relabel allowed

        // ------------------------------------------------------------------ tenant isolation
        var other = await TenantScenario.CreateAsync(db, Api);
        Assert.DoesNotContain("RADIO", Codes(await TenantScenario.Ok(other.Admin.Get("/api/v1/core/catalogues/CRM_LEAD_SOURCE/items?includeInactive=true"), Ok)));
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.Post($"/api/v1/core/catalogues/items/{radio.Id}/deactivate")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.Delete($"/api/v1/core/catalogues/items/{noise.Id}")).Status);
        Assert.Equal("Khiếu nại", Item(await TenantScenario.Ok(other.Admin.Get("/api/v1/core/catalogues/CS_TICKET_CATEGORY/items"), Ok), "COMPLAINT")
            .GetProperty("label").GetString());
    }
}
