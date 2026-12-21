using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Modules.Property;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// E1 slice 1 end-to-end: projects (scope by legal entity / project / assignment), subdivision tree, optimistic concurrency, the property
/// register and the multi-dimensional status framework (single write path, transitions, disabled codes, step-up, history, outbox), and the
/// database defences of V105 (status columns and sales gate denied to the runtime login, initial-status trigger, append-only history).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class ProjectPropertyTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private static readonly string[] ManagerPermissions =
    [
        "prj.project.view", "prj.project.create", "prj.project.update", "prj.project.status.change", "prj.structure.manage", "prj.member.manage",
        "prop.property.view", "prop.property.manage", "prop.property.lock", "prop.propertytype.manage", "prop.status.change",
    ];

    private sealed record Setup(TenantScenario T, long TenantId, ApiUser Manager, long ManagerId);

    /// <summary>Tenant with "pm" holding the project/property manager role on the whole legal entity.</summary>
    private async Task<Setup> SetupAsync()
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "PRJ_MANAGER", name = "Quản lý dự án & quỹ căn",
            permissions = ManagerPermissions }), Created)).Id;
        var pm = await TenantScenario.CreateUser(t.Admin, "pm", t.LegalEntityId);
        var a = await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{pm}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        Assert.Equal("ACTIVE", a.Data.GetProperty("status").GetString());
        var manager = await t.SignInAsync(Api, "pm");
        manager.LegalEntityHeader = t.LegalEntityId.ToString();
        await using var c = await SystemAsync();
        var tenantId = await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
        return new Setup(t, tenantId, manager, pm);
    }

    private async Task<SqlConnection> SystemAsync()
    {
        var c = new SqlConnection(db.SystemConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return c;
    }

    /// <summary>A runtime-login connection in the tenant/legal entity context, as the API opens it.</summary>
    private async Task<SqlConnection> RuntimeAsync(long tenantId, long legalEntityId)
    {
        var c = new SqlConnection(db.RuntimeConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"""
            EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;
            """, new { tenantId, le = legalEntityId.ToString() });
        return c;
    }

    /// <summary>
    /// Stands in for the future sales-gate / price-list slices: the database owner sets a status directly. Not possible for the application
    /// logins (V105 denies it) – asserted in <see cref="Status_columns_sales_gate_and_history_are_protected_in_the_database"/>.
    /// </summary>
    private async Task ForceAsync(Setup s, long propertyId, string column, string status)
    {
        await using var c = new SqlConnection(db.AdminDbConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"""
            EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @TenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;
            """, new { s.TenantId, le = s.T.LegalEntityId.ToString() });
        Assert.Equal(1, await c.ExecuteAsync($"UPDATE prop.Property SET {column} = @status, StatusVersion = StatusVersion + 1 WHERE Id = @propertyId;",
            new { status, propertyId }));
    }

    private static object ProjectBody(string code, string? rowVersion = null) => new
    {
        projectCode = code, projectName = "Dự án " + code, projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79", address = "TP.HCM",
        landAreaM2 = 12000m, plannedUnits = 500, rowVersion,
    };

    private static async Task<(long ProjectId, long SubdivisionId)> ProjectWithTowerAsync(ApiUser u, string code)
    {
        var p = (await TenantScenario.Ok(u.Post("/api/v1/prj/projects", ProjectBody(code)), Created)).Id;
        var tower = (await TenantScenario.Ok(u.Post($"/api/v1/prj/projects/{p}/subdivisions", new { subdivisionCode = "T1", subdivisionName = "Tháp 1",
            subdivisionType = "TOWER", floorsAbove = 30 }), Created)).Id;
        return (p, tower);
    }

    private static async Task<long> TypeAsync(ApiUser u, string code, string category, string basis) =>
        (await TenantScenario.Ok(u.Post("/api/v1/prop/property-types", new { typeCode = code, typeName = code, category, defaultAreaBasis = basis }),
            Created)).Id;

    private static Task<ApiUser.Result> CreateProperty(ApiUser u, long project, long subdivision, long type, string code, string floor = "12",
        decimal? netArea = 75.5m, decimal? landArea = null) =>
        u.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = subdivision, propertyTypeId = type, propertyCode = code,
            floorNo = floor, unitNo = code, direction = "SE", bedrooms = 2, netAreaM2 = netArea, landAreaM2 = landArea });

    private static async Task<string> RowVersionOf(ApiUser u, long propertyId) =>
        (await TenantScenario.Ok(u.Get($"/api/v1/prop/properties/{propertyId}"), Ok)).Data.GetProperty("rowVersion").GetString()!;

    [SkippableFact]
    public async Task Projects_structure_and_members_with_concurrency_and_validation()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        var u = s.Manager;

        var created = await TenantScenario.Ok(u.Post("/api/v1/prj/projects", ProjectBody("SKY")), Created);
        var id = created.Id;
        Assert.Equal(s.T.LegalEntityId, created.Data.GetProperty("legalEntityId").GetInt64());
        Assert.Equal("PLANNING", created.Data.GetProperty("status").GetString());
        Assert.Equal("PRJ_CODE_DUPLICATE", (await u.Post("/api/v1/prj/projects", ProjectBody("sky"))).ErrorCode); // codes are upper-cased
        Assert.Equal("VALIDATION_ERROR", (await u.Post("/api/v1/prj/projects", new { projectCode = "X", projectName = "x", projectType = "CASTLE",
            provinceCode = "79" })).ErrorCode);

        // Update: rowVersion is mandatory (428) and must be current (409).
        var rv = created.Data.GetProperty("rowVersion").GetString();
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await u.Put($"/api/v1/prj/projects/{id}", ProjectBody("SKY"))).Status);
        var updated = await TenantScenario.Ok(u.Put($"/api/v1/prj/projects/{id}", ProjectBody("SKY", rv)), Ok);
        Assert.Equal("CONCURRENCY_CONFLICT", (await u.Put($"/api/v1/prj/projects/{id}", ProjectBody("SKY", rv))).ErrorCode);
        var status = await TenantScenario.Ok(u.Post($"/api/v1/prj/projects/{id}/status", new { status = "PRE_DEVELOPMENT", reason = "Có chủ trương đầu tư",
            rowVersion = updated.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal("PRE_DEVELOPMENT", status.Data.GetProperty("status").GetString());

        // Structure: phase, subdivision tree, no cycle, sales gate closed and not settable here.
        var phaseDto = await TenantScenario.Ok(u.Post($"/api/v1/prj/projects/{id}/phases", new { phaseCode = "GD1", phaseName = "Giai đoạn 1" }), Created);
        var phase = phaseDto.Id;
        var renamed = await TenantScenario.Ok(u.Put($"/api/v1/prj/projects/{id}/phases/{phase}", new { phaseCode = "GD1", phaseName = "Giai đoạn 1 – thấp tầng",
            plannedStart = "2027-01-01", plannedEnd = "2028-06-30", status = "ACTIVE", rowVersion = phaseDto.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal(("Giai đoạn 1 – thấp tầng", "ACTIVE"), (renamed.Data.GetProperty("phaseName").GetString(), renamed.Data.GetProperty("status").GetString()));
        Assert.Equal("CONCURRENCY_CONFLICT", (await u.Put($"/api/v1/prj/projects/{id}/phases/{phase}", new { phaseCode = "GD1", phaseName = "x",
            status = "ACTIVE", rowVersion = phaseDto.Data.GetProperty("rowVersion").GetString() })).ErrorCode);
        var zone = await TenantScenario.Ok(u.Post($"/api/v1/prj/projects/{id}/subdivisions", new { subdivisionCode = "Z1", subdivisionName = "Khu A",
            subdivisionType = "ZONE", phaseId = phase }), Created);
        var tower = await TenantScenario.Ok(u.Post($"/api/v1/prj/projects/{id}/subdivisions", new { subdivisionCode = "T1", subdivisionName = "Tháp 1",
            subdivisionType = "TOWER", parentSubdivisionId = zone.Id, floorsAbove = 25, salesGateLevel = "CONTRACT" }), Created);
        Assert.Equal("CLOSED", tower.Data.GetProperty("salesGateLevel").GetString());
        var cycle = await u.Put($"/api/v1/prj/projects/{id}/subdivisions/{zone.Id}", new { subdivisionCode = "Z1", subdivisionName = "Khu A",
            subdivisionType = "ZONE", parentSubdivisionId = tower.Id, rowVersion = zone.Data.GetProperty("rowVersion").GetString() });
        Assert.Equal("PRJ_SUBDIVISION_CYCLE", cycle.ErrorCode);
        var tree = (await TenantScenario.Ok(u.Get($"/api/v1/prj/projects/{id}/subdivisions?tree=true"), Ok)).Data;
        Assert.Equal("T1", tree[0].GetProperty("children")[0].GetProperty("subdivisionCode").GetString());
        var detail = (await TenantScenario.Ok(u.Get($"/api/v1/prj/projects/{id}"), Ok)).Data;
        Assert.Equal(1, detail.GetProperty("phases").GetArrayLength());
        Assert.Equal(2, detail.GetProperty("subdivisions").GetArrayLength());

        // Members: added, then ended (removed when not started yet).
        var member = await TenantScenario.Ok(u.Post($"/api/v1/prj/projects/{id}/members", new { userId = s.T.MakerId, projectRole = "SITE_ENGINEER" }), Created);
        Assert.Equal("VALIDATION_ERROR", (await u.Post($"/api/v1/prj/projects/{id}/members", new { userId = 999999, projectRole = "SITE_ENGINEER" })).ErrorCode);
        Assert.Single((await TenantScenario.Ok(u.Get($"/api/v1/prj/projects/{id}/members"), Ok)).Data.EnumerateArray());
        await TenantScenario.Ok(u.Delete($"/api/v1/prj/projects/{id}/members/{member.Id}"), Ok);
        Assert.Empty((await TenantScenario.Ok(u.Get($"/api/v1/prj/projects/{id}/members"), Ok)).Data.EnumerateArray());

        // Everything is audited.
        await using var c = await SystemAsync();
        Assert.True(await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE TenantId = @TenantId AND EntityName LIKE 'prj.%'",
            new { s.TenantId }) >= 8);
    }

    [SkippableFact]
    public async Task Project_data_scope_follows_role_assignment_scope()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        var p1 = (await TenantScenario.Ok(s.Manager.Post("/api/v1/prj/projects", ProjectBody("P1")), Created)).Id;
        var p2 = (await TenantScenario.Ok(s.Manager.Post("/api/v1/prj/projects", ProjectBody("P2")), Created)).Id;
        var viewRole = (await TenantScenario.Ok(s.T.Admin.Post("/api/v1/core/roles", new { code = "PRJ_VIEWER", name = "Xem dự án",
            permissions = new[] { "prj.project.view", "prop.property.view" } }), Created)).Id;

        async Task<ApiUser> ViewerAsync(string name, object scope)
        {
            var id = await TenantScenario.CreateUser(s.T.Admin, name, s.T.LegalEntityId);
            await TenantScenario.Ok(s.T.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId = viewRole, scope }), Created);
            return await s.T.SignInAsync(Api, name);
        }

        static async Task<long[]> Visible(ApiUser u) => (await TenantScenario.Ok(u.Get("/api/v1/prj/projects"), Ok)).Data.GetProperty("items")
            .EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Order().ToArray();

        var byProject = await ViewerAsync("v_project", new { v = 1, projectIds = new[] { p2 } });
        Assert.Equal([p2], await Visible(byProject));
        Assert.Equal(HttpStatusCode.NotFound, (await byProject.Get($"/api/v1/prj/projects/{p1}")).Status);

        var byAssignment = await ViewerAsync("v_assigned", new { v = 1, assignedProjects = true });
        Assert.Empty(await Visible(byAssignment));
        var viewerId = (await TenantScenario.Ok(s.T.Admin.Get("/api/v1/core/users"), Ok)).Data.EnumerateArray()
            .Single(x => x.GetProperty("userName").GetString() == "v_assigned").GetProperty("id").GetInt64();
        await TenantScenario.Ok(s.Manager.Post($"/api/v1/prj/projects/{p1}/members", new { userId = viewerId, projectRole = "VIEWER",
            validFrom = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd") }), Created);
        Assert.Equal([p1], await Visible(byAssignment));

        // A dimension that is not anchored on projects yet (own) matches nothing – never wider than granted.
        var byOwn = await ViewerAsync("v_own", new { v = 1, own = true });
        Assert.Empty(await Visible(byOwn));

        var all = await ViewerAsync("v_all", new { v = 1, legalEntityIds = new[] { s.T.LegalEntityId } });
        Assert.Equal(new[] { p1, p2 }.Order().ToArray(), await Visible(all));
        Assert.Equal(HttpStatusCode.Forbidden, (await all.Post("/api/v1/prj/projects", ProjectBody("P3"))).Status); // view only

        // ADR-067: editing a role. Renaming and removing permissions apply to holders at once; a critical permission is never added
        // to a role people already hold (that would skip the two-person approval); an empty role is refused.
        Assert.Equal(HttpStatusCode.Forbidden, (await all.Put($"/api/v1/core/roles/{viewRole}", new { name = "x", permissions = new[] { "prj.project.view" } })).Status);
        await TenantScenario.Ok(s.T.Admin.Put($"/api/v1/core/roles/{viewRole}", new { name = "Chỉ xem dự án", description = "Không xem căn",
            permissions = new[] { "prj.project.view" } }), Ok);
        var edited = (await TenantScenario.Ok(s.T.Admin.Get("/api/v1/core/roles"), Ok)).Data.EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == viewRole);
        Assert.Equal("Chỉ xem dự án", edited.GetProperty("roleName").GetString());
        Assert.Equal(["prj.project.view"], edited.GetProperty("permissions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await all.Get("/api/v1/prop/properties")).Status);
        Assert.Equal("ROLE_CRITICAL_ADD_WITH_HOLDERS", (await s.T.Admin.Put($"/api/v1/core/roles/{viewRole}", new { name = "Chỉ xem dự án",
            permissions = new[] { "prj.project.view", "crm.customer.pii.view" } })).ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.T.Admin.Put($"/api/v1/core/roles/{viewRole}", new { name = "Rỗng", permissions = Array.Empty<string>() })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await s.T.Admin.Put("/api/v1/core/roles/999999", new { name = "x", permissions = new[] { "prj.project.view" } })).Status);
    }

    [SkippableFact]
    public async Task Property_status_framework_lock_unlock_history_outbox_and_guards()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        var u = s.Manager;
        var (project, tower) = await ProjectWithTowerAsync(u, "RIVER");
        var apt = await TypeAsync(u, "APT2PN", "APARTMENT", "NET");
        Assert.Equal("PROP_TYPE_CODE_DUPLICATE", (await u.Post("/api/v1/prop/property-types", new { typeCode = "apt2pn", typeName = "x",
            category = "APARTMENT", defaultAreaBasis = "NET" })).ErrorCode);

        var created = await TenantScenario.Ok(CreateProperty(u, project, tower, apt, "T1-12A"), Created);
        var id = created.Id;
        var st = created.Data.GetProperty("statuses");
        Assert.Equal(("NOT_RELEASED", "NONE", "NOT_STARTED", "NOT_PLANNED", "DOSSIER_INCOMPLETE", "NOT_IN_USE", "NOT_STARTED"),
            (st.GetProperty("sales").GetString(), st.GetProperty("payment").GetString(), st.GetProperty("construction").GetString(),
             st.GetProperty("handover").GetString(), st.GetProperty("legal").GetString(), st.GetProperty("occupancy").GetString(),
             st.GetProperty("warranty").GetString()));
        Assert.Equal("PROP_CODE_DUPLICATE", (await CreateProperty(u, project, tower, apt, "T1-12A")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await CreateProperty(u, project, tower, apt, "T1-12B", netArea: null)).ErrorCode); // basis NET needs net area
        await TenantScenario.Ok(CreateProperty(u, project, tower, apt, "T1-15A", floor: "15"), Created);

        // Not released yet: cannot be locked; releasing needs an open sales gate and an active price (fail closed today).
        var rv = await RowVersionOf(u, id);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await u.Post($"/api/v1/prop/properties/{id}/lock", new { reason = "Giữ cho CĐT", rowVersion = rv })).ErrorCode);
        var preview = await TenantScenario.Ok(u.Post($"/api/v1/prop/properties/{id}/status-changes/preview",
            new { dimension = "SALES", toStatus = "AVAILABLE", reason = "Mở bán" }), Ok);
        Assert.False(preview.Data.GetProperty("allowed").GetBoolean());

        await ForceAsync(s, id, "SalesStatus", "AVAILABLE");
        rv = await RowVersionOf(u, id);
        Assert.Equal("VALIDATION_ERROR", (await u.Post($"/api/v1/prop/properties/{id}/lock", new { reason = " ", rowVersion = rv })).ErrorCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await u.Post($"/api/v1/prop/properties/{id}/lock", new { reason = "Giữ cho CĐT" })).Status);
        var locked = await TenantScenario.Ok(u.Post($"/api/v1/prop/properties/{id}/lock", new { reason = "Giữ cho CĐT", rowVersion = rv }), Ok);
        Assert.Equal(("AVAILABLE", "LOCKED"), (locked.Data.GetProperty("fromStatus").GetString(), locked.Data.GetProperty("toStatus").GetString()));
        Assert.Equal("CONCURRENCY_CONFLICT", (await u.Post($"/api/v1/prop/properties/{id}/unlock", new { reason = "Mở lại", rowVersion = rv })).ErrorCode);
        var detail = (await TenantScenario.Ok(u.Get($"/api/v1/prop/properties/{id}"), Ok)).Data;
        Assert.Equal("Giữ cho CĐT", detail.GetProperty("lockReason").GetString());
        // LD-015 (A03-T19): unlocking passes the release guard – sales gate closed / no active price → refused, the unit stays LOCKED
        // (the successful unlock is in GovernanceInventoryTests).
        Assert.Equal("SAL_SALES_GATE_CLOSED", (await u.Post($"/api/v1/prop/properties/{id}/unlock",
            new { reason = "Mở lại", rowVersion = detail.GetProperty("rowVersion").GetString() })).ErrorCode);
        detail = (await TenantScenario.Ok(u.Get($"/api/v1/prop/properties/{id}"), Ok)).Data;
        Assert.Equal("Giữ cho CĐT", detail.GetProperty("lockReason").GetString());

        // Transaction-driven moves belong to M09 (sal): a manual command cannot fake a hold.
        await u.StepUp(TenantScenario.NewPassword);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await u.Post($"/api/v1/prop/properties/{id}/status-changes", new { dimension = "SALES",
            toStatus = "HOLD", reason = "thử", rowVersion = detail.GetProperty("rowVersion").GetString() })).ErrorCode);

        var history = (await TenantScenario.Ok(u.Get($"/api/v1/prop/properties/{id}/status-history?dimension=SALES"), Ok)).Data;
        Assert.Equal(1, history.GetArrayLength());
        Assert.Equal(("AVAILABLE", "LOCKED", "prop", "USER"), (history[0].GetProperty("fromStatus").GetString(), history[0].GetProperty("toStatus").GetString(),
            history[0].GetProperty("sourceModule").GetString(), history[0].GetProperty("changedByType").GetString()));

        await using var c = await SystemAsync();
        Assert.Equal(1, await c.ExecuteScalarAsync<int>($"""
            SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @TenantId AND EventType = 'Property.StatusChanged'
              AND {SqlCompat.JsonValue("PayloadJson", "$.propertyId")} = CAST(@id AS nvarchar(20));
            """, new { s.TenantId, id }));

        // Inventory views.
        var grid = (await TenantScenario.Ok(u.Get($"/api/v1/prop/inventory/grid?projectId={project}&colorBy=sales"), Ok)).Data;
        Assert.Equal("15", grid.GetProperty("floors")[0].GetProperty("floorNo").GetString()); // highest floor first
        Assert.Equal(1, grid.GetProperty("counts").GetProperty("LOCKED").GetInt32());
        var summary = (await TenantScenario.Ok(u.Get($"/api/v1/prop/inventory/summary?projectId={project}&dimension=sales"), Ok)).Data;
        Assert.Equal(2, summary.EnumerateArray().Sum(x => x.GetProperty("count").GetInt32()));
        var list = (await TenantScenario.Ok(u.Get($"/api/v1/prop/properties?projectId={project}&salesStatus=AVAILABLE,LOCKED"), Ok)).Data;
        Assert.Equal(1, list.GetProperty("total").GetInt64());
        Assert.Equal("VALIDATION_ERROR", (await u.Get($"/api/v1/prop/properties?salesStatus=SOLD")).ErrorCode);

        // A project that has properties is not deleted.
        var prj = (await TenantScenario.Ok(u.Get($"/api/v1/prj/projects/{project}"), Ok)).Data;
        Assert.Equal("PRJ_HAS_PROPERTIES", (await u.Delete($"/api/v1/prj/projects/{project}?rowVersion={Uri.EscapeDataString(prj.GetProperty("rowVersion").GetString()!)}")).ErrorCode);
    }

    [SkippableFact]
    public async Task Construction_override_needs_step_up_moves_one_enabled_stage_and_honours_disabled_codes()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        var u = s.Manager;
        var (project, tower) = await ProjectWithTowerAsync(u, "LAND");
        var apt = await TypeAsync(u, "APT", "APARTMENT", "NET");
        var plot = await TypeAsync(u, "PLOT", "LAND_PLOT", "LAND");
        var a = (await TenantScenario.Ok(CreateProperty(u, project, tower, apt, "A-1"), Created)).Id;
        var l = (await TenantScenario.Ok(CreateProperty(u, project, tower, plot, "L-1", floor: "", netArea: null, landArea: 100m), Created)).Id;

        object Body(string to, string rv) => new { dimension = "CONSTRUCTION", toStatus = to, reason = "Cập nhật tiến độ theo biên bản hiện trường", rowVersion = rv };

        Assert.Equal("STEP_UP_REQUIRED", (await u.Post($"/api/v1/prop/properties/{a}/status-changes", Body("FOUNDATION", await RowVersionOf(u, a)))).ErrorCode);
        await u.StepUp(TenantScenario.NewPassword);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED",
            (await u.Post($"/api/v1/prop/properties/{a}/status-changes", Body("FINISHING", await RowVersionOf(u, a)))).ErrorCode); // skips stages
        await TenantScenario.Ok(u.Post($"/api/v1/prop/properties/{a}/status-changes", Body("FOUNDATION", await RowVersionOf(u, a))), Ok);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED",
            (await u.Post($"/api/v1/prop/properties/{a}/status-changes", Body("NOT_STARTED", await RowVersionOf(u, a)))).ErrorCode); // no step back

        // Land plot: foundation/structure do not apply, so the next enabled stage is finishing.
        Assert.Equal("PROP_STATUS_DISABLED", (await u.Post($"/api/v1/prop/properties/{l}/status-changes", Body("FOUNDATION", await RowVersionOf(u, l)))).ErrorCode);
        await TenantScenario.Ok(u.Post($"/api/v1/prop/properties/{l}/status-changes", Body("FINISHING", await RowVersionOf(u, l))), Ok);

        // The handover dimension belongs to M21 (hdo): M06 cannot write it at all (and C02 would block it for an unsold property anyway).
        Assert.Equal("PROP_STATUS_NOT_OWNER", (await u.Post($"/api/v1/prop/properties/{a}/status-changes",
            new { dimension = "HANDOVER", toStatus = "PENDING_ELIGIBILITY", reason = "x", rowVersion = await RowVersionOf(u, a) })).ErrorCode);

        var catalog = (await TenantScenario.Ok(u.Get("/api/v1/prop/status-catalog"), Ok)).Data;
        Assert.Equal(7, catalog.GetProperty("dimensions").GetArrayLength());
    }

    [SkippableFact]
    public async Task Status_columns_sales_gate_and_history_are_protected_in_the_database()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync();
        var (project, tower) = await ProjectWithTowerAsync(s.Manager, "SAFE");
        var type = await TypeAsync(s.Manager, "APT", "APARTMENT", "NET");
        var id = (await TenantScenario.Ok(CreateProperty(s.Manager, project, tower, type, "S-1"), Created)).Id;

        await using var rt = await RuntimeAsync(s.TenantId, s.T.LegalEntityId);
        async Task<int> Denied(string sql, object? p = null)
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p));
            return e.Number;
        }
        Assert.Equal(230, await Denied("UPDATE prop.Property SET SalesStatus = 'AVAILABLE' WHERE Id = @id", new { id }));     // column DENY
        Assert.Equal(230, await Denied("UPDATE prop.Property SET StatusVersion = 99 WHERE Id = @id", new { id }));
        Assert.Equal(230, await Denied("UPDATE prj.Subdivision SET SalesGateLevel = 'CONTRACT' WHERE Id = @tower", new { tower }));
        Assert.Equal(229, await Denied("UPDATE prop.PropertyStatusHistory SET Reason = 'x'"));
        Assert.Equal(229, await Denied("DELETE prop.Property WHERE Id = @id", new { id }));
        Assert.Equal(229, await Denied("INSERT prop.PropertyStatusCode (DimensionCode, StatusCode, DefaultLabelVi, DefaultLabelEn, IsInitial, IsTerminal, SortOrder) VALUES ('SALES','SOLD','x','x',0,0,1)"));
        // Other attributes stay writable (the service does it with rowVersion checks).
        Assert.Equal(1, await rt.ExecuteAsync("UPDATE prop.Property SET ViewDescription = N'Hướng sông' WHERE Id = @id", new { id }));
        // A property cannot be created in a non-initial status.
        var insert = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("""
            INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, NetAreaM2, PriceAreaBasis, SalesStatus)
            VALUES (@TenantId, @le, @project, @tower, 'S-2', @type, 50, 'NET', 'AVAILABLE');
            """, new { s.TenantId, le = s.T.LegalEntityId, project, tower, type }));
        Assert.Equal(51030, insert.Number);
        // The procedure re-checks version and from-status: a stale apply changes nothing.
        var stale = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("""
            EXEC prop.usp_ApplyPropertyStatus @PropertyId = @id, @DimensionCode = 'CONSTRUCTION', @FromStatus = 'NOT_STARTED', @ToStatus = 'FOUNDATION',
                @ExpectedVersion = 5, @At = '2026-01-01';
            """, new { id }));
        Assert.Equal(51033, stale.Number);

        // The seeded catalogue matches the rules in code.
        await using var c = await SystemAsync();
        var seeded = (await c.QueryAsync<(string D, string S)>("SELECT DimensionCode, StatusCode FROM prop.PropertyStatusCode ORDER BY DimensionCode, SortOrder"))
            .GroupBy(x => x.D).ToDictionary(g => g.Key, g => g.Select(x => x.S).ToArray());
        Assert.Equal(PropertyStatusRules.Codes.Keys.Order(), seeded.Keys.Order());
        foreach (var (dim, codes) in PropertyStatusRules.Codes) Assert.Equal(codes, seeded[dim]);
        Assert.Equal(PropertyStatusRules.Initial.OrderBy(x => x.Key), (await c.QueryAsync<(string D, string S)>(
            "SELECT DimensionCode, StatusCode FROM prop.PropertyStatusCode WHERE IsInitial = 1")).Select(x => KeyValuePair.Create(x.D, x.S)).OrderBy(x => x.Key));
    }
}
