using System.Net;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Custom fields (ADR-079): definitions (immutable code, no PII fields, no free regex, type locked once used, options deactivated not deleted),
/// typed values validated server-side with the entity's own permissions and scope, sensitive fields, scope by property type, required fields,
/// list filters on properties and customers, audit, tenant and legal-entity isolation.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class CustomFieldTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private const string Defs = "/api/v1/core/custom-fields/definitions";
    private static string Values(string type, long id) => $"/api/v1/core/custom-fields/values/{type}/{id}";

    private static async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserAsync(TenantScenario t, string name, long le, params long[] roleIds)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, le);
        foreach (var r in roleIds)
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
                new { roleId = r, scope = new { v = 1, legalEntityIds = new[] { le } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = le.ToString();
        return (u, id);
    }

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;

    private static JsonElement Field(ApiUser.Result values, string code) =>
        values.Data.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("code").GetString() == code);

    private static bool HasField(ApiUser.Result values, string code) =>
        values.Data.GetProperty("fields").EnumerateArray().Any(f => f.GetProperty("code").GetString() == code);

    private static List<long> Ids(ApiUser.Result list) =>
        list.Data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).OrderBy(i => i).ToList();

    private static readonly string[] PmPermissions =
        ["prj.project.view", "prj.project.create", "prj.project.update", "prj.structure.manage", "prop.property.view", "prop.property.manage",
         "prop.propertytype.manage"];

    private static object Project(string code) => new
    {
        projectCode = code, projectName = "Dự án " + code, projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79", address = "TP.HCM",
        landAreaM2 = 12000m, plannedUnits = 500,
    };

    [SkippableFact]
    public async Task Custom_fields_on_properties_validate_types_scope_sensitivity_and_filter_the_list()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var le2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        var pmRole = await RoleAsync(t, "PM", PmPermissions);
        var viewRole = await RoleAsync(t, "VIEW", "prj.project.view", "prop.property.view");
        var sensitiveRole = await RoleAsync(t, "CF_SENSITIVE", "core.customfield.sensitive.view");
        var (pm, _) = await UserAsync(t, "pm", t.LegalEntityId, pmRole);
        var (viewer, _) = await UserAsync(t, "viewer", t.LegalEntityId, viewRole);
        var (finance, _) = await UserAsync(t, "finance", t.LegalEntityId, pmRole, sensitiveRole);
        var (pmOther, _) = await UserAsync(t, "pmle2", le2, pmRole);
        var admin = t.Admin;

        // Data: one apartment and one villa in project P1 (LE1).
        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", Project("CF1")), Created)).Id;
        var tower = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER", floorsAbove = 30 }), Created)).Id;
        var apt = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var villa = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "VILLA", typeName = "Biệt thự", category = "VILLA",
            defaultAreaBasis = "LAND" }), Created)).Id;
        async Task<long> PropertyAsync(string code, long type, decimal? net, decimal? land) =>
            (await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
                propertyCode = code, floorNo = "12", unitNo = code, direction = "SE", bedrooms = 2, netAreaM2 = net, landAreaM2 = land }), Created)).Id;
        var p1 = await PropertyAsync("A-1201", apt, 75.5m, null);
        var p2 = await PropertyAsync("V-01", villa, null, 300m);
        var p3 = await PropertyAsync("A-1202", apt, 70m, null);

        // ------------------------------------------------------------------ definitions: permission, validation, immutable code
        var huong = new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "huong_ban_cong", label = "Hướng ban công", dataType = "SELECT", groupName = "Phong thủy",
            options = new[] { new { code = "DONG_NAM", label = "Đông Nam" }, new { code = "TAY_BAC", label = "Tây Bắc" } } };
        Assert.Equal("FORBIDDEN", (await pm.Post(Defs, huong)).ErrorCode);
        var fHuong = await TenantScenario.Ok(admin.Post(Defs, huong), Created);
        Assert.Equal("HUONG_BAN_CONG", fHuong.Data.GetProperty("fieldCode").GetString());
        Assert.Equal("CF_CODE_EXISTS", (await admin.Post(Defs, huong)).ErrorCode);
        Assert.Equal("CF_PII_NOT_ALLOWED", (await admin.Post(Defs, new { entityType = "CUSTOMER", processingPurpose = "Kiểm thử", fieldCode = "SO_CCCD_PHU", label = "Số CCCD phụ",
            dataType = "TEXT" })).ErrorCode);
        Assert.Equal("CF_PII_NOT_ALLOWED", (await admin.Post(Defs, new { entityType = "CUSTOMER", processingPurpose = "Kiểm thử", fieldCode = "NH_KHACH", label = "Số tài khoản ngân hàng",
            dataType = "TEXT" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "MA_LO", label = "Mã lô",
            dataType = "TEXT", validationPreset = "(a+)+$" })).ErrorCode);   // no free regex
        Assert.Equal("VALIDATION_ERROR", (await admin.Post(Defs, new { entityType = "INVOICE", processingPurpose = "Kiểm thử", fieldCode = "X", label = "X", dataType = "TEXT" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "1BAD", label = "X", dataType = "TEXT" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "KHONG_LUA_CHON", label = "X",
            dataType = "SELECT" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Post(Defs, new { entityType = "CUSTOMER", processingPurpose = "Kiểm thử", fieldCode = "THEO_DU_AN", label = "X", dataType = "TEXT",
            scopeProjectIds = new[] { project } })).ErrorCode);   // customers have no project scope

        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "DIEN_TICH_SAN_VUON", label = "Diện tích sân vườn (m²)",
            dataType = "NUMBER", decimals = 1, minValue = 0, maxValue = 500 }), Created);
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "EMAIL_BQL", label = "E-mail ban quản lý", dataType = "TEXT",
            validationPreset = "EMAIL" }), Created);
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "GIA_SAN_NOI_BO", label = "Giá sàn nội bộ", dataType = "MONEY",
            isSensitive = true }), Created);
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "CO_HO_BOI", label = "Có hồ bơi riêng", dataType = "BOOLEAN",
            scopePropertyTypeIds = new[] { villa } }), Created);
        var immutable = await admin.Put($"{Defs}/{fHuong.Id}", new { fieldCode = "HUONG_KHAC", label = "Hướng", dataType = "SELECT",
            options = new[] { new { code = "DONG_NAM", label = "Đông Nam" } }, rowVersion = Rv(fHuong) });
        Assert.Equal("CF_CODE_IMMUTABLE", immutable.ErrorCode);

        // ------------------------------------------------------------------ values: entity permissions, validation per type, scope
        var v1 = await TenantScenario.Ok(pm.Get(Values("PROPERTY", p1)), Ok);
        Assert.True(v1.Data.GetProperty("canEdit").GetBoolean());
        Assert.False(HasField(v1, "CO_HO_BOI"));          // villa-only field
        Assert.False(HasField(v1, "GIA_SAN_NOI_BO"));     // sensitive, pm lacks the permission
        Assert.True(HasField(await TenantScenario.Ok(pm.Get(Values("PROPERTY", p2)), Ok), "CO_HO_BOI"));

        var bad = await pm.Put(Values("PROPERTY", p1), new { values = new Dictionary<string, object?>
        {
            ["HUONG_BAN_CONG"] = "BAC", ["DIEN_TICH_SAN_VUON"] = 12.55m, ["EMAIL_BQL"] = "khong-phai-email", ["CO_HO_BOI"] = true,
        } });
        Assert.Equal("VALIDATION_ERROR", bad.ErrorCode);
        var details = bad.Body.GetProperty("error").GetProperty("details");
        foreach (var code in new[] { "HUONG_BAN_CONG", "DIEN_TICH_SAN_VUON", "EMAIL_BQL", "CO_HO_BOI" }) Assert.True(details.TryGetProperty(code, out _), code);
        Assert.Equal("VALIDATION_ERROR", (await pm.Put(Values("PROPERTY", p1), new { values = new { DIEN_TICH_SAN_VUON = 501 } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await pm.Put(Values("PROPERTY", p1), new { values = new { DIEN_TICH_SAN_VUON = "abc" } })).ErrorCode);

        var saved = await TenantScenario.Ok(pm.Put(Values("PROPERTY", p1), new { values = new { HUONG_BAN_CONG = "dong_nam", DIEN_TICH_SAN_VUON = 12.5m,
            EMAIL_BQL = "bql@example.test" } }), Ok);
        Assert.Equal("DONG_NAM", Field(saved, "HUONG_BAN_CONG").GetProperty("value").GetString());
        Assert.Equal("Đông Nam", Field(saved, "HUONG_BAN_CONG").GetProperty("displayValue").GetString());
        Assert.Equal(12.5m, Field(saved, "DIEN_TICH_SAN_VUON").GetProperty("value").GetDecimal());
        await TenantScenario.Ok(pm.Put(Values("PROPERTY", p2), new { values = new { HUONG_BAN_CONG = "TAY_BAC", DIEN_TICH_SAN_VUON = 40, CO_HO_BOI = true } }), Ok);
        await TenantScenario.Ok(pm.Put(Values("PROPERTY", p3), new { values = new { HUONG_BAN_CONG = "TAY_BAC", DIEN_TICH_SAN_VUON = 5 } }), Ok);

        // Viewer: reads, cannot write; another legal entity does not see the property at all.
        var vv = await TenantScenario.Ok(viewer.Get(Values("PROPERTY", p1)), Ok);
        Assert.False(vv.Data.GetProperty("canEdit").GetBoolean());
        Assert.Equal("FORBIDDEN", (await viewer.Put(Values("PROPERTY", p1), new { values = new { DIEN_TICH_SAN_VUON = 1 } })).ErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, (await pmOther.Get(Values("PROPERTY", p1))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pmOther.Put(Values("PROPERTY", p1), new { values = new { DIEN_TICH_SAN_VUON = 1 } })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.Get(Values("PROPERTY", 99999999))).Status);

        // Sensitive field: only with core.customfield.sensitive.view; audit masks its value.
        Assert.Equal("FORBIDDEN", (await pm.Put(Values("PROPERTY", p1), new { values = new { GIA_SAN_NOI_BO = 3_100_000_000m } })).ErrorCode);
        var fin = await TenantScenario.Ok(finance.Put(Values("PROPERTY", p1), new { values = new { GIA_SAN_NOI_BO = 3_100_000_000m } }), Ok);
        Assert.Equal(3_100_000_000m, Field(fin, "GIA_SAN_NOI_BO").GetProperty("value").GetDecimal());
        Assert.DoesNotContain("3100000000", (await TenantScenario.Ok(pm.Get(Values("PROPERTY", p1)), Ok)).Body.GetRawText());
        Assert.Equal("FORBIDDEN", (await pm.Get("/api/v1/prop/properties?cf.GIA_SAN_NOI_BO.min=1")).ErrorCode);
        var pmDefs = await TenantScenario.Ok(viewer.Get($"{Defs}?entityType=PROPERTY"), Ok);
        Assert.DoesNotContain(pmDefs.Data.EnumerateArray(), d => d.GetProperty("fieldCode").GetString() == "GIA_SAN_NOI_BO");
        await using (var c = new SqlConnection(db.AdminDbConnectionString))
        {
            await c.OpenAsync();
            var tenantId = await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
            await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId;", new { tenantId });
            var audits = (await c.QueryAsync<string>("""
                SELECT AfterJson FROM core.AuditLog WHERE Action = 'CUSTOM_FIELDS_UPDATE' AND EntityName = 'prop.Property' AND EntityId = @p1 ORDER BY Id;
                """, new { p1 })).ToList();
            Assert.Equal(2, audits.Count);
            Assert.Contains("DONG_NAM", audits[0]);
            Assert.Contains("***", audits[1]);
            Assert.DoesNotContain("3100000000", audits[1]);
        }

        // ------------------------------------------------------------------ list filters (property list), intersected with the module's scope
        Assert.Equal([p1], Ids(await TenantScenario.Ok(pm.Get("/api/v1/prop/properties?cf.HUONG_BAN_CONG=DONG_NAM"), Ok)));
        Assert.Equal([p2, p3], Ids(await TenantScenario.Ok(pm.Get("/api/v1/prop/properties?cf.HUONG_BAN_CONG=TAY_BAC"), Ok)));
        Assert.Equal([p1, p2], Ids(await TenantScenario.Ok(pm.Get("/api/v1/prop/properties?cf.DIEN_TICH_SAN_VUON.min=10"), Ok)));
        Assert.Equal([p1], Ids(await TenantScenario.Ok(pm.Get("/api/v1/prop/properties?cf.DIEN_TICH_SAN_VUON.min=10&cf.DIEN_TICH_SAN_VUON.max=20"), Ok)));
        Assert.Equal([p2], Ids(await TenantScenario.Ok(pm.Get("/api/v1/prop/properties?cf.HUONG_BAN_CONG=TAY_BAC&cf.CO_HO_BOI=true"), Ok)));
        Assert.Equal([p2, p3], Ids(await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties?cf.HUONG_BAN_CONG=TAY_BAC&projectId={project}"), Ok)));
        Assert.Empty(Ids(await TenantScenario.Ok(pmOther.Get("/api/v1/prop/properties?cf.HUONG_BAN_CONG=DONG_NAM"), Ok)));
        Assert.Equal("VALIDATION_ERROR", (await pm.Get("/api/v1/prop/properties?cf.KHONG_CO=1")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await pm.Get("/api/v1/prop/properties?cf.DIEN_TICH_SAN_VUON.min=abc")).ErrorCode);
        Assert.Equal(3, Ids(await TenantScenario.Ok(pm.Get("/api/v1/prop/properties"), Ok)).Count);   // unchanged without cf.*

        // ------------------------------------------------------------------ definitions after use: type locked, options deactivated not removed
        fHuong = await TenantScenario.Ok(admin.Get($"{Defs}/{fHuong.Id}"), Ok);
        Assert.Equal(3, fHuong.Data.GetProperty("valueCount").GetInt32());
        Assert.Equal("CF_TYPE_LOCKED", (await admin.Put($"{Defs}/{fHuong.Id}", new { label = "Hướng", dataType = "TEXT", rowVersion = Rv(fHuong) })).ErrorCode);
        Assert.Equal("CF_OPTION_IN_USE", (await admin.Put($"{Defs}/{fHuong.Id}", new { label = "Hướng", dataType = "SELECT",
            options = new[] { new { code = "TAY_BAC", label = "Tây Bắc" } }, rowVersion = Rv(fHuong) })).ErrorCode);
        fHuong = await TenantScenario.Ok(admin.Put($"{Defs}/{fHuong.Id}", new { label = "Hướng ban công", dataType = "SELECT",
            options = new object[] { new { code = "DONG_NAM", label = "Đông Nam", isActive = false }, new { code = "TAY_BAC", label = "Tây Bắc" },
                new { code = "NAM", label = "Nam" } }, rowVersion = Rv(fHuong) }), Ok);
        Assert.Equal(1, fHuong.Data.GetProperty("options").EnumerateArray().Single(o => o.GetProperty("code").GetString() == "DONG_NAM")
            .GetProperty("usageCount").GetInt32());
        await TenantScenario.Ok(pm.Put(Values("PROPERTY", p1), new { values = new { HUONG_BAN_CONG = "DONG_NAM", DIEN_TICH_SAN_VUON = 13 } }), Ok); // held
        Assert.Equal("VALIDATION_ERROR", (await pm.Put(Values("PROPERTY", p3), new { values = new { HUONG_BAN_CONG = "DONG_NAM" } })).ErrorCode);
        fHuong = await TenantScenario.Ok(admin.Put($"{Defs}/{fHuong.Id}", new { label = "Hướng ban công", dataType = "SELECT",   // unused NAM removed
            options = new object[] { new { code = "DONG_NAM", label = "Đông Nam", isActive = false }, new { code = "TAY_BAC", label = "Tây Bắc" } },
            rowVersion = Rv(fHuong) }), Ok);
        Assert.Equal(2, fHuong.Data.GetProperty("options").GetArrayLength());
        Assert.Equal("CONCURRENCY_CONFLICT", (await admin.Put($"{Defs}/{fHuong.Id}", new { label = "x", dataType = "SELECT",
            options = new object[] { new { code = "DONG_NAM", label = "Đông Nam", isActive = false }, new { code = "TAY_BAC", label = "Tây Bắc" } },
            rowVersion = Convert.ToBase64String(new byte[8]) })).ErrorCode);

        // Clearing a value deletes the row; type change allowed again once no value remains for an unused field.
        var email = (await TenantScenario.Ok(admin.Get($"{Defs}?entityType=PROPERTY"), Ok)).Data.EnumerateArray()
            .Single(d => d.GetProperty("fieldCode").GetString() == "EMAIL_BQL");
        await TenantScenario.Ok(pm.Put(Values("PROPERTY", p1), new { values = new Dictionary<string, object?> { ["EMAIL_BQL"] = null } }), Ok);
        await TenantScenario.Ok(admin.Put($"{Defs}/{email.GetProperty("id").GetInt64()}", new { label = "Ghi chú BQL", dataType = "LONG_TEXT",
            rowVersion = email.GetProperty("rowVersion").GetString() }), Ok);

        // ------------------------------------------------------------------ required fields, deactivation, reorder
        var req = await TenantScenario.Ok(admin.Post(Defs, new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldCode = "NGAY_KHAO_SAT", label = "Ngày khảo sát",
            dataType = "DATE", isRequired = true, scopePropertyTypeIds = new[] { apt } }), Created);
        var missing = await pm.Put(Values("PROPERTY", p1), new { values = new { DIEN_TICH_SAN_VUON = 14 } });
        Assert.Equal("VALIDATION_ERROR", missing.ErrorCode);
        Assert.True(missing.Body.GetProperty("error").GetProperty("details").TryGetProperty("NGAY_KHAO_SAT", out _));
        await TenantScenario.Ok(pm.Put(Values("PROPERTY", p2), new { values = new { DIEN_TICH_SAN_VUON = 41 } }), Ok);   // villa: not in scope
        Assert.Equal("VALIDATION_ERROR", (await pm.Put(Values("PROPERTY", p1), new { values = new { NGAY_KHAO_SAT = "2026-13-01" } })).ErrorCode);
        var withDate = await TenantScenario.Ok(pm.Put(Values("PROPERTY", p1), new { values = new { NGAY_KHAO_SAT = "2026-12-01" } }), Ok);
        Assert.Equal("01/12/2026", Field(withDate, "NGAY_KHAO_SAT").GetProperty("displayValue").GetString());
        await TenantScenario.Ok(admin.Put($"{Defs}/{req.Id}", new { label = "Ngày khảo sát", dataType = "DATE", isRequired = true, isActive = false,
            scopePropertyTypeIds = new[] { apt }, rowVersion = Rv(req) }), Ok);
        Assert.False(HasField(await TenantScenario.Ok(pm.Get(Values("PROPERTY", p3)), Ok), "NGAY_KHAO_SAT"));
        await TenantScenario.Ok(pm.Put(Values("PROPERTY", p3), new { values = new { DIEN_TICH_SAN_VUON = 6 } }), Ok);   // inactive ⇒ not required

        var all = (await TenantScenario.Ok(admin.Get($"{Defs}?entityType=PROPERTY&includeInactive=true"), Ok)).Data.EnumerateArray()
            .Select(d => d.GetProperty("id").GetInt64()).Reverse().ToArray();
        var reordered = await TenantScenario.Ok(admin.Post($"{Defs}/reorder", new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldIds = all }), Ok);
        Assert.Equal(all, reordered.Data.EnumerateArray().Select(d => d.GetProperty("id").GetInt64()).ToArray());
        Assert.Equal("FORBIDDEN", (await pm.Post($"{Defs}/reorder", new { entityType = "PROPERTY", processingPurpose = "Kiểm thử", fieldIds = all })).ErrorCode);

        // Project entity: same framework through the project module's adapter.
        await TenantScenario.Ok(admin.Post(Defs, new { entityType = "PROJECT", processingPurpose = "Kiểm thử", fieldCode = "CHU_DAU_TU_THU_CAP", label = "Chủ đầu tư thứ cấp",
            dataType = "TEXT", maxLength = 200 }), Created);
        var pv = await TenantScenario.Ok(pm.Put(Values("PROJECT", project), new { values = new { CHU_DAU_TU_THU_CAP = "Công ty ABC" } }), Ok);
        Assert.Equal("Công ty ABC", Field(pv, "CHU_DAU_TU_THU_CAP").GetProperty("value").GetString());
        Assert.Equal("FORBIDDEN", (await viewer.Put(Values("PROJECT", project), new { values = new { CHU_DAU_TU_THU_CAP = "X" } })).ErrorCode);

        // ------------------------------------------------------------------ tenant isolation (application and database)
        var other = await TenantScenario.CreateAsync(db, Api);
        Assert.Empty((await TenantScenario.Ok(other.Admin.Get($"{Defs}?entityType=PROPERTY"), Ok)).Data.EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.Get($"{Defs}/{fHuong.Id}")).Status);
        await TenantScenario.Ok(other.Admin.Post(Defs, huong), Created);   // same code in another tenant is fine
        await using (var c = new SqlConnection(db.RuntimeConnectionString))
        {
            await c.OpenAsync();
            var otherTenant = await c.ExecuteScalarAsync<long>("SELECT TOP 1 Id FROM core.Tenant WHERE TenantCode = @Code", new { other.Code });
            await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @otherTenant; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', N'0';",
                new { otherTenant });
            Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.CustomFieldValue WHERE EntityId IN @ids", new { ids = new[] { p1, p2, p3 } }));
            // The runtime login cannot attach a value to another tenant's field, nor delete a definition.
            var ex = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("""
                INSERT core.CustomFieldValue (TenantId, EntityType, EntityId, FieldId, ValueText) VALUES (@otherTenant, 'PROPERTY', 987654321, @field, N'X');
                """, new { otherTenant, field = fHuong.Id }));
            Assert.Contains("CF_FIELD_MISMATCH", ex.Message);
            await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("DELETE FROM core.CustomFieldDefinition WHERE 1 = 0;"));
        }
    }

    [SkippableFact]
    public async Task Custom_fields_on_customers_filter_the_list_within_the_visible_legal_entities()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var le2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        var salesRole = await RoleAsync(t, "SALES", "crm.customer.view", "crm.customer.create", "crm.customer.update", "crm.consent.view",
            "crm.consent.manage");
        var readRole = await RoleAsync(t, "CRM_READ", "crm.customer.view");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_CRM", workflowName = "Duyệt quy tắc CRM",
            documentType = "BUSINESS_RULE", variant = "CRM", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "DPO", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var (sales, _) = await UserAsync(t, "sales", t.LegalEntityId, salesRole);
        var (reader, _) = await UserAsync(t, "reader", t.LegalEntityId, readRole);
        var (sales2, _) = await UserAsync(t, "sales2", le2, salesRole);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        var today = DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");
        var rule = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "CRM_CONSENT_PURPOSES",
            scopeLegalEntityId = t.LegalEntityId, value = new { policyVersion = "2026.1", purposes = new object[]
                { new { code = "CONTRACT", name = "Hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE" } } } },
            legalReference = "Luật BVDLCN 91/2025/QH15, Nghị định 356/2025/NĐ-CP (test)", effectiveFrom = today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{rule.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{rule.Id}/approve"), Ok);
        async Task<long> CustomerAsync(string name, string phone) =>
            (await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new { customerType = "INDIVIDUAL", fullName = name, nationalityCode = "VN",
                contactPoints = new[] { new { channel = "PHONE", value = phone, isPrimary = true } },
                consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } } }), Created)).Id;
        var c1 = await CustomerAsync("Trần Văn Một", "0912000001");
        var c2 = await CustomerAsync("Lê Thị Hai", "0912000002");

        await TenantScenario.Ok(t.Admin.Post(Defs, new { entityType = "CUSTOMER", processingPurpose = "Kiểm thử", fieldCode = "NGHE_NGHIEP", label = "Nghề nghiệp", dataType = "SELECT",
            options = new[] { new { code = "BAC_SI", label = "Bác sĩ" }, new { code = "KINH_DOANH", label = "Kinh doanh" } } }), Created);
        await TenantScenario.Ok(t.Admin.Post(Defs, new { entityType = "CUSTOMER", processingPurpose = "Kiểm thử", fieldCode = "THU_NHAP_DU_KIEN", label = "Thu nhập dự kiến / tháng",
            dataType = "MONEY", minValue = 0 }), Created);
        await TenantScenario.Ok(t.Admin.Post(Defs, new { entityType = "CUSTOMER", processingPurpose = "Kiểm thử", fieldCode = "NGUON_VON", label = "Nguồn vốn", dataType = "MULTI_SELECT",
            options = new[] { new { code = "TU_CO", label = "Tự có" }, new { code = "VAY_NH", label = "Vay ngân hàng" } } }), Created);
        await TenantScenario.Ok(t.Admin.Post(Defs, new { entityType = "CUSTOMER", processingPurpose = "Kiểm thử", fieldCode = "NV_CHAM_SOC", label = "Nhân viên chăm sóc", dataType = "USER" }),
            Created);

        Assert.Equal("VALIDATION_ERROR", (await sales.Put(Values("CUSTOMER", c1), new { values = new { THU_NHAP_DU_KIEN = -1 } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Put(Values("CUSTOMER", c1), new { values = new { THU_NHAP_DU_KIEN = 1.5m } })).ErrorCode); // 0 decimals
        Assert.Equal("VALIDATION_ERROR", (await sales.Put(Values("CUSTOMER", c1), new { values = new { NV_CHAM_SOC = 99999999 } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Put(Values("CUSTOMER", c1), new { values = new { NGUON_VON = "TU_CO" } })).ErrorCode); // not a list
        var s1 = await TenantScenario.Ok(sales.Put(Values("CUSTOMER", c1), new { values = new { NGHE_NGHIEP = "BAC_SI", THU_NHAP_DU_KIEN = 80_000_000,
            NGUON_VON = new[] { "VAY_NH", "TU_CO" }, NV_CHAM_SOC = t.MakerId } }), Ok);
        Assert.Equal(["TU_CO", "VAY_NH"], Field(s1, "NGUON_VON").GetProperty("value").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal("maker", Field(s1, "NV_CHAM_SOC").GetProperty("displayValue").GetString());
        await TenantScenario.Ok(sales.Put(Values("CUSTOMER", c2), new { values = new { NGHE_NGHIEP = "KINH_DOANH", THU_NHAP_DU_KIEN = 30_000_000,
            NGUON_VON = new[] { "TU_CO" } } }), Ok);

        Assert.Equal([c1], Ids(await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?cf.NGHE_NGHIEP=BAC_SI"), Ok)));
        Assert.Equal([c1, c2], Ids(await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?cf.NGHE_NGHIEP=BAC_SI,KINH_DOANH"), Ok)));
        Assert.Equal([c1], Ids(await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?cf.THU_NHAP_DU_KIEN.min=50000000"), Ok)));
        Assert.Equal([c1], Ids(await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?cf.NGUON_VON=VAY_NH"), Ok)));
        Assert.Equal([c1, c2], Ids(await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?cf.NGUON_VON=TU_CO"), Ok)));
        Assert.Equal([c1], Ids(await TenantScenario.Ok(sales.Get($"/api/v1/crm/customers?cf.NV_CHAM_SOC={t.MakerId}"), Ok)));
        Assert.Equal(2, Ids(await TenantScenario.Ok(sales.Get("/api/v1/crm/customers"), Ok)).Count);

        // Read-only user: sees the values, cannot edit. Other legal entity: the customers are not visible, neither are their values.
        var rv = await TenantScenario.Ok(reader.Get(Values("CUSTOMER", c1)), Ok);
        Assert.False(rv.Data.GetProperty("canEdit").GetBoolean());
        Assert.Equal("FORBIDDEN", (await reader.Put(Values("CUSTOMER", c1), new { values = new { NGHE_NGHIEP = "KINH_DOANH" } })).ErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sales2.Get(Values("CUSTOMER", c1))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await sales2.Put(Values("CUSTOMER", c1), new { values = new { NGHE_NGHIEP = "KINH_DOANH" } })).Status);
        Assert.Empty(Ids(await TenantScenario.Ok(sales2.Get("/api/v1/crm/customers?cf.NGHE_NGHIEP=BAC_SI"), Ok)));
    }
}
