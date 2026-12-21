using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// LD-026: a confirmed construction milestone moves the CONSTRUCTION status of exactly the units its mappings cover (block + floor range, list of
/// units; inactive mappings and other codes ignored), through the property status service with the milestone as source; a confirmed milestone is
/// never revoked (API and V124/V179 trigger) – a correction is a new milestone naming it. LD-041: stage templates per project type (standard,
/// tenant-customised), no reopen of a closed stage (API and V179 trigger) – adjustment stage instead; a stage that requires a second approval is
/// closed by another person through the workflow PROJECT_STAGE_CLOSE, never by its requester. Tenant isolation of the new tables.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class MilestoneUnitMapStageTemplateTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).ToString("yyyy-MM-dd");
    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static string Rv(JsonElement e) => e.GetProperty("rowVersion").GetString()!;
    private static string Status(ApiUser.Result r) => r.Data.GetProperty("status").GetString()!;

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return (u, id);
    }

    private static async Task<string> Construction(ApiUser u, long id) =>
        (await TenantScenario.Ok(u.Get($"/api/v1/prop/properties/{id}"), Ok)).Data.GetProperty("statuses").GetProperty("construction").GetString()!;

    private static readonly string[] SitePermissions =
    [
        "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view", "prop.property.manage", "prop.propertytype.manage",
        "ops.milestone.view", "ops.milestone.manage", "ops.milestone.report", "doc.document.view", "doc.document.upload",
    ];

    private sealed record Site(TenantScenario T, ApiUser Pm, ApiUser Confirmer, long Project, long T1, long T2, Dictionary<string, long> Units, long Record);

    private async Task<Site> ArrangeSiteAsync(string prefix)
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var (pm, _) = await UserAsync(t, prefix + "site", await RoleAsync(t, prefix + "_SITE", SitePermissions));
        var (confirmer, _) = await UserAsync(t, prefix + "pmo", await RoleAsync(t, prefix + "_PMO", "prj.project.view", "prop.property.view", "ops.milestone.view",
            "ops.milestone.confirm"));
        await confirmer.StepUp(TenantScenario.NewPassword);
        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = prefix + "P", projectName = "Dự án mốc " + prefix,
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var t1 = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1", subdivisionName = "Tháp 1",
            subdivisionType = "TOWER" }), Created)).Id;
        var t2 = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T2", subdivisionName = "Tháp 2",
            subdivisionType = "TOWER" }), Created)).Id;
        var type = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var units = new Dictionary<string, long>();
        foreach (var (code, tower, floor) in new[] { ("A-0101", t1, "1"), ("A-0201", t1, "2"), ("A-0301", t1, "3"), ("B-0101", t2, "1"), ("B-0201", t2, "2") })
            units[code] = (await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
                propertyCode = code, floorNo = floor, unitNo = "01", netAreaM2 = 70m }), Created)).Id;
        var record = (await TenantScenario.Ok(pm.Upload("/api/v1/doc/documents", "bb.pdf", DocumentTests.Pdf("BB nghiem thu"),
            new Dictionary<string, string> { ["title"] = "Biên bản nghiệm thu", ["category"] = "EVIDENCE", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        return new Site(t, pm, confirmer, project, t1, t2, units, record);
    }

    private static async Task<ApiUser.Result> ReportAndConfirmAsync(Site s, ApiUser.Result m)
    {
        m = await TenantScenario.Ok(s.Pm.Post($"/api/v1/ops/milestones/{m.Id}/report", new { rowVersion = Rv(m), reachedDate = Today, evidenceDocumentId = s.Record }), Ok);
        return await TenantScenario.Ok(s.Confirmer.Post($"/api/v1/ops/milestones/{m.Id}/confirm", new { rowVersion = Rv(m) }), Ok);
    }

    [SkippableFact]
    public async Task Ld026_confirmed_milestone_moves_only_the_mapped_units_and_is_never_revoked()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await ArrangeSiteAsync("M1");
        var (pm, p) = (s.Pm, s.Project);
        string Url = "/api/v1/ops/milestone-maps";

        // Mapping: validation and permission.
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Confirmer.Post(Url, new { projectId = p, milestoneCode = "XONG_MONG", constructionStatus = "FOUNDATION",
            scopeType = "PROJECT" })).Status);
        Assert.Equal("VALIDATION_ERROR", (await pm.Post(Url, new { projectId = p, milestoneCode = "XONG_MONG", constructionStatus = "HANDOVER_READY",
            scopeType = "PROJECT" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await pm.Post(Url, new { projectId = p, milestoneCode = "XONG_MONG", constructionStatus = "FOUNDATION",
            scopeType = "FLOOR_RANGE", floorFrom = 5, floorTo = 2 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await pm.Post(Url, new { projectId = p, milestoneCode = "XONG_MONG", constructionStatus = "FOUNDATION",
            scopeType = "UNITS", propertyIds = new[] { 99999999L } })).ErrorCode);

        // Tower 1 floors 1–2 → FOUNDATION; unit B-0201 → STRUCTURE (two steps); another code and an inactive mapping must not apply.
        var floors = await TenantScenario.Ok(pm.Post(Url, new { projectId = p, milestoneCode = "xong_mong", constructionStatus = "FOUNDATION",
            scopeType = "FLOOR_RANGE", subdivisionId = s.T1, floorFrom = 1, floorTo = 2 }), Created);
        Assert.Equal(("XONG_MONG", "FLOOR_RANGE"), (floors.Data.GetProperty("milestoneCode").GetString(), floors.Data.GetProperty("scopeType").GetString()));
        var listed = await TenantScenario.Ok(pm.Post(Url, new { projectId = p, milestoneCode = "XONG_MONG", constructionStatus = "STRUCTURE",
            scopeType = "UNITS", propertyIds = new[] { s.Units["B-0201"] } }), Created);
        Assert.Equal(s.Units["B-0201"], listed.Data.GetProperty("propertyIds")[0].GetInt64());
        await TenantScenario.Ok(pm.Post(Url, new { projectId = p, milestoneCode = "XONG_THO", constructionStatus = "FINISHING", scopeType = "PROJECT" }), Created);
        var off = await TenantScenario.Ok(pm.Post(Url, new { projectId = p, milestoneCode = "XONG_MONG", constructionStatus = "FINISHING", scopeType = "PROJECT" }), Created);
        off = await TenantScenario.Ok(pm.Put($"{Url}/{off.Id}", new { isActive = false, rowVersion = Rv(off) }), Ok);
        Assert.False(off.Data.GetProperty("isActive").GetBoolean());
        Assert.Equal(4, (await TenantScenario.Ok(s.Confirmer.Get($"{Url}?projectId={p}"), Ok)).Data.GetArrayLength());

        var m = await TenantScenario.Ok(pm.Post("/api/v1/ops/milestones", new { projectId = p, milestoneCode = "XONG_MONG", milestoneName = "Hoàn thành móng",
            plannedDate = Today }), Created);
        // Nothing moves before confirmation.
        m = await TenantScenario.Ok(pm.Post($"/api/v1/ops/milestones/{m.Id}/report", new { rowVersion = Rv(m), reachedDate = Today, evidenceDocumentId = s.Record }), Ok);
        Assert.Equal("NOT_STARTED", await Construction(pm, s.Units["A-0101"]));
        m = await TenantScenario.Ok(s.Confirmer.Post($"/api/v1/ops/milestones/{m.Id}/confirm", new { rowVersion = Rv(m) }), Ok);
        Assert.Equal(("CONFIRMED", 3), (Status(m), m.Data.GetProperty("unitsUpdated").GetInt32()));

        Assert.Equal("FOUNDATION", await Construction(pm, s.Units["A-0101"]));
        Assert.Equal("FOUNDATION", await Construction(pm, s.Units["A-0201"]));
        Assert.Equal("NOT_STARTED", await Construction(pm, s.Units["A-0301"]));   // floor 3: outside the range
        Assert.Equal("NOT_STARTED", await Construction(pm, s.Units["B-0101"]));   // tower 2, not listed
        Assert.Equal("STRUCTURE", await Construction(pm, s.Units["B-0201"]));     // listed: FOUNDATION then STRUCTURE

        // The status history names the milestone as the source of every step.
        await using (var c = await RuntimeAsync(s.T))
        {
            var history = (await c.QueryAsync<(long PropertyId, string ToStatus)>("""
                SELECT PropertyId, ToStatus FROM prop.PropertyStatusHistory
                WHERE DimensionCode = 'CONSTRUCTION' AND SourceModule = 'ops' AND SourceType = 'ops.Milestone' AND SourceId = @Id ORDER BY Id;
                """, new { m.Id })).ToList();
            Assert.Equal(4, history.Count);
            Assert.Equal(["FOUNDATION", "STRUCTURE"], history.Where(h => h.PropertyId == s.Units["B-0201"]).Select(h => h.ToStatus).ToArray());

            // No revoke in the database either: a confirmed milestone does not change, is not deleted (V124 / V179).
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE ops.Milestone SET Status = 'PLANNED' WHERE Id = @Id;", new { m.Id }));
            Assert.Equal(51190, e.Number);
            var e2 = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("DELETE ops.Milestone WHERE Id = @Id;", new { m.Id }));
            Assert.Equal(229, e2.Number);
            var e3 = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE ops.MilestoneStatusMap SET ScopeType = 'PROJECT' WHERE Id = @Id;",
                new { floors.Id }));
            Assert.Equal(230, e3.Number);   // column permission denied: the scope of a mapping never changes
        }

        // No revoke through the API: no action leads back from CONFIRMED.
        foreach (var action in new[] { "cancel", "send-back", "report", "confirm" })
            Assert.Equal("INVALID_TRANSITION", (await (action is "cancel" ? pm : action is "report" ? pm : s.Confirmer)
                .Post($"/api/v1/ops/milestones/{m.Id}/{action}", new { rowVersion = Rv(m), reason = "Thu hồi mốc", reachedDate = Today, evidenceDocumentId = s.Record })).ErrorCode);
        Assert.Equal("OPS_MILESTONE_LOCKED", (await pm.Put($"/api/v1/ops/milestones/{m.Id}", new { projectId = p, milestoneCode = "XONG_MONG",
            milestoneName = "Sửa sau xác nhận", rowVersion = Rv(m) })).ErrorCode);

        // A correction is a new milestone naming the confirmed one, with a reason; the same code is allowed for it.
        Assert.Equal("VALIDATION_ERROR", (await pm.Post("/api/v1/ops/milestones", new { projectId = p, milestoneCode = "XONG_MONG", milestoneName = "Điều chỉnh",
            correctsMilestoneId = m.Id })).ErrorCode);
        var planned = await TenantScenario.Ok(pm.Post("/api/v1/ops/milestones", new { projectId = p, milestoneCode = "XONG_THO", milestoneName = "Xong thô" }), Created);
        Assert.Equal("OPS_CORRECTION_TARGET", (await pm.Post("/api/v1/ops/milestones", new { projectId = p, milestoneCode = "XONG_THO", milestoneName = "Điều chỉnh",
            correctsMilestoneId = planned.Id, correctionReason = "Sai ngày đạt" })).ErrorCode);
        var fix = await TenantScenario.Ok(pm.Post("/api/v1/ops/milestones", new { projectId = p, milestoneCode = "XONG_MONG", milestoneName = "Hoàn thành móng (điều chỉnh)",
            correctsMilestoneId = m.Id, correctionReason = "Biên bản ghi sai ngày đạt" }), Created);
        Assert.Equal(m.Id, fix.Data.GetProperty("correctsMilestoneId").GetInt64());
        fix = await ReportAndConfirmAsync(s, fix);
        // Confirmed by two people again; dates no installment and moves nothing back (units already at their target).
        Assert.Equal(("CONFIRMED", 0, 0), (Status(fix), fix.Data.GetProperty("installmentsDated").GetInt32(), fix.Data.GetProperty("unitsUpdated").GetInt32()));
        Assert.Equal("CONFIRMED", Status(await TenantScenario.Ok(pm.Get($"/api/v1/ops/milestones/{m.Id}"), Ok)));
        Assert.Equal("STRUCTURE", await Construction(pm, s.Units["B-0201"]));

        await using var sys = await SystemAsync();
        var actions = (await sys.QueryAsync<string>("""
            SELECT DISTINCT a.Action FROM core.AuditLog a JOIN core.Tenant t ON t.Id = a.TenantId
            WHERE t.TenantCode = @Code AND a.EntityName IN ('ops.Milestone', 'ops.MilestoneStatusMap');
            """, new { s.T.Code })).ToHashSet();
        foreach (var a in new[] { "CREATE", "UPDATE", "CONFIRM", "CREATE_CORRECTION" }) Assert.Contains(a, actions);
    }

    [SkippableFact]
    public async Task Ld041_stage_templates_no_reopen_and_second_person_closes_the_stage()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var leadRole = await RoleAsync(t, "PRJ_LEAD", "prj.project.view", "prj.project.create", "prj.lifecycle.manage", "prj.lifecycle.approve",
            "doc.document.view", "doc.document.upload");
        var viewerRole = await RoleAsync(t, "PRJ_VIEW", "prj.project.view");
        var (lead, leadId) = await UserAsync(t, "stagelead", leadRole);
        var (board, boardId) = await UserAsync(t, "stageboard", leadRole);
        var (viewer, _) = await UserAsync(t, "stageviewer", viewerRole);
        // The approvers of PROJECT_STAGE_CLOSE: everyone holding the lead role – the requester among them is excluded by the engine.
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "STAGE_CLOSE", workflowName = "Duyệt đóng giai đoạn",
            documentType = "PROJECT_STAGE_CLOSE", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Người thứ hai", approvalMode = "ANY", approverType = "ROLE", approverRoleId = leadRole } } }), Created);

        // Standard templates per project type: legal stages need a second approval; the industrial park / leasing templates lease instead of selling.
        JsonElement Tpl(ApiUser.Result r, string code) => r.Data.GetProperty("stages").EnumerateArray().Single(x => x.GetProperty("stageCode").GetString() == code);
        var industrial = await TenantScenario.Ok(viewer.Get("/api/v1/prj/stage-templates/INDUSTRIAL"), Ok);
        Assert.False(industrial.Data.GetProperty("customized").GetBoolean());
        Assert.True(Tpl(industrial, "LEASING_LAUNCH").GetProperty("requiresSecondApproval").GetBoolean());
        Assert.True(Tpl(industrial, "PERMITS").GetProperty("requiresSecondApproval").GetBoolean());
        Assert.False(Tpl(industrial, "MARKET_RESEARCH").GetProperty("requiresSecondApproval").GetBoolean());
        Assert.Contains(Tpl(await TenantScenario.Ok(viewer.Get("/api/v1/prj/stage-templates/RESORT"), Ok), "OPERATION").GetProperty("stageName").GetString(), ["Vận hành và quản lý cho thuê"]);
        Assert.Equal("VALIDATION_ERROR", (await viewer.Get("/api/v1/prj/stage-templates/CASTLE")).ErrorCode);

        // Tenant-editable: customise the apartment template and require a second person to close market research too.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post("/api/v1/prj/stage-templates/RESIDENTIAL_APARTMENT/customize")).Status);
        var mine = await TenantScenario.Ok(lead.Post("/api/v1/prj/stage-templates/RESIDENTIAL_APARTMENT/customize"), Ok);
        Assert.True(mine.Data.GetProperty("customized").GetBoolean());
        Assert.Equal("PRJ_TEMPLATE_EXISTS", (await lead.Post("/api/v1/prj/stage-templates/RESIDENTIAL_APARTMENT/customize")).ErrorCode);
        var market = Tpl(mine, "MARKET_RESEARCH");
        await TenantScenario.Ok(lead.Put($"/api/v1/prj/stage-templates/stages/{market.GetProperty("id").GetInt64()}", new { stageName = "Nghiên cứu thị trường",
            requiresSecondApproval = true, rowVersion = Rv(market) }), Ok);

        var p = (await TenantScenario.Ok(lead.Post("/api/v1/prj/projects", new { projectCode = "LD41", projectName = "Dự án LD-041", projectType = "RESIDENTIAL_APARTMENT",
            provinceCode = "79" }), Created)).Id;
        var lc = (await TenantScenario.Ok(lead.Post($"/api/v1/prj/projects/{p}/lifecycle/init"), Created)).Data;
        JsonElement Stage(JsonElement l, string code) => l.GetProperty("stages").EnumerateArray().Single(x => x.GetProperty("stageCode").GetString() == code);
        var stage = Stage(lc, "MARKET_RESEARCH");
        Assert.True(stage.GetProperty("requiresSecondApproval").GetBoolean());
        Assert.True(Stage(lc, "INVESTMENT_POLICY").GetProperty("requiresSecondApproval").GetBoolean());
        Assert.False(Stage(lc, "LAND_SOURCING").GetProperty("requiresSecondApproval").GetBoolean());
        var sid = stage.GetProperty("id").GetInt64();
        var tUrl = $"/api/v1/prj/projects/{p}/lifecycle/stages/{sid}/transition";

        // A stage that needs a second person is not skipped.
        Assert.Equal("PRJ_STAGE_SECOND_APPROVAL", (await lead.Post(tUrl, new { action = "SKIP", reason = "Không cần", rowVersion = Rv(stage) })).ErrorCode);
        var started = await TenantScenario.Ok(lead.Post(tUrl, new { action = "START", rowVersion = Rv(stage) }), Ok);
        foreach (var c in started.Data.GetProperty("checks").EnumerateArray())
            await TenantScenario.Ok(lead.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{sid}/checks/{c.GetProperty("id").GetInt64()}/status",
                new { status = "NOT_APPLICABLE", note = "Dùng nghiên cứu của dự án mẹ", rowVersion = Rv(c) }), Ok);
        var now = Stage((await TenantScenario.Ok(lead.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "MARKET_RESEARCH");

        // COMPLETE by the lead only requests the close.
        var pending = await TenantScenario.Ok(lead.Post(tUrl, new { action = "COMPLETE", rowVersion = Rv(now) }), Ok);
        Assert.Equal(("PENDING_APPROVAL", leadId), (Status(pending), pending.Data.GetProperty("closeRequestedBy").GetInt64()));
        Assert.Equal("PRJ_STAGE_LOCKED", (await lead.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{sid}/checks/{pending.Data.GetProperty("checks")[0].GetProperty("id").GetInt64()}/status",
            new { status = "PENDING", rowVersion = Rv(pending.Data.GetProperty("checks")[0]) })).ErrorCode);

        // The same person cannot close it: no approval task is given to the requester although they hold prj.lifecycle.approve…
        async Task<long?> TaskOf(ApiUser u) => (await TenantScenario.Ok(u.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray()
            .Where(x => x.GetProperty("documentType").GetString() == "PROJECT_STAGE_CLOSE" && x.GetProperty("documentId").GetInt64() == sid)
            .Select(x => (long?)x.GetProperty("taskId").GetInt64()).FirstOrDefault();
        Assert.Null(await TaskOf(lead));
        // …and the database refuses a close completed by the requester (CHECK of V002–V004).
        await using (var c = await RuntimeAsync(t))
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("""
                UPDATE prj.ProjectStage SET Status = 'COMPLETED', ActualEnd = '2027-01-01', CompletedBy = CloseRequestedBy, CompletedAt = SYSUTCDATETIME() WHERE Id = @sid;
                """, new { sid }));
            Assert.Equal(547, e.Number);
        }
        // A second person approves in the approval inbox: COMPLETED, completed by the approver.
        var task = await TaskOf(board) ?? throw new InvalidOperationException("no approval task for the second person");
        await TenantScenario.Ok(board.Post($"/api/v1/wf/tasks/{task}/act", new { action = "APPROVE", comment = "Đồng ý đóng giai đoạn" }), Ok);
        var closed = Stage((await TenantScenario.Ok(lead.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "MARKET_RESEARCH");
        Assert.Equal(("COMPLETED", boardId, leadId), (closed.GetProperty("status").GetString(), closed.GetProperty("completedBy").GetInt64(),
            closed.GetProperty("closeRequestedBy").GetInt64()));

        // A closed stage is never reopened (API and V179 trigger); the correction is an adjustment stage linked to it.
        Assert.Equal("PRJ_STAGE_CLOSED", (await lead.Post(tUrl, new { action = "REOPEN", reason = "Bổ sung số liệu", rowVersion = Rv(closed) })).ErrorCode);
        Assert.Equal("PRJ_STAGE_CLOSED", (await lead.Post(tUrl, new { action = "START", rowVersion = Rv(closed) })).ErrorCode);
        await using (var c = await RuntimeAsync(t))
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE prj.ProjectStage SET Status = 'IN_PROGRESS', ActualEnd = NULL WHERE Id = @sid;",
                new { sid }));
            Assert.Equal(51662, e.Number);
        }
        Assert.Equal("VALIDATION_ERROR", (await lead.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{sid}/adjustment", new { reason = "x" })).ErrorCode);
        var adj = await TenantScenario.Ok(lead.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{sid}/adjustment", new { reason = "Bổ sung khảo sát giá thuê" }), Created);
        Assert.Equal(("MARKET_RESEARCH_DC1", sid, true, "NOT_STARTED"), (adj.Data.GetProperty("stageCode").GetString(), adj.Data.GetProperty("adjustsStageId").GetInt64(),
            adj.Data.GetProperty("requiresSecondApproval").GetBoolean(), Status(adj)));
        Assert.Equal(started.Data.GetProperty("checks").GetArrayLength(), adj.Data.GetProperty("checks").GetArrayLength());
        Assert.All(adj.Data.GetProperty("checks").EnumerateArray(), c => Assert.Equal("PENDING", c.GetProperty("status").GetString()));
        Assert.Equal("INVALID_TRANSITION", (await lead.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{adj.Id}/adjustment", new { reason = "Điều chỉnh lần nữa" })).ErrorCode);

        // A stage without the flag still closes directly; the template change did not touch stages already created.
        var sourcing = Stage((await TenantScenario.Ok(lead.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "LAND_SOURCING");
        var sUrl = $"/api/v1/prj/projects/{p}/lifecycle/stages/{sourcing.GetProperty("id").GetInt64()}/transition";
        var skipped = await TenantScenario.Ok(lead.Post(sUrl, new { action = "SKIP", reason = "Đất nhận từ công ty mẹ", rowVersion = Rv(sourcing) }), Ok);
        Assert.Equal("SKIPPED", Status(skipped));
        Assert.Equal("PRJ_STAGE_CLOSED", (await lead.Post(sUrl, new { action = "START", rowVersion = Rv(skipped) })).ErrorCode);

        // Rejection sends a requested close back to IN_PROGRESS.
        var policy = Stage((await TenantScenario.Ok(lead.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "INVESTMENT_POLICY");
        var pUrl = $"/api/v1/prj/projects/{p}/lifecycle/stages/{policy.GetProperty("id").GetInt64()}/transition";
        policy = (await TenantScenario.Ok(lead.Post(pUrl, new { action = "START", rowVersion = Rv(policy) }), Ok)).Data;
        var pc = policy.GetProperty("checks")[0];
        await TenantScenario.Ok(lead.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{policy.GetProperty("id").GetInt64()}/checks/{pc.GetProperty("id").GetInt64()}/status",
            new { status = "NOT_APPLICABLE", note = "Không thuộc diện", rowVersion = Rv(pc) }), Ok);
        policy = Stage((await TenantScenario.Ok(lead.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "INVESTMENT_POLICY");
        await TenantScenario.Ok(lead.Post(pUrl, new { action = "COMPLETE", rowVersion = Rv(policy) }), Ok);
        var task2 = await TaskOf2(board, policy.GetProperty("id").GetInt64()) ?? throw new InvalidOperationException("no task");
        await TenantScenario.Ok(board.Post($"/api/v1/wf/tasks/{task2}/act", new { action = "REJECT", comment = "Thiếu văn bản chấp thuận" }), Ok);
        var back = Stage((await TenantScenario.Ok(lead.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "INVESTMENT_POLICY");
        Assert.Equal("IN_PROGRESS", back.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, back.GetProperty("closeRequestedBy").ValueKind);
    }

    private static async Task<long?> TaskOf2(ApiUser u, long stageId) =>
        (await TenantScenario.Ok(u.Get("/api/v1/wf/tasks?box=inbox"), HttpStatusCode.OK)).Data.GetProperty("items").EnumerateArray()
            .Where(x => x.GetProperty("documentType").GetString() == "PROJECT_STAGE_CLOSE" && x.GetProperty("documentId").GetInt64() == stageId)
            .Select(x => (long?)x.GetProperty("taskId").GetInt64()).FirstOrDefault();

    [SkippableFact]
    public async Task Ld026_ld041_new_tables_are_tenant_isolated()
    {
        Skip.IfNot(db.Available, Skip_);
        var a = await ArrangeSiteAsync("I1");
        var map = await TenantScenario.Ok(a.Pm.Post("/api/v1/ops/milestone-maps", new { projectId = a.Project, milestoneCode = "XONG_MONG",
            constructionStatus = "FOUNDATION", scopeType = "UNITS", propertyIds = new[] { a.Units["A-0101"] } }), Created);
        var leadA = await RoleAsync(a.T, "TPL_A", "prj.project.view", "prj.lifecycle.manage");
        var (tplA, _) = await UserAsync(a.T, "tpla", leadA);
        await TenantScenario.Ok(tplA.Post("/api/v1/prj/stage-templates/RESORT/customize"), Ok);

        var b = await ArrangeSiteAsync("I2");
        // Tenant B sees none of A's mappings or project, cannot change them, and still has the standard RESORT template.
        Assert.Equal(HttpStatusCode.NotFound, (await b.Pm.Get($"/api/v1/ops/milestone-maps?projectId={a.Project}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Pm.Put($"/api/v1/ops/milestone-maps/{map.Id}", new { isActive = false, rowVersion = Rv(map) })).Status);
        Assert.Equal("VALIDATION_ERROR", (await b.Pm.Post("/api/v1/ops/milestone-maps", new { projectId = b.Project, milestoneCode = "XONG_MONG",
            constructionStatus = "FOUNDATION", scopeType = "UNITS", propertyIds = new[] { a.Units["A-0101"] } })).ErrorCode);
        Assert.False((await TenantScenario.Ok(b.Pm.Get("/api/v1/prj/stage-templates/RESORT"), Ok)).Data.GetProperty("customized").GetBoolean());
        await using (var c = await RuntimeAsync(b.T))
        {
            Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ops.MilestoneStatusMap;"));
            Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ops.MilestoneStatusMapUnit;"));
            Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.StageTemplate;"));
        }
        await using (var c = await RuntimeAsync(a.T))
        {
            Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ops.MilestoneStatusMap;"));
            Assert.True(await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.StageTemplate;") > 0);
        }
        // A milestone of tenant B with the same code moves none of A's units.
        var m = await TenantScenario.Ok(b.Pm.Post("/api/v1/ops/milestones", new { projectId = b.Project, milestoneCode = "XONG_MONG", milestoneName = "Móng" }), Created);
        m = await ReportAndConfirmAsync(b, m);
        Assert.Equal(0, m.Data.GetProperty("unitsUpdated").GetInt32());
        Assert.Equal("NOT_STARTED", await Construction(a.Pm, a.Units["A-0101"]));
    }

    private async Task<SqlConnection> SystemAsync()
    {
        var c = new SqlConnection(db.SystemConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return c;
    }

    /// <summary>A runtime-login connection in the tenant / legal entity context, as the API opens it.</summary>
    private async Task<SqlConnection> RuntimeAsync(TenantScenario t)
    {
        long tenantId;
        await using (var s = await SystemAsync())
            tenantId = await s.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
        var c = new SqlConnection(db.RuntimeConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"""
            EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;
            """, new { tenantId, le = t.LegalEntityId.ToString() });
        return c;
    }
}
