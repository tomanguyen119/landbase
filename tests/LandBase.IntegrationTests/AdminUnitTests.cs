using System.Net;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-093 end-to-end: the national list of administrative units (34 provinces, 3.321 communes since 01/7/2025, versions by effective date) is
/// read-only to the runtime login; project / parcel codes are validated against it (commune inside province), old invalid codes are tolerated on
/// read; the formula engine reads the project's locality; the official list is imported through validation → preview → commit (new versions,
/// nothing deleted) or discard.
/// ADR-094: the import is checked by counts (34 provinces, communes by type) kept with the release (BQ-204); the project's locality fields of a
/// formula are those in force on its calculation date (BQ-204); in a multi-tenant SaaS install only the operator tenant imports (BQ-203).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AdminUnitTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserAsync(TenantScenario t, string name, long? roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        if (roleId is { } r)
        {
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId = r, scope = new { v = 1, all = true } }), Created);
            await t.ApproveAllPendingAsync(t.Admin2);
        }
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        await u.StepUp(TenantScenario.NewPassword);
        return u;
    }

    private static object ProjectBody(string code, string? province, string? ward, string? rowVersion = null) => new
    {
        projectCode = code, projectName = "Dự án " + code, projectType = "RESIDENTIAL_APARTMENT", provinceCode = province, wardCode = ward, rowVersion,
    };

    private static string Str(ApiUser.Result r, string p) => r.Data.GetProperty(p).GetString()!;
    private static string FieldOf(ApiUser.Result r) => string.Join(",", r.Body.GetProperty("error").GetProperty("details").EnumerateObject().Select(x => x.Name));

    [SkippableFact]
    public async Task Admin_units_are_read_only_national_data_validating_project_and_parcel_codes_and_feeding_formula_conditions()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);

        // ------------------------------------------------------------------ seeded list, versions by date
        var provinces = (await TenantScenario.Ok(t.Admin.Get("/api/v1/core/admin-units/provinces?asOf=2026-12-01"), Ok)).Data.EnumerateArray().ToList();
        Assert.Equal(34, provinces.Count);
        string TypeOf(IEnumerable<System.Text.Json.JsonElement> list, string code) =>
            list.Single(p => p.GetProperty("code").GetString() == code).GetProperty("unitType").GetString()!;
        Assert.Equal("THANH_PHO_TRUNG_UONG", TypeOf(provinces, "22"));   // Quảng Ninh from 01/9/2026 (dataset changelog)
        var mid2025 = (await TenantScenario.Ok(t.Admin.Get("/api/v1/core/admin-units/provinces?asOf=2025-08-01"), Ok)).Data.EnumerateArray().ToList();
        Assert.Equal(34, mid2025.Count);
        Assert.Equal("TINH", TypeOf(mid2025, "22"));
        Assert.Equal(6, mid2025.Count(p => p.GetProperty("unitType").GetString() == "THANH_PHO_TRUNG_UONG"));
        Assert.Empty((await TenantScenario.Ok(t.Admin.Get("/api/v1/core/admin-units/provinces?asOf=2025-06-30"), Ok)).Data.EnumerateArray());
        var hcm = (await TenantScenario.Ok(t.Admin.Get("/api/v1/core/admin-units/provinces/79/communes?asOf=2026-12-01"), Ok)).Data.EnumerateArray().ToList();
        Assert.Contains(hcm, c => c.GetProperty("code").GetString() == "25920" && c.GetProperty("fullName").GetString() == "Phường Tân Hiệp");
        Assert.All(hcm, c => Assert.Equal("79", c.GetProperty("parentCode").GetString()));
        var search = (await TenantScenario.Ok(t.Admin.Get("/api/v1/core/admin-units/provinces/79/communes?q=tan%20hiep&asOf=2026-12-01"), Ok)).Data;
        Assert.Contains(search.EnumerateArray(), c => c.GetProperty("code").GetString() == "25920");
        var releases = (await TenantScenario.Ok(t.Admin.Get("/api/v1/core/admin-units/releases"), Ok)).Data.EnumerateArray().ToList();
        Assert.Contains(releases, r => r.GetProperty("sourceDocument").GetString() == "19/2025/QĐ-TTg"
            && r.GetProperty("sourceCommit").GetString() == "62b1abdfe39625289c37a58ef6678e9db3d37f84");
        await using (var admin = new SqlConnection(db.AdminDbConnectionString))
        {
            Assert.Equal(3321, await admin.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.AdminUnit WHERE UnitLevel = 'COMMUNE' AND EffectiveFrom <= '2025-07-01' AND (EffectiveTo IS NULL OR EffectiveTo > '2025-07-01')"));
        }

        // ------------------------------------------------------------------ read-only to the runtime login (no RLS: national data)
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            Assert.True(await rt.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AdminUnit") > 3355);
            foreach (var sql in new[]
                     {
                         "INSERT core.AdminUnit (UnitLevel, UnitCode, UnitName, FullName, UnitType, EffectiveFrom, ReleaseId, SourceDocument) SELECT 'PROVINCE', '98', N'X', N'Tỉnh X', 'TINH', '2030-01-01', MIN(Id), N'x' FROM core.AdminUnitRelease",
                         "UPDATE core.AdminUnit SET UnitName = N'X' WHERE UnitCode = '79'",
                         "DELETE FROM core.AdminUnit WHERE UnitCode = '79'",
                         "INSERT core.AdminUnitRelease (ReleaseCode, SourceDocument, EffectiveFrom, ProvinceCount, CommuneCount, ChangedUnitCount, LoadedVia) VALUES (N'X', N'X', '2030-01-01', 0, 0, 0, 'SEED')",
                         "UPDATE core.AdminUnitRelease SET Note = N'x'",
                     })
            {
                var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql));
                Assert.Equal(229, e.Number);   // permission denied
            }
        }

        // ------------------------------------------------------------------ projects: codes validated, commune inside province
        var pmRole = await RoleAsync(t, "AU_PM", "prj.project.view", "prj.project.create", "prj.project.update", "land.parcel.view", "land.parcel.manage",
            "core.formula.view", "core.formula.manage", "core.formula.simulate");
        var pm = await UserAsync(t, "aupm", pmRole);
        var wrongCommune = await pm.Post("/api/v1/prj/projects", ProjectBody("AU1", "79", "00004"));   // Ba Đình belongs to Hà Nội
        Assert.Equal(("VALIDATION_ERROR", "wardCode"), (wrongCommune.ErrorCode, FieldOf(wrongCommune)));
        var unknown = await pm.Post("/api/v1/prj/projects", ProjectBody("AU1", "HCM", null));
        Assert.Equal(("VALIDATION_ERROR", "provinceCode"), (unknown.ErrorCode, FieldOf(unknown)));
        Assert.Equal("VALIDATION_ERROR", (await pm.Post("/api/v1/prj/projects", ProjectBody("AU1", null, null))).ErrorCode);
        var p = await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", ProjectBody("AU1", "79", "25920")), Created);
        Assert.Equal(("Thành phố Hồ Chí Minh", "Phường Tân Hiệp", "VALID"), (Str(p, "provinceName"), Str(p, "wardName"), Str(p, "addressCodeStatus")));

        // a legacy row with codes not in the list is shown, flagged, and must be fixed only when edited
        await using (var admin = new SqlConnection(db.AdminDbConnectionString))
        {
            await admin.OpenAsync();
            var tenantId = await admin.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
            await admin.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            Assert.Equal(1, await admin.ExecuteAsync("UPDATE prj.Project SET ProvinceCode = 'HCM', WardCode = '123' WHERE Id = @Id", new { p.Id }));
        }
        var legacy = await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p.Id}"), Ok);
        Assert.Equal(("HCM", "INVALID", "PROVINCE_UNKNOWN"), (Str(legacy, "provinceCode"), Str(legacy, "addressCodeStatus"), Str(legacy, "addressCodeProblem")));
        var listed = (await TenantScenario.Ok(pm.Get("/api/v1/prj/projects"), Ok)).Data.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == p.Id);
        Assert.Equal("INVALID", listed.GetProperty("addressCodeStatus").GetString());
        var keep = await pm.Put($"/api/v1/prj/projects/{p.Id}", ProjectBody("AU1", "HCM", "123", Str(legacy, "rowVersion")));
        Assert.Equal(("VALIDATION_ERROR", "provinceCode"), (keep.ErrorCode, FieldOf(keep)));
        var fixedP = await TenantScenario.Ok(pm.Put($"/api/v1/prj/projects/{p.Id}", ProjectBody("AU1", "01", "00004", Str(legacy, "rowVersion"))), Ok);
        Assert.Equal(("01", "VALID", "Thành phố Hà Nội"), (Str(fixedP, "provinceCode"), Str(fixedP, "addressCodeStatus"), Str(fixedP, "provinceName")));
        var check = await TenantScenario.Ok(pm.Get("/api/v1/core/admin-units/check?provinceCode=01&communeCode=25920"), Ok);
        Assert.Equal(("INVALID", "COMMUNE_NOT_IN_PROVINCE"), (Str(check, "status"), Str(check, "problem")));

        // ------------------------------------------------------------------ parcels: optional codes beside the free-text names
        var parcel = new { parcelCode = "AU-TD1", parcelName = "Khu đất thử", province = "", district = "Huyện Gia Lâm (cũ)", provinceCode = "01",
            communeCode = "25920", areaM2 = 1000m, landUsePurpose = "ODT" };
        var badParcel = await pm.Post("/api/v1/land/parcels", parcel);
        Assert.Equal(("VALIDATION_ERROR", "communeCode"), (badParcel.ErrorCode, FieldOf(badParcel)));
        var okParcel = await TenantScenario.Ok(pm.Post("/api/v1/land/parcels", parcel with { communeCode = "00004" }), Created);
        Assert.Equal(("Thành phố Hà Nội", "Huyện Gia Lâm (cũ)", "Phường Ba Đình", "00004", "VALID"), (Str(okParcel, "province"), Str(okParcel, "district"),
            Str(okParcel, "ward"), Str(okParcel, "communeCode"), Str(okParcel, "addressCodeStatus")));
        var freeText = await TenantScenario.Ok(pm.Post("/api/v1/land/parcels", new { parcelCode = "AU-TD2", parcelName = "Khu đất cũ", province = "Hà Tây",
            areaM2 = 500m, landUsePurpose = "ODT" }), Created);
        Assert.Equal(("Hà Tây", "NONE"), (Str(freeText, "province"), Str(freeText, "addressCodeStatus")));

        // ------------------------------------------------------------------ formula engine: the project's locality as system fields
        var catalog = await TenantScenario.Ok(pm.Get("/api/v1/core/formulas/catalog"), Ok);
        Assert.Contains(catalog.Data.GetProperty("systemFields").EnumerateArray(), f => f.GetProperty("key").GetString() == "PROJECT.PROVINCE_CODE");
        await TenantScenario.Ok(pm.Post("/api/v1/core/formulas/variables", new { code = "PROVINCE_CODE", name = "Mã tỉnh của dự án", dataType = "STRING",
            sourceType = "SYSTEM", systemFieldKey = "PROJECT.PROVINCE_CODE" }), Created);
        await TenantScenario.Ok(pm.Post("/api/v1/core/formulas/variables", new { code = "PROVINCE_NAME", name = "Tên tỉnh của dự án", dataType = "STRING",
            sourceType = "SYSTEM", systemFieldKey = "PROJECT.PROVINCE_NAME" }), Created);
        await TenantScenario.Ok(pm.Post("/api/v1/core/formulas/variables", new { code = "COMMUNE_CODE", name = "Mã xã của dự án", dataType = "STRING",
            sourceType = "SYSTEM", systemFieldKey = "PROJECT.COMMUNE_CODE" }), Created);
        async Task<string> Simulate(string expression, string resultType)
        {
            var r = await TenantScenario.Ok(pm.Post("/api/v1/core/formulas/simulate", new { draft = new { expression, resultType },
                entityRefs = new Dictionary<string, long> { ["PROJECT"] = p.Id } }), Ok);
            Assert.True(r.Data.GetProperty("ok").GetBoolean(), r.ToString());
            return r.Data.GetProperty("value").GetString()!;
        }
        Assert.Equal(1m, decimal.Parse(await Simulate("IF(PROVINCE_CODE = \"01\", 1, 2)", "DECIMAL"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Hà Nội", await Simulate("PROVINCE_NAME", "STRING"));
        Assert.Equal("00004", await Simulate("COMMUNE_CODE", "STRING"));
    }

    [SkippableFact]
    public async Task The_official_list_is_imported_through_validation_and_preview_then_committed_as_new_versions()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var importer = await UserAsync(t, "auimport", await RoleAsync(t, "AU_IMPORT", "core.adminunit.import"));
        var nobody = await UserAsync(t, "aunobody", null);
        Assert.Equal("FORBIDDEN", (await nobody.Get("/api/v1/core/admin-units/imports")).ErrorCode);

        // The effective date must come after every version already loaded; far enough in the future not to change "today" for other tests.
        var latest = (await TenantScenario.Ok(importer.Get("/api/v1/core/admin-units/releases"), Ok)).Data.EnumerateArray()
            .Max(r => DateOnly.Parse(r.GetProperty("effectiveFrom").GetString()!));
        var eff = latest.AddDays(500);
        var asOfNew = eff.ToString("yyyy-MM-dd");
        var asOfOld = eff.AddDays(-1).ToString("yyyy-MM-dd");
        Dictionary<string, string> Fields(DateOnly d, string? communes = null, string provinces = "34") => new()
        {
            ["sourceDocument"] = "Quyết định thử nghiệm (test)", ["effectiveFrom"] = d.ToString("yyyy-MM-dd"), ["expectedProvinceCount"] = provinces,
            ["expectedCommuneCount"] = communes ?? "3321",
        };

        // export (import format) → change one name, drop one commune, add one
        var (status, bytes, _) = await nobody.GetRaw($"/api/v1/core/admin-units/export?asOf={asOfOld}");
        Assert.Equal(Ok, status);
        var lines = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries).ToList();
        Assert.Equal("Mã,Tên,Cấp,Mã tỉnh,Tỉnh / Thành phố", lines[0]);
        Assert.Equal(34 + 3321, lines.Count - 1);
        var renamed = lines.FindIndex(l => l.StartsWith("25920,", StringComparison.Ordinal));
        lines[renamed] = "25920,Phường Tân Hiệp Mới,Phường,79,Thành phố Hồ Chí Minh";
        lines.RemoveAll(l => l.StartsWith("25942,", StringComparison.Ordinal));
        lines.Add("99999,Xã Thử Nghiệm,Xã,79,Thành phố Hồ Chí Minh");
        var good = Encoding.UTF8.GetBytes(string.Join("\r\n", lines));

        // a broken file is stored as a preview with its errors and cannot be committed
        var broken = new List<string>(lines) { "99999,Xã Trùng Mã,Xã,79,", "88888,Xã Mồ Côi,Xã,97," };
        var bad = await TenantScenario.Ok(importer.Upload("/api/v1/core/admin-units/imports", "sai.csv", Encoding.UTF8.GetBytes(string.Join("\n", broken)),
            Fields(eff, provinces: "33")), Created);
        var codes = bad.Data.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("code").GetString()).ToHashSet();
        Assert.Superset(new HashSet<string?> { "DUPLICATE_CODE", "PARENT_NOT_FOUND", "PROVINCE_COUNT_MISMATCH" }, codes);
        Assert.False(bad.Data.GetProperty("countCheck").GetProperty("provinceCountOk").GetBoolean());
        Assert.Equal("ADMIN_UNIT_IMPORT_HAS_ERRORS", (await importer.Post($"/api/v1/core/admin-units/imports/{bad.Id}/commit")).ErrorCode);
        Assert.Equal("DISCARDED", Str(await TenantScenario.Ok(importer.Post($"/api/v1/core/admin-units/imports/{bad.Id}/discard"), Ok), "status"));
        Assert.Equal("INVALID_TRANSITION", (await importer.Post($"/api/v1/core/admin-units/imports/{bad.Id}/commit")).ErrorCode);
        var early = await importer.Upload("/api/v1/core/admin-units/imports", "som.csv", good, Fields(latest));
        Assert.Equal("VALIDATION_ERROR", early.ErrorCode);
        Assert.Equal("FORBIDDEN", (await nobody.Upload("/api/v1/core/admin-units/imports", "x.csv", good, Fields(eff))).ErrorCode);

        // preview: the changes, nothing applied yet
        var pv = await TenantScenario.Ok(importer.Upload("/api/v1/core/admin-units/imports", "danh-muc-moi.csv", good, Fields(eff)), Created);
        Assert.Equal(("PREVIEWED", 0, 1, 1, 1), (Str(pv, "status"), pv.Data.GetProperty("errorCount").GetInt32(), pv.Data.GetProperty("addedCount").GetInt32(),
            pv.Data.GetProperty("changedCount").GetInt32(), pv.Data.GetProperty("closedCount").GetInt32()));
        // ADR-094 (BQ-204): the count checks of the file against the decision and the list in force
        var cc = pv.Data.GetProperty("countCheck");
        Assert.Equal((34, true, 3321, true, 34, true), (cc.GetProperty("provinceCount").GetInt32(), cc.GetProperty("provinceCountOk").GetBoolean(),
            cc.GetProperty("communeCount").GetInt32(), cc.GetProperty("communeCountOk").GetBoolean(), cc.GetProperty("currentProvinceCount").GetInt32(),
            cc.GetProperty("passed").GetBoolean()));
        var byType = cc.GetProperty("byType").EnumerateArray().ToDictionary(x => x.GetProperty("unitType").GetString()!, x => x.GetProperty("count").GetInt32());
        Assert.Equal(34, byType["TINH"] + byType["THANH_PHO_TRUNG_UONG"]);
        Assert.Equal(3321, byType["XA"] + byType["PHUONG"] + byType["DAC_KHU"]);
        Assert.Equal(13, byType["DAC_KHU"]);
        var rows = (await TenantScenario.Ok(importer.Get($"/api/v1/core/admin-units/imports/{pv.Id}/rows"), Ok)).Data.GetProperty("items").EnumerateArray()
            .ToDictionary(r => r.GetProperty("unitCode").GetString()!, r => r.GetProperty("changeKind").GetString());
        Assert.Equal(new Dictionary<string, string?> { ["99999"] = "ADDED", ["25920"] = "CHANGED", ["25942"] = "CLOSED" }, rows);
        async Task<List<System.Text.Json.JsonElement>> Hcm(string asOf) =>
            (await TenantScenario.Ok(importer.Get($"/api/v1/core/admin-units/provinces/79/communes?asOf={asOf}"), Ok)).Data.EnumerateArray().ToList();
        Assert.DoesNotContain(await Hcm(asOfNew), c => c.GetProperty("code").GetString() == "99999");
        var other = await TenantScenario.CreateAsync(db, Api);   // another tenant never sees this tenant's import
        var otherImporter = await UserAsync(other, "auimport2", await RoleAsync(other, "AU_IMPORT", "core.adminunit.import"));
        Assert.Equal(HttpStatusCode.NotFound, (await otherImporter.Get($"/api/v1/core/admin-units/imports/{pv.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await otherImporter.Post($"/api/v1/core/admin-units/imports/{pv.Id}/commit")).Status);

        // commit: new versions from the effective date; the old ones stay for earlier dates
        var done = await TenantScenario.Ok(importer.Post($"/api/v1/core/admin-units/imports/{pv.Id}/commit"), Ok);
        Assert.Equal("COMMITTED", Str(done, "status"));
        var after = await Hcm(asOfNew);
        Assert.Contains(after, c => c.GetProperty("code").GetString() == "25920" && c.GetProperty("fullName").GetString() == "Phường Tân Hiệp Mới");
        Assert.Contains(after, c => c.GetProperty("code").GetString() == "99999");
        Assert.DoesNotContain(after, c => c.GetProperty("code").GetString() == "25942");
        var before = await Hcm(asOfOld);
        Assert.Contains(before, c => c.GetProperty("code").GetString() == "25920" && c.GetProperty("fullName").GetString() == "Phường Tân Hiệp");
        Assert.Contains(before, c => c.GetProperty("code").GetString() == "25942");
        var release = (await TenantScenario.Ok(importer.Get("/api/v1/core/admin-units/releases"), Ok)).Data.EnumerateArray().First();
        Assert.Equal(("IMPORT", 3, asOfNew), (release.GetProperty("loadedVia").GetString(), release.GetProperty("changedUnitCount").GetInt32(),
            release.GetProperty("effectiveFrom").GetString()));
        Assert.Equal((34, 3321), (release.GetProperty("countCheck").GetProperty("provinceCount").GetInt32(),
            release.GetProperty("countCheck").GetProperty("communeCount").GetInt32()));   // kept with the release

        // ADR-094 (BQ-204): a formula reads the locality as in force on its calculation date
        var pm = await UserAsync(t, "aupm2", await RoleAsync(t, "AU_PM2", "prj.project.view", "prj.project.create", "core.formula.view",
            "core.formula.manage", "core.formula.simulate"));
        var proj = await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", ProjectBody("AU2", "79", "25920")), Created);
        await TenantScenario.Ok(pm.Post("/api/v1/core/formulas/variables", new { code = "COMMUNE_NAME", name = "Tên xã của dự án", dataType = "STRING",
            sourceType = "SYSTEM", systemFieldKey = "PROJECT.COMMUNE_NAME" }), Created);
        async Task<string> CommuneOn(string asOf) => (await TenantScenario.Ok(pm.Post("/api/v1/core/formulas/simulate", new
        {
            draft = new { expression = "COMMUNE_NAME", resultType = "STRING" }, asOf, entityRefs = new Dictionary<string, long> { ["PROJECT"] = proj.Id },
        }), Ok)).Data.GetProperty("value").GetString()!;
        Assert.Equal(("Tân Hiệp", "Tân Hiệp Mới"), (await CommuneOn(asOfOld), await CommuneOn(asOfNew)));

        // ADR-094 (BQ-203): a multi-tenant SaaS install – only the operator tenant imports; everybody still reads the list
        using (var saas = Api.WithWebHostBuilder(b => { b.UseSetting("Deployment:Mode", "MULTI_TENANT_SAAS"); b.UseSetting("Deployment:OperatorTenantCode", "VANHANH-" + t.Code); }))
        {
            var u = new ApiUser(saas.CreateClient()) { AccessToken = importer.AccessToken, LegalEntityHeader = importer.LegalEntityHeader };
            Assert.Equal("ADMIN_UNIT_IMPORT_OPERATOR_ONLY", (await u.Get("/api/v1/core/admin-units/imports")).ErrorCode);
            Assert.Equal("ADMIN_UNIT_IMPORT_OPERATOR_ONLY", (await u.Upload("/api/v1/core/admin-units/imports", "x.csv", good, Fields(eff.AddDays(2)))).ErrorCode);
            Assert.Equal(Ok, (await u.Get("/api/v1/core/admin-units/releases")).Status);
        }
        using (var ops = Api.WithWebHostBuilder(b => { b.UseSetting("Deployment:Mode", "MULTI_TENANT_SAAS"); b.UseSetting("Deployment:OperatorTenantCode", t.Code); }))
        {
            var u = new ApiUser(ops.CreateClient()) { AccessToken = importer.AccessToken, LegalEntityHeader = importer.LegalEntityHeader };
            Assert.Equal(Ok, (await u.Get("/api/v1/core/admin-units/imports")).Status);
        }
        Assert.Equal("INVALID_TRANSITION", (await importer.Post($"/api/v1/core/admin-units/imports/{pv.Id}/commit")).ErrorCode);
        await using (var admin = new SqlConnection(db.SystemConnectionString))
        {
            await admin.OpenAsync();
            await admin.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
            var actions = (await admin.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE EntityName = 'core.AdminUnitImport' AND EntityId = @Id ORDER BY Id",
                new { pv.Id })).ToList();
            Assert.Equal(new[] { "PREVIEW", "COMMIT" }, actions);
            Assert.Equal(3355 + 25 + 2, await admin.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AdminUnit"));   // seed + 2 new versions, none deleted
        }
        // the same file again: nothing to change after the new effective date
        var again = await TenantScenario.Ok(importer.Upload("/api/v1/core/admin-units/imports", "lai.csv", good, Fields(eff.AddDays(1))), Created);
        Assert.Equal(0, again.Data.GetProperty("addedCount").GetInt32() + again.Data.GetProperty("changedCount").GetInt32() + again.Data.GetProperty("closedCount").GetInt32());
        Assert.Equal("ADMIN_UNIT_IMPORT_NO_CHANGE", (await importer.Post($"/api/v1/core/admin-units/imports/{again.Id}/commit")).ErrorCode);
    }
}
