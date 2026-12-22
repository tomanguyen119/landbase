using System.Net;
using System.Text;
using System.Text.Json;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-103: editing a legal entity (RowVersion, audit before/after, critical permission), the read-only activity log (core.audit.view,
/// legal-entity isolation, tenant isolation) and bulk import of properties (preview → commit, all or nothing).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AdminGapsTests(SqlFixture db)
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

    private static object Edit(string rowVersion, string legalName, string? taxCode = null) => new
    {
        legalName, shortName = "DA1", taxCode, enterpriseRegNo = "0312345678", registeredAddress = "12 Lê Lợi, Phường Bến Thành, TP. Hồ Chí Minh",
        legalRepName = "Nguyễn Văn A", legalRepTitle = "Tổng giám đốc", entityType = "PROJECT_COMPANY", isDeveloper = true, hasForeignInvestment = false,
        rowVersion,
    };

    [SkippableFact]
    public async Task Legal_entity_edit_is_versioned_audited_permissioned_and_isolated_and_the_activity_log_shows_it_read_only()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var other = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var url = $"/api/v1/core/legal-entities/{t.LegalEntityId}";

        // ------------------------------------------------------------------ edit with RowVersion
        var detail = await TenantScenario.Ok(admin.Get(url), Ok);
        Assert.Equal("LE1", detail.Data.GetProperty("legalEntityCode").GetString());
        var rv = detail.Data.GetProperty("rowVersion").GetString()!;
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await admin.Put(url, Edit(null!, "Công ty dự án 1 – mới"))).Status);
        var edited = await TenantScenario.Ok(admin.Put(url, Edit(rv, "Công ty TNHH Dự án Một", "0101234567")), Ok);
        Assert.Equal("Công ty TNHH Dự án Một", edited.Data.GetProperty("legalName").GetString());
        Assert.Equal("0101234567", edited.Data.GetProperty("taxCode").GetString());
        Assert.Equal("Nguyễn Văn A", edited.Data.GetProperty("legalRepName").GetString());
        Assert.Equal("LE1", edited.Data.GetProperty("legalEntityCode").GetString());   // the code is not editable
        var stale = await admin.Put(url, Edit(rv, "Ghi đè"));
        Assert.Equal((HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT"), (stale.Status, stale.ErrorCode));
        Assert.Equal("VALIDATION_ERROR", (await admin.Put(url, Edit(edited.Data.GetProperty("rowVersion").GetString()!, ""))).ErrorCode);

        // Tax codes stay unique in the tenant.
        var le2 = (await TenantScenario.Ok(admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty 2", entityType = "OTHER",
            taxCode = "0109999999" }), Created)).Id;
        var dup = await admin.Put(url, Edit(edited.Data.GetProperty("rowVersion").GetString()!, "Công ty TNHH Dự án Một", "0109999999"));
        Assert.Equal((HttpStatusCode.Conflict, "CORE_TAX_CODE_DUPLICATE"), (dup.Status, dup.ErrorCode));
        // The list shows the new name.
        var list = await TenantScenario.Ok(admin.Get("/api/v1/core/legal-entities"), Ok);
        Assert.Contains("Công ty TNHH Dự án Một", list.Data.EnumerateArray().Select(x => x.GetProperty("legalName").GetString()));

        // ------------------------------------------------------------------ 403: view only, no core.legalentity.manage / core.audit.view
        var viewer = await UserWithRoleAsync(t, "leviewer", "core.legalentity.view");
        Assert.Equal(Ok, (await viewer.Get(url)).Status);
        var forbidden = await viewer.Put(url, Edit(edited.Data.GetProperty("rowVersion").GetString()!, "Không được"));
        Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (forbidden.Status, forbidden.ErrorCode));
        Assert.Equal("FORBIDDEN", (await viewer.Get("/api/v1/core/audit-log")).ErrorCode);

        // ------------------------------------------------------------------ RLS: another tenant can neither see nor edit
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.Get(url)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.Put(url, Edit(edited.Data.GetProperty("rowVersion").GetString()!, "Chiếm"))).Status);
        Assert.Equal("Công ty TNHH Dự án Một", (await TenantScenario.Ok(admin.Get(url), Ok)).Data.GetProperty("legalName").GetString());

        // ------------------------------------------------------------------ activity log (member of LE1 only)
        var auditor = await UserWithRoleAsync(t, "auditor", "core.audit.view");
        var log = await TenantScenario.Ok(auditor.Get($"/api/v1/core/audit-log?entityName=core.LegalEntity&entityId={t.LegalEntityId}"), Ok);
        var items = log.Data.GetProperty("items").EnumerateArray().ToList();
        var taxChange = items.Single(i => i.GetProperty("action").GetString() == "UPDATE_TAX_CODE");
        Assert.Equal("admin", taxChange.GetProperty("userName").GetString());
        Assert.Contains(items, i => i.GetProperty("action").GetString() == "CREATE");
        var entry = await TenantScenario.Ok(auditor.Get($"/api/v1/core/audit-log/{taxChange.GetProperty("id").GetInt64()}"), Ok);
        var changes = entry.Data.GetProperty("changes").EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
        Assert.Equal("Công ty dự án 1", changes["legalName"].GetProperty("before").GetString());
        Assert.Equal("Công ty TNHH Dự án Một", changes["legalName"].GetProperty("after").GetString());
        Assert.Equal(JsonValueKind.Null, changes["taxCode"].GetProperty("before").ValueKind);
        Assert.Equal("0101234567", changes["taxCode"].GetProperty("after").GetString());
        Assert.False(changes.ContainsKey("entityType"));   // unchanged fields are not logged
        // Filters: action, user, date range, prefix.
        Assert.Equal(1, (await TenantScenario.Ok(auditor.Get($"/api/v1/core/audit-log?action=update_tax_code&entityId={t.LegalEntityId}"), Ok))
            .Data.GetProperty("total").GetInt64());
        Assert.Equal(0, (await TenantScenario.Ok(auditor.Get($"/api/v1/core/audit-log?entityName=core.LegalEntity&userId=999999999"), Ok))
            .Data.GetProperty("total").GetInt64());
        Assert.Equal(0, (await TenantScenario.Ok(auditor.Get("/api/v1/core/audit-log?entityName=core.LegalEntity&from=2020-01-01&to=2020-01-31"), Ok))
            .Data.GetProperty("total").GetInt64());
        Assert.True((await TenantScenario.Ok(auditor.Get("/api/v1/core/audit-log?entityName=core.&pageSize=5"), Ok)).Data.GetProperty("total").GetInt64() >= 2);
        Assert.Equal("VALIDATION_ERROR", (await auditor.Get("/api/v1/core/audit-log?from=2020-01-01&to=2023-01-01")).ErrorCode);
        // Legal-entity isolation: LE2's rows are outside the auditor's working context; tenant-level rows (no legal entity) are visible.
        Assert.Equal(0, (await TenantScenario.Ok(auditor.Get($"/api/v1/core/audit-log?entityName=core.LegalEntity&entityId={le2}"), Ok))
            .Data.GetProperty("total").GetInt64());
        Assert.True((await TenantScenario.Ok(auditor.Get("/api/v1/core/audit-log?entityName=core.Role"), Ok)).Data.GetProperty("total").GetInt64() >= 1);
        // Tenant isolation: the other tenant's administrator sees none of these rows.
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.Get($"/api/v1/core/audit-log/{taxChange.GetProperty("id").GetInt64()}")).Status);
        var otherLog = await TenantScenario.Ok(other.Admin.Get($"/api/v1/core/audit-log?entityName=core.LegalEntity&entityId={t.LegalEntityId}"), Ok);
        Assert.Equal(0, otherLog.Data.GetProperty("total").GetInt64());
        // Read-only: there is no route to change or delete a log entry.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await admin.Delete($"/api/v1/core/audit-log/{taxChange.GetProperty("id").GetInt64()}")).Status);
    }

    private static readonly string[] ImportPermissions =
    [
        "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view", "prop.property.manage", "prop.propertytype.manage",
        "prop.property.import",
    ];

    private static byte[] Csv(params string[] lines) =>
        [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(string.Join("\n", lines))];

    private const string Header = "Mã sản phẩm,Mã phân khu,Mã loại sản phẩm,Tầng,Số căn,Hướng,Phòng ngủ,Diện tích thông thủy,Thời hạn sử dụng đất,Người nước ngoài được mua";

    [SkippableFact]
    public async Task Property_import_previews_every_row_then_commits_all_or_nothing_within_the_permission_and_the_tenant()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var other = await TenantScenario.CreateAsync(db, Api);
        var pm = await UserWithRoleAsync(t, "importer", ImportPermissions);
        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "IMP", projectName = "Dự án nhập",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79", address = "TP.HCM", landAreaM2 = 12000m, plannedUnits = 500 }), Created)).Id;
        await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1", subdivisionName = "Tháp 1",
            subdivisionType = "TOWER", floorsAbove = 30 }), Created);
        await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT2", typeName = "Căn 2PN", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created);
        var fields = new Dictionary<string, string> { ["projectId"] = project.ToString() };

        var template = await pm.GetRaw("/api/v1/prop/properties/imports/template");
        Assert.Equal(Ok, template.Status);
        Assert.Contains("Mã sản phẩm", Encoding.UTF8.GetString(template.Bytes));

        // A file with errors: nothing is created, every row is reported.
        var bad = Csv(Header,
            "T1-0101,T1,APT2,01,01,SE,2,68.5,Lâu dài,Có",
            "T1-0101,T1,APT2,01,02,SE,2,70,,",          // duplicate in the file
            "T1-0103,XX,APT2,01,03,SE,2,70,,",          // unknown subdivision
            "T1-0104,T1,NOPE,01,04,SE,2,70,,",          // unknown type
            "T1-0105,T1,APT2,01,05,QQ,2,70,,",          // bad direction
            "T1-0106,T1,APT2,01,06,SE,2,,,");           // no NET area (price basis)
        var preview = await TenantScenario.Ok(pm.Upload("/api/v1/prop/properties/imports/preview", "sp.csv", bad, fields), Ok);
        Assert.Equal((6, 1, 5), (preview.Data.GetProperty("totalRows").GetInt32(), preview.Data.GetProperty("validRows").GetInt32(),
            preview.Data.GetProperty("errorRows").GetInt32()));
        var commitBad = await pm.Upload("/api/v1/prop/properties/imports/commit", "sp.csv", bad, fields);
        Assert.Equal("PROP_IMPORT_HAS_ERRORS", commitBad.ErrorCode);
        Assert.Equal(0, (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties?projectId={project}"), Ok)).Data.GetProperty("total").GetInt64());
        Assert.Single((await TenantScenario.Ok(pm.Upload("/api/v1/prop/properties/imports/preview", "sp.pdf", bad, fields), Ok))
            .Data.GetProperty("fileErrors").EnumerateArray());

        // A clean file: preview stores nothing, commit creates every row.
        var good = Csv(Header, "T1-0101,T1,APT2,01,01,SE,2,68.5,Lâu dài,Có", "t1-0102,t1,apt2,01,02,NW,3,\"95,2\",,Không");
        var ok = await TenantScenario.Ok(pm.Upload("/api/v1/prop/properties/imports/preview", "sp.csv", good, fields), Ok);
        Assert.Equal(0, ok.Data.GetProperty("errorRows").GetInt32());
        Assert.Equal(0, (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties?projectId={project}"), Ok)).Data.GetProperty("total").GetInt64());
        var done = await TenantScenario.Ok(pm.Upload("/api/v1/prop/properties/imports/commit", "sp.csv", good, fields), Ok);
        Assert.Equal(2, done.Data.GetProperty("createdIds").GetArrayLength());
        var props = await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties?projectId={project}&sort=propertyCode"), Ok);
        var second = props.Data.GetProperty("items").EnumerateArray().Single(p => p.GetProperty("propertyCode").GetString() == "T1-0102");
        Assert.Equal(95.2m, second.GetProperty("netAreaM2").GetDecimal());
        Assert.False(second.GetProperty("foreignBuyerEligible").GetBoolean());
        Assert.Equal("NOT_RELEASED", second.GetProperty("statuses").GetProperty("sales").GetString());
        // Importing again: the codes now exist.
        Assert.Equal(2, (await TenantScenario.Ok(pm.Upload("/api/v1/prop/properties/imports/preview", "sp.csv", good, fields), Ok))
            .Data.GetProperty("errorRows").GetInt32());

        // 403 without prop.property.import; another tenant does not see the project (404).
        var manager = await UserWithRoleAsync(t, "propmgr", "prop.property.view", "prop.property.manage");
        Assert.Equal("FORBIDDEN", (await manager.Upload("/api/v1/prop/properties/imports/preview", "sp.csv", good, fields)).ErrorCode);
        var otherPm = await UserWithRoleAsync(other, "importer", ImportPermissions);
        Assert.Equal(HttpStatusCode.NotFound, (await otherPm.Upload("/api/v1/prop/properties/imports/commit", "sp.csv",
            Csv(Header, "X-1,T1,APT2,01,01,SE,2,68.5,,"), fields)).Status);
    }

    [SkippableFact]
    public async Task An_administrator_gives_another_user_legal_entities_never_their_own_and_the_header_follows_at_once()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var le2 = (await admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2", entityType = "PROJECT_COMPANY" })).Id;
        var me2 = (await t.Admin2.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        var me1 = (await admin.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        var url = $"/api/v1/core/users/{me2}/legal-entities";

        // the migrator-made administrator belongs to no legal entity: a business header is refused
        Assert.Empty((await TenantScenario.Ok(admin.Get(url), Ok)).Data.EnumerateArray());
        t.Admin2.LegalEntityHeader = le2.ToString();
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Admin2.Get("/api/v1/auth/me")).Status);

        // nobody changes their own memberships; validation; then the other administrator adds them
        t.Admin2.LegalEntityHeader = null;
        Assert.Equal("SOD_VIOLATION", (await t.Admin2.Put(url, new { legalEntityIds = new[] { le2 } })).ErrorCode);
        Assert.Equal("SOD_VIOLATION", (await admin.Put($"/api/v1/core/users/{me1}/legal-entities", new { legalEntityIds = new[] { le2 } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Put(url, new { legalEntityIds = Array.Empty<long>() })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Put(url, new { legalEntityIds = new[] { le2 }, defaultLegalEntityId = t.LegalEntityId })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await admin.Put(url, new { legalEntityIds = new[] { le2, 999_999_999L } })).ErrorCode);
        var set = await TenantScenario.Ok(admin.Put(url, new { legalEntityIds = new[] { t.LegalEntityId, le2 }, defaultLegalEntityId = le2 }), Ok);
        t.Admin2.LegalEntityHeader = le2.ToString();
        Assert.Equal([(t.LegalEntityId, false), (le2, true)], set.Data.EnumerateArray()
            .Select(x => (x.GetProperty("legalEntityId").GetInt64(), x.GetProperty("isDefault").GetBoolean())).ToArray());
        Assert.Equal(HttpStatusCode.OK, (await t.Admin2.Get("/api/v1/auth/me")).Status);   // membership grants the context, not permissions

        // replacing the set removes a membership at once; idempotent; audited before / after
        await TenantScenario.Ok(admin.Put(url, new { legalEntityIds = new[] { t.LegalEntityId } }), Ok);
        var again = await TenantScenario.Ok(admin.Put(url, new { legalEntityIds = new[] { t.LegalEntityId } }), Ok);
        Assert.Equal([(t.LegalEntityId, true)], again.Data.EnumerateArray()
            .Select(x => (x.GetProperty("legalEntityId").GetInt64(), x.GetProperty("isDefault").GetBoolean())).ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Admin2.Get("/api/v1/auth/me")).Status);
        var log = await TenantScenario.Ok(admin.Get($"/api/v1/core/audit-log?entityName=core.AppUser&entityId={me2}&action=SET_LEGAL_ENTITIES"), Ok);
        Assert.Equal(3, log.Data.GetProperty("items").GetArrayLength());
    }
}
