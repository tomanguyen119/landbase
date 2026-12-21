using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules.BusinessModel;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-112 (audit agent A01): enterprise business configuration. A tenant chooses its business model(s), gets a read-only recommendation, applies
/// it (modules only – no role, workflow or permission is created), turns modules on / off with a reason under dependency rules, sees a versioned
/// history (who / when / before / after / why); stale versions are refused; only core.bizconfig.manage with a fresh step-up may change it; tenants
/// never see each other's configuration; hiding a module never blocks the API (historic data stays readable).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AuditBusinessModelTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private const string Base = "/api/v1/core/business-model";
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

    private static int Version(ApiUser.Result r) => r.Data.GetProperty("versionNo").GetInt32();
    private static string[] Strings(JsonElement e) => e.EnumerateArray().Select(x => x.GetString()!).ToArray();
    private static JsonElement Module(ApiUser.Result config, string key) =>
        config.Data.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("key").GetString() == key);
    private static string[] Disabled(ApiUser.Result modules) => Strings(modules.Data.GetProperty("disabledModules"));

    private static async Task<int> RoleCountAsync(ApiUser admin) =>
        (await TenantScenario.Ok(admin.Get("/api/v1/core/roles"), Ok)).Data.GetArrayLength();

    [SkippableFact]
    public async Task Business_model_profile_recommendation_apply_modules_and_history()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;   // core.bizconfig.view / manage are implicit for tenant administrators, admin is stepped up
        var surveyor = await UserWithRoleAsync(t, "bmland", "land.parcel.view");

        // ------------------------------------------------------------------ before any setup: nothing chosen, every module on (old behaviour)
        var config = await TenantScenario.Ok(admin.Get(Base), Ok);
        Assert.Equal(0, Version(config));
        Assert.Equal(0, config.Data.GetProperty("enterpriseTypes").GetArrayLength());
        Assert.All(config.Data.GetProperty("modules").EnumerateArray(), m => Assert.True(m.GetProperty("enabled").GetBoolean()));
        Assert.Empty(Disabled(await TenantScenario.Ok(surveyor.Get($"{Base}/modules"), Ok)));   // any internal user reads the menu filter
        var catalogue = await TenantScenario.Ok(admin.Get($"{Base}/catalogue"), Ok);
        Assert.Equal(10, catalogue.Data.GetProperty("enterpriseTypes").GetArrayLength());
        Assert.Equal(BusinessModelCatalogue.Version, catalogue.Data.GetProperty("version").GetString());

        // ------------------------------------------------------------------ recommendation: read-only, union of the chosen models
        Assert.Equal("VALIDATION_ERROR", (await admin.Get($"{Base}/recommendation")).ErrorCode);   // no types and no profile yet
        Assert.Equal("VALIDATION_ERROR", (await admin.Get($"{Base}/recommendation?types=NOPE")).ErrorCode);
        var rolesBefore = await RoleCountAsync(admin);
        var rec = await TenantScenario.Ok(admin.Get($"{Base}/recommendation?types=developer,CONGLOMERATE"), Ok);
        Assert.Equal(["DEVELOPER", "CONGLOMERATE"], Strings(rec.Data.GetProperty("enterpriseTypes")));
        var recModules = rec.Data.GetProperty("modules").EnumerateArray().ToDictionary(m => m.GetProperty("key").GetString()!, m => m.GetProperty("level").GetString());
        Assert.Equal(("REQUIRED", "REQUIRED", "CORE", "RECOMMENDED"), (recModules["sales"], recModules["budget"], recModules["admin"], recModules["handover"]));
        var roles = rec.Data.GetProperty("roles").EnumerateArray().ToList();
        Assert.Contains(roles, r => r.GetProperty("code").GetString() == "CEO" && !r.GetProperty("existsInTenant").GetBoolean()
            && r.GetProperty("adminRoute").GetString() == "/app/admin/roles");
        Assert.Contains("SALE_CONTRACT", rec.Data.GetProperty("workflows").EnumerateArray().Select(w => w.GetProperty("code").GetString()));
        Assert.Contains("RECEIVABLE_AGING", rec.Data.GetProperty("reports").EnumerateArray().Select(w => w.GetProperty("code").GetString()));
        Assert.Contains(Strings(rec.Data.GetProperty("gaps")), g => g.Contains("Hợp nhất báo cáo tài chính"));
        Assert.Equal(0, Version(await TenantScenario.Ok(admin.Get(Base), Ok)));   // reading changed nothing
        Assert.Equal(rolesBefore, await RoleCountAsync(admin));

        // ------------------------------------------------------------------ set the profile: validation, version, conflict
        Assert.Equal("VALIDATION_ERROR", (await admin.Put($"{Base}/profile", new { enterpriseTypes = new[] { "BROKERAGE" }, expectedVersionNo = 0 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Put($"{Base}/profile", new { enterpriseTypes = Array.Empty<string>(), reason = "Thiết lập ban đầu",
            expectedVersionNo = 0 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Put($"{Base}/profile", new { enterpriseTypes = new[] { "BROKERAGE" }, primaryEnterpriseType = "DEVELOPER",
            reason = "Thiết lập ban đầu", expectedVersionNo = 0 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Put($"{Base}/profile", new { enterpriseTypes = new[] { "BROKERAGE" }, reason = "Thiết lập ban đầu" })).ErrorCode);
        var v1 = await TenantScenario.Ok(admin.Put($"{Base}/profile", new { enterpriseTypes = new[] { "brokerage" }, notes = "Môi giới thứ cấp",
            reason = "Thiết lập ban đầu", expectedVersionNo = 0 }), Ok);
        Assert.Equal((1, "BROKERAGE"), (Version(v1), v1.Data.GetProperty("primaryEnterpriseType").GetString()));
        var stale = await admin.Put($"{Base}/profile", new { enterpriseTypes = new[] { "EXCHANGE" }, reason = "Đổi mô hình", expectedVersionNo = 0 });
        Assert.Equal((HttpStatusCode.Conflict, "BIZCONFIG_VERSION_CONFLICT"), (stale.Status, stale.ErrorCode));
        var same = await TenantScenario.Ok(admin.Put($"{Base}/profile", new { enterpriseTypes = new[] { "BROKERAGE" }, notes = "Môi giới thứ cấp",
            reason = "Lưu lại", expectedVersionNo = 1 }), Ok);
        Assert.Equal(1, Version(same));   // no change, no new version

        // ------------------------------------------------------------------ apply the recommendation: modules only, never roles / permissions
        var meBefore = Strings((await TenantScenario.Ok(surveyor.Get("/api/v1/auth/me"), Ok)).Data.GetProperty("permissions"));
        var applied = await TenantScenario.Ok(admin.Post($"{Base}/apply-recommendation", new { enterpriseTypes = new[] { "BROKERAGE" },
            disableNotRecommended = true, reason = "Áp dụng khuyến nghị cho môi giới", expectedVersionNo = 1 }), Ok);
        var cfg = applied.Data.GetProperty("config");
        Assert.Equal(2, cfg.GetProperty("versionNo").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, cfg.GetProperty("setupCompletedAt").ValueKind);
        var turnedOff = Strings(applied.Data.GetProperty("disabled"));
        Assert.Contains("land", turnedOff);
        Assert.Contains("construction", turnedOff);
        Assert.DoesNotContain("admin", turnedOff);
        Assert.DoesNotContain("sales", turnedOff);
        Assert.DoesNotContain("pricing", turnedOff);   // dependency of a recommended module stays on
        Assert.Equal(rolesBefore, await RoleCountAsync(admin));
        Assert.Equal(meBefore, Strings((await TenantScenario.Ok(surveyor.Get("/api/v1/auth/me"), Ok)).Data.GetProperty("permissions")));
        var menu = await TenantScenario.Ok(surveyor.Get($"{Base}/modules"), Ok);
        Assert.Equal(2, Version(menu));
        Assert.Contains("land", Disabled(menu));

        // Hiding a module never blocks the API: data stays readable for audit / accounting (menus only – ADR-112).
        await TenantScenario.Ok(surveyor.Get("/api/v1/land/parcels"), Ok);

        // ------------------------------------------------------------------ module on / off with dependency rules
        Assert.Equal("BIZCONFIG_CORE_MODULE", (await admin.Put($"{Base}/modules/admin", new { enabled = false, reason = "Thử tắt lõi", expectedVersionNo = 2 })).ErrorCode);
        var requiredBy = await admin.Put($"{Base}/modules/project", new { enabled = false, reason = "Không dùng dự án", expectedVersionNo = 2 });
        Assert.Equal("BIZCONFIG_MODULE_REQUIRED_BY", requiredBy.ErrorCode);
        Assert.Equal("BIZCONFIG_MODULE_DEPENDENCY_DISABLED",
            (await admin.Put($"{Base}/modules/handover", new { enabled = true, reason = "Bật bàn giao", expectedVersionNo = 2 })).ErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Put($"{Base}/modules/nosuch", new { enabled = true, reason = "Không có", expectedVersionNo = 2 })).Status);
        Assert.Equal("VALIDATION_ERROR", (await admin.Put($"{Base}/modules/construction", new { enabled = true, reason = "x", expectedVersionNo = 2 })).ErrorCode);
        var v3 = await TenantScenario.Ok(admin.Put($"{Base}/modules/construction", new { enabled = true, reason = "Nhận thêm dự án tự thi công",
            expectedVersionNo = 2 }), Ok);
        Assert.Equal(3, Version(v3));
        Assert.True(Module(v3, "construction").GetProperty("enabled").GetBoolean());
        Assert.Equal("Nhận thêm dự án tự thi công", Module(v3, "construction").GetProperty("reason").GetString());
        Assert.DoesNotContain("construction", Disabled(await TenantScenario.Ok(surveyor.Get($"{Base}/modules"), Ok)));

        // ------------------------------------------------------------------ legal entity of a group running another business
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Put($"{Base}/legal-entities/987654321/profile", new { enterpriseTypes = new[] { "DISTRIBUTOR" },
            reason = "Công ty phân phối", expectedVersionNo = 3 })).Status);
        var v4 = await TenantScenario.Ok(admin.Put($"{Base}/legal-entities/{t.LegalEntityId}/profile", new { enterpriseTypes = new[] { "DISTRIBUTOR" },
            reason = "Pháp nhân này làm phân phối", expectedVersionNo = 3 }), Ok);
        var le = v4.Data.GetProperty("legalEntityProfiles").EnumerateArray().Single();
        Assert.Equal((4, t.LegalEntityId, "DISTRIBUTOR"), (Version(v4), le.GetProperty("legalEntityId").GetInt64(),
            le.GetProperty("enterpriseTypes")[0].GetString()));
        var v5 = await TenantScenario.Ok(admin.Put($"{Base}/legal-entities/{t.LegalEntityId}/profile", new { enterpriseTypes = Array.Empty<string>(),
            reason = "Theo mô hình chung của tenant", expectedVersionNo = 4 }), Ok);
        Assert.Equal((5, 0), (Version(v5), v5.Data.GetProperty("legalEntityProfiles").GetArrayLength()));
        Assert.Equal("BROKERAGE", Strings(v5.Data.GetProperty("enterpriseTypes")).Single());

        // ------------------------------------------------------------------ history: one version per change, who / when / before / after / why
        var history = await TenantScenario.Ok(admin.Get($"{Base}/history?pageSize=10"), Ok);
        var items = history.Data.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(5, history.Data.GetProperty("total").GetInt32());
        Assert.Equal([5, 4, 3, 2, 1], items.Select(i => i.GetProperty("versionNo").GetInt32()));
        Assert.Equal(["LEGAL_ENTITY_PROFILE", "LEGAL_ENTITY_PROFILE", "MODULE", "APPLY_RECOMMENDATION", "PROFILE"],
            items.Select(i => i.GetProperty("changeType").GetString()));
        var first = items[^1];
        Assert.Equal(JsonValueKind.Array, first.GetProperty("before").GetProperty("enterpriseTypes").ValueKind);
        Assert.Equal("BROKERAGE", first.GetProperty("after").GetProperty("enterpriseTypes")[0].GetString());
        Assert.Equal(("Thiết lập ban đầu", "Quản trị"), (first.GetProperty("reason").GetString(), first.GetProperty("changedByName").GetString()));
        Assert.Equal(("construction", false, true), (items[2].GetProperty("moduleKey").GetString(),
            items[2].GetProperty("before").GetProperty("enabled").GetBoolean(), items[2].GetProperty("after").GetProperty("enabled").GetBoolean()));
        Assert.Equal(2, (await TenantScenario.Ok(admin.Get($"{Base}/history?page=2&pageSize=3"), Ok)).Data.GetProperty("items").GetArrayLength());
        var audit = await TenantScenario.Ok(admin.Get($"/api/v1/core/audit-log?entityName=core.BusinessProfile&pageSize=50"), Ok);
        Assert.Equal(5, audit.Data.GetProperty("total").GetInt32());

        // ------------------------------------------------------------------ the history is append-only below the application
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
            await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE core.BusinessConfigChange SET Reason = N'sửa' WHERE VersionNo = 1"));
            await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE core.BusinessConfigChange WHERE VersionNo = 1"));
            await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE core.BusinessModuleSetting"));
            var back = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(
                "UPDATE core.BusinessProfile SET ConfigVersionNo = 1 WHERE ScopeLegalEntityId IS NULL AND IsDeleted = 0"));
            Assert.Contains("BIZCONFIG_VERSION_BACKWARDS", back.Message);
        }
    }

    [SkippableFact]
    public async Task Business_model_permissions_step_up_and_tenant_isolation()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var nobody = await UserWithRoleAsync(t, "bmnone", "land.parcel.view");
        var viewer = await UserWithRoleAsync(t, "bmview", "core.bizconfig.view");
        var manager = await UserWithRoleAsync(t, "bmmanage", "core.bizconfig.view", "core.bizconfig.manage");   // critical: approved by admin2

        Assert.Equal("FORBIDDEN", (await nobody.Get(Base)).ErrorCode);
        Assert.Equal("FORBIDDEN", (await nobody.Get($"{Base}/history")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await nobody.Get($"{Base}/recommendation?types=DEVELOPER")).ErrorCode);
        await TenantScenario.Ok(nobody.Get($"{Base}/modules"), Ok);
        await TenantScenario.Ok(viewer.Get(Base), Ok);
        await TenantScenario.Ok(viewer.Get($"{Base}/recommendation?types=LEASING"), Ok);
        Assert.Equal("FORBIDDEN", (await viewer.Put($"{Base}/profile", new { enterpriseTypes = new[] { "LEASING" }, reason = "Cho thuê",
            expectedVersionNo = 0 })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await viewer.Post($"{Base}/apply-recommendation", new { enterpriseTypes = new[] { "LEASING" }, reason = "Cho thuê",
            expectedVersionNo = 0 })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await viewer.Put($"{Base}/modules/land", new { enabled = false, reason = "Không dùng", expectedVersionNo = 0 })).ErrorCode);

        // A critical, human-only permission: refused until the user re-authenticates.
        Assert.Equal("STEP_UP_REQUIRED", (await manager.Put($"{Base}/modules/land", new { enabled = false, reason = "Không dùng đất đai",
            expectedVersionNo = 0 })).ErrorCode);
        await manager.StepUp(TenantScenario.NewPassword);
        var changed = await TenantScenario.Ok(manager.Put($"{Base}/modules/land", new { enabled = false, reason = "Không dùng đất đai",
            expectedVersionNo = 0 }), Ok);
        Assert.Equal(1, Version(changed));
        Assert.Equal(["land"], Disabled(await TenantScenario.Ok(nobody.Get($"{Base}/modules"), Ok)));

        // ------------------------------------------------------------------ another tenant sees none of it
        var other = await TenantScenario.CreateAsync(db, Api);
        var otherConfig = await TenantScenario.Ok(other.Admin.Get(Base), Ok);
        Assert.Equal(0, Version(otherConfig));
        Assert.True(Module(otherConfig, "land").GetProperty("enabled").GetBoolean());
        Assert.Equal(0, (await TenantScenario.Ok(other.Admin.Get($"{Base}/history"), Ok)).Data.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.Put($"{Base}/legal-entities/{t.LegalEntityId}/profile",
            new { enterpriseTypes = new[] { "DISTRIBUTOR" }, reason = "Pháp nhân tenant khác", expectedVersionNo = 0 })).Status);
        var otherV1 = await TenantScenario.Ok(other.Admin.Put($"{Base}/modules/asset", new { enabled = false, reason = "Không quản lý tài sản",
            expectedVersionNo = 0 }), Ok);
        Assert.Equal(1, Version(otherV1));   // versions are per tenant
        Assert.Equal(["land"], Disabled(await TenantScenario.Ok(nobody.Get($"{Base}/modules"), Ok)));
        Assert.Equal(1, (await TenantScenario.Ok(t.Admin.Get($"{Base}/history"), Ok)).Data.GetProperty("total").GetInt32());
    }

    /// <summary>The catalogue only names what exists: workflow document types registered by modules, dashboard templates, Report Studio datasets,
    /// role templates, module keys (dependencies acyclic and inside the catalogue).</summary>
    [SkippableFact]
    public async Task Business_model_catalogue_references_only_existing_workflows_reports_and_modules()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var docTypes = (await TenantScenario.Ok(t.Admin.Get("/api/v1/wf/document-types"), Ok)).Data.EnumerateArray()
            .Select(x => x.GetProperty("code").GetString()!).ToHashSet();
        var keys = BusinessModelCatalogue.Modules.Select(m => m.Key).ToHashSet();
        Assert.Equal(keys.Count, BusinessModelCatalogue.Modules.Count);
        var datasets = LandBase.Modules.Reporting.StudioCatalogue.Datasets.Select(d => d.Code).ToHashSet();
        var dashboards = LandBase.Modules.Reporting.DashboardTemplates.List.Select(d => d.Code).ToHashSet();
        foreach (var m in BusinessModelCatalogue.Modules)
        {
            Assert.All(m.Workflows, w => Assert.True(docTypes.Contains(w), $"{m.Key}: workflow {w}"));
            Assert.All(m.Reports, r => Assert.True(datasets.Contains(r), $"{m.Key}: dataset {r}"));
            Assert.All(m.Dashboards, d => Assert.True(dashboards.Contains(d), $"{m.Key}: dashboard {d}"));
            Assert.All(m.DependsOn, d => Assert.True(keys.Contains(d) && d != m.Key, $"{m.Key}: depends on {d}"));
            Assert.DoesNotContain(m.Key, BusinessModelCatalogue.WithDependencies(m.DependsOn));   // no cycle
            if (m.IsCore) Assert.Empty(m.DependsOn);
        }
        var roles = BusinessModelCatalogue.RoleTemplates.Select(r => r.Code).ToHashSet();
        foreach (var e in BusinessModelCatalogue.EnterpriseTypes)
        {
            Assert.All(e.Required.Concat(e.Recommended), k => Assert.True(keys.Contains(k), $"{e.Code}: module {k}"));
            Assert.All(e.Roles, r => Assert.True(roles.Contains(r), $"{e.Code}: role {r}"));
            Assert.Empty(e.Required.Intersect(e.Recommended));
        }
        Assert.Contains(PlatformPermissions.All(), p => p.Code == PlatformPermissions.BizConfigManage && p.Risk == PermissionRisk.Critical && p.RequiresStepUp
            && p.HumanOnly);
    }
}
