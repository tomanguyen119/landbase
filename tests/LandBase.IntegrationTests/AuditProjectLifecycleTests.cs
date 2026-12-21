using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// Audit A02 (ADR-113) – project lifecycle: stages with a gate checklist (template, server-enforced transitions, evidence / not-applicable rules,
/// locking, no reopen (LD-041: adjustment stage), read-only once the project is closed, database defences of V166); a completed / cancelled phase does not change
/// status again; land records block deleting their project; an approved investment case is linked to the project it led to.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AuditProjectLifecycleTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static string Rv(JsonElement e) => e.GetProperty("rowVersion").GetString()!;
    private static string Status(ApiUser.Result r) => r.Data.GetProperty("status").GetString()!;

    private static object ProjectBody(string code) => new
    {
        projectCode = code, projectName = "Dự án " + code, projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79", address = "TP.HCM", landAreaM2 = 12000m,
    };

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

    private static async Task<long> UploadAsync(ApiUser u, string title) =>
        (await TenantScenario.Ok(u.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
            new Dictionary<string, string> { ["title"] = title, ["category"] = "LEGAL", ["confidentiality"] = "INTERNAL" }), Created)).Id;

    private static JsonElement Stage(JsonElement lifecycle, string code) =>
        lifecycle.GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("stageCode").GetString() == code);

    private static JsonElement Check(JsonElement stage, string code) =>
        stage.GetProperty("checks").EnumerateArray().Single(c => c.GetProperty("checkCode").GetString() == code);

    [SkippableFact]
    public async Task Audit_lifecycle_stages_gate_checklist_and_transitions_are_enforced()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var pmRole = await RoleAsync(t, "PRJ_LIFECYCLE", "prj.project.view", "prj.project.create", "prj.project.update", "prj.project.status.change",
            "prj.structure.manage", "prj.lifecycle.manage", "doc.document.view", "doc.document.upload");
        var viewerRole = await RoleAsync(t, "PRJ_VIEWER", "prj.project.view");
        var (pm, pmId) = await UserAsync(t, "lifecyclepm", pmRole);
        var (viewer, _) = await UserAsync(t, "lifecycleviewer", viewerRole);

        var project = await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", ProjectBody("LC1")), Created);
        var p = project.Id;
        var empty = (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data;
        Assert.Equal(0, empty.GetProperty("totalStages").GetInt32());

        // Template: only with prj.lifecycle.manage, only once.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post($"/api/v1/prj/projects/{p}/lifecycle/init")).Status);
        var lc = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{p}/lifecycle/init"), Created)).Data;
        Assert.Equal(17, lc.GetProperty("totalStages").GetInt32());
        Assert.Equal("MARKET_RESEARCH", lc.GetProperty("stages")[0].GetProperty("stageCode").GetString());
        Assert.Equal("CLOSURE", lc.GetProperty("stages")[16].GetProperty("stageCode").GetString());
        Assert.Equal("PRJ_LIFECYCLE_EXISTS", (await pm.Post($"/api/v1/prj/projects/{p}/lifecycle/init")).ErrorCode);
        Assert.Equal(17, (await TenantScenario.Ok(viewer.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data.GetProperty("totalStages").GetInt32());

        var market = Stage(lc, "MARKET_RESEARCH");
        var mId = market.GetProperty("id").GetInt64();
        string Transition(string action) => $"/api/v1/prj/projects/{p}/lifecycle/stages/{mId}/transition";
        // Not started → cannot complete; start sets the actual start date.
        Assert.Equal("INVALID_TRANSITION", (await pm.Post(Transition("COMPLETE"), new { action = "COMPLETE", rowVersion = Rv(market) })).ErrorCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post(Transition("START"), new { action = "START", rowVersion = Rv(market) })).Status);
        var started = await TenantScenario.Ok(pm.Post(Transition("START"), new { action = "START", rowVersion = Rv(market) }), Ok);
        Assert.Equal("IN_PROGRESS", Status(started));
        Assert.NotEqual(JsonValueKind.Null, started.Data.GetProperty("actualStart").ValueKind);
        Assert.Equal("CONCURRENCY_CONFLICT", (await pm.Post(Transition("SKIP"), new { action = "SKIP", reason = "x", rowVersion = Rv(market) })).ErrorCode);

        // Gate: required checks pending → COMPLETE refused.
        var gate = await pm.Post(Transition("COMPLETE"), new { action = "COMPLETE", rowVersion = Rv(started) });
        Assert.Equal("PRJ_STAGE_GATE_OPEN", gate.ErrorCode);
        Assert.Equal(2, started.Data.GetProperty("openRequiredChecks").GetInt32());

        string CheckUrl(JsonElement c) => $"/api/v1/prj/projects/{p}/lifecycle/stages/{mId}/checks/{c.GetProperty("id").GetInt64()}/status";
        var report = Check(started.Data, "MARKET_REPORT");
        Assert.True(report.GetProperty("requiresEvidence").GetBoolean());
        Assert.Equal("PRJ_CHECK_EVIDENCE_REQUIRED", (await pm.Post(CheckUrl(report), new { status = "DONE", rowVersion = Rv(report) })).ErrorCode);
        var doc = await UploadAsync(pm, "Market report 2027");
        var done = await TenantScenario.Ok(pm.Post(CheckUrl(report), new { status = "DONE", evidenceDocumentId = doc, rowVersion = Rv(report) }), Ok);
        Assert.Equal(("DONE", pmId, doc), (Status(done), done.Data.GetProperty("doneBy").GetInt64(), done.Data.GetProperty("evidenceDocumentId").GetInt64()));
        Assert.Equal("PRJ_DOCUMENT_INVALID", (await pm.Post(CheckUrl(report), new { status = "PENDING", evidenceDocumentId = 99999999, rowVersion = Rv(done) })).ErrorCode);
        var positioning = Check(started.Data, "PRODUCT_POSITIONING");
        Assert.Equal("VALIDATION_ERROR", (await pm.Post(CheckUrl(positioning), new { status = "NOT_APPLICABLE", rowVersion = Rv(positioning) })).ErrorCode);
        await TenantScenario.Ok(pm.Post(CheckUrl(positioning), new { status = "NOT_APPLICABLE", note = "Sản phẩm đã định vị ở dự án mẹ", rowVersion = Rv(positioning) }), Ok);

        var stageNow = Stage((await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "MARKET_RESEARCH");
        var completed = await TenantScenario.Ok(pm.Post(Transition("COMPLETE"), new { action = "COMPLETE", rowVersion = Rv(stageNow) }), Ok);
        Assert.Equal(("COMPLETED", pmId), (Status(completed), completed.Data.GetProperty("completedBy").GetInt64()));
        var cur = (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data;
        Assert.Equal(1, cur.GetProperty("completedStages").GetInt32());

        // A completed stage locks its checks and is never reopened (LD-041): a correction is a linked adjustment stage.
        var doneCheck = Check(completed.Data, "MARKET_REPORT");
        Assert.Equal("PRJ_STAGE_LOCKED", (await pm.Post(CheckUrl(doneCheck), new { status = "PENDING", rowVersion = Rv(doneCheck) })).ErrorCode);
        Assert.Equal("PRJ_STAGE_CLOSED", (await pm.Post(Transition("REOPEN"), new { action = "REOPEN", reason = "Bổ sung khảo sát giá thuê", rowVersion = Rv(completed) })).ErrorCode);
        var reopened = await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{mId}/adjustment", new { reason = "Bổ sung khảo sát giá thuê" }), Created);
        Assert.Equal(("NOT_STARTED", mId), (Status(reopened), reopened.Data.GetProperty("adjustsStageId").GetInt64()));
        Assert.Equal("COMPLETED", Stage((await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data, "MARKET_RESEARCH")
            .GetProperty("status").GetString());

        // Skip needs a reason (e.g. a brokerage-style project with no land sourcing of its own).
        var sourcing = Stage(cur, "LAND_SOURCING");
        var sUrl = $"/api/v1/prj/projects/{p}/lifecycle/stages/{sourcing.GetProperty("id").GetInt64()}/transition";
        Assert.Equal("VALIDATION_ERROR", (await pm.Post(sUrl, new { action = "SKIP", rowVersion = Rv(sourcing) })).ErrorCode);
        var skipped = await TenantScenario.Ok(pm.Post(sUrl, new { action = "SKIP", reason = "Đất nhận từ công ty mẹ", rowVersion = Rv(sourcing) }), Ok);
        Assert.Equal("SKIPPED", Status(skipped));
        Assert.Equal("VALIDATION_ERROR", (await pm.Post(sUrl, new { action = "JUMP", rowVersion = Rv(skipped) })).ErrorCode);

        // Configurable: a custom stage with an optional check completes while that check is pending; codes are unique per project.
        var custom = await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{p}/lifecycle/stages", new { stageCode = "bank_financing", stageName = "Thu xếp vốn vay",
            plannedStart = "2027-03-01", plannedEnd = "2027-06-30", ownerUserId = pmId }), Created);
        Assert.Equal("BANK_FINANCING", custom.Data.GetProperty("stageCode").GetString());
        Assert.Equal("PRJ_CODE_DUPLICATE", (await pm.Post($"/api/v1/prj/projects/{p}/lifecycle/stages", new { stageCode = "BANK_FINANCING", stageName = "x" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await pm.Post($"/api/v1/prj/projects/{p}/lifecycle/stages", new { stageCode = "X1", stageName = "x",
            plannedStart = "2027-06-01", plannedEnd = "2027-01-01" })).ErrorCode);
        var opt = await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{p}/lifecycle/stages/{custom.Id}/checks",
            new { checkCode = "TERM_SHEET", checkName = "Thư chào tín dụng", isRequired = false }), Created);
        Assert.False(opt.Data.GetProperty("isRequired").GetBoolean());
        var cUrl = $"/api/v1/prj/projects/{p}/lifecycle/stages/{custom.Id}/transition";
        var cs = await TenantScenario.Ok(pm.Post(cUrl, new { action = "START", rowVersion = Rv(custom) }), Ok);
        cs = await TenantScenario.Ok(pm.Post(cUrl, new { action = "COMPLETE", rowVersion = Rv(cs) }), Ok);
        Assert.Equal("COMPLETED", Status(cs));

        // Database defence (V166): the runtime login cannot complete a stage with a required check pending, nor touch checks of a completed stage.
        var policy = Stage(cur, "LAND_DUE_DILIGENCE");   // a stage without second approval (LD-041 CHECK would answer first)
        await using (var c = await RuntimeAsync(t))
        {
            await c.ExecuteAsync("UPDATE prj.ProjectStage SET Status = 'IN_PROGRESS', ActualStart = '2027-01-01' WHERE Id = @Id;", new { Id = policy.GetProperty("id").GetInt64() });
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("""
                UPDATE prj.ProjectStage SET Status = 'COMPLETED', ActualEnd = '2027-02-01', CompletedBy = @pmId, CompletedAt = SYSUTCDATETIME() WHERE Id = @Id;
                """, new { pmId, Id = policy.GetProperty("id").GetInt64() }));
            Assert.Equal(51660, e.Number);
            var e2 = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE prj.ProjectStageCheck SET Note = N'x' WHERE StageId = @Id;", new { Id = custom.Id }));
            Assert.Equal(51661, e2.Number);
            var e3 = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("DELETE prj.ProjectStage WHERE Id = @Id;", new { Id = custom.Id }));
            Assert.Equal(229, e3.Number);   // permission denied
        }

        // Closed project: the lifecycle stays readable, every change is refused.
        var prj = (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p}"), Ok)).Data;
        await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{p}/status", new { status = "CANCELLED", reason = "Dừng dự án", rowVersion = Rv(prj) }), Ok);
        Assert.Equal("PRJ_PROJECT_CLOSED", (await pm.Post($"/api/v1/prj/projects/{p}/lifecycle/stages", new { stageCode = "LATE", stageName = "Muộn" })).ErrorCode);
        Assert.Equal("PRJ_PROJECT_CLOSED", (await pm.Post(Transition("SKIP"), new { action = "SKIP", reason = "Dừng dự án", rowVersion = Rv(reopened) })).ErrorCode);
        Assert.Equal("CANCELLED", (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p}/lifecycle"), Ok)).Data.GetProperty("projectStatus").GetString());

        // Audit trail of the stages and checks.
        await using var sys = await SystemAsync();
        var actions = (await sys.QueryAsync<string>("""
            SELECT DISTINCT a.Action FROM core.AuditLog a JOIN core.Tenant t ON t.Id = a.TenantId
            WHERE t.TenantCode = @Code AND a.EntityName IN ('prj.ProjectStage', 'prj.ProjectStageCheck', 'prj.Project');
            """, new { t.Code })).ToHashSet();
        foreach (var a in new[] { "LIFECYCLE_INIT", "START", "COMPLETE", "ADJUST", "SKIP", "CHECK_DONE", "CHECK_NOT_APPLICABLE", "CREATE" })
            Assert.Contains(a, actions);
    }

    [SkippableFact]
    public async Task Audit_project_status_follows_the_standard_machine_or_the_tenant_rule()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var role = await RoleAsync(t, "PRJ_STATUS", "prj.project.view", "prj.project.create", "prj.project.status.change");
        var (pm, _) = await UserAsync(t, "statuspm", role);
        var p = await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", ProjectBody("ST1")), Created);
        async Task<ApiUser.Result> Move(string status) =>
            await pm.Post($"/api/v1/prj/projects/{p.Id}/status", new { status, reason = "Theo tiến độ", rowVersion = Rv((await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p.Id}"), Ok)).Data) });
        string[] Targets(ApiUser.Result r) => r.Data.EnumerateArray().Select(x => x.GetString()!).ToArray();

        Assert.Equal(["PRE_DEVELOPMENT", "SUSPENDED", "CANCELLED"], Targets(await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p.Id}/status-targets"), Ok)));
        // Standard machine: no jump from planning to selling or completed.
        Assert.Equal("PRJ_STATUS_TRANSITION_NOT_ALLOWED", (await Move("SELLING")).ErrorCode);
        Assert.Equal("PRJ_STATUS_TRANSITION_NOT_ALLOWED", (await Move("COMPLETED")).ErrorCode);
        foreach (var s in new[] { "PRE_DEVELOPMENT", "UNDER_CONSTRUCTION", "SELLING", "HANDING_OVER" }) await TenantScenario.Ok(Move(s), Ok);
        // A project handing over is not cancelled; it completes or goes back to selling / suspended.
        Assert.Equal("PRJ_STATUS_TRANSITION_NOT_ALLOWED", (await Move("CANCELLED")).ErrorCode);
        await TenantScenario.Ok(Move("SUSPENDED"), Ok);
        await TenantScenario.Ok(Move("HANDING_OVER"), Ok);
        await TenantScenario.Ok(Move("COMPLETED"), Ok);
        Assert.Empty((await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p.Id}/status-targets"), Ok)).Data.EnumerateArray());
        Assert.Equal("INVALID_TRANSITION", (await Move("SELLING")).ErrorCode);

        // A tenant with another practice configures its own machine (approved rule, four-eyes); terminal statuses stay terminal.
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_PRJ", workflowName = "Duyệt quy tắc dự án", documentType = "BUSINESS_RULE",
            variant = "PROPERTY", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Ban điều hành", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).ToString("yyyy-MM-dd");
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRJ_STATUS_TRANSITIONS", scopeLegalEntityId = t.LegalEntityId,
            value = new { transitions = new Dictionary<string, string[]> { ["PLANNING"] = ["SELLING", "CANCELLED"], ["SELLING"] = ["COMPLETED"], ["COMPLETED"] = ["SELLING"] } },
            legalReference = "Quy trình nội bộ (test)", effectiveFrom = today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
        p = await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", ProjectBody("ST2")), Created);
        Assert.Equal(["SELLING", "CANCELLED"], Targets(await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{p.Id}/status-targets"), Ok)));
        Assert.Equal("PRJ_STATUS_TRANSITION_NOT_ALLOWED", (await Move("PRE_DEVELOPMENT")).ErrorCode);
        await TenantScenario.Ok(Move("SELLING"), Ok);
        await TenantScenario.Ok(Move("COMPLETED"), Ok);
        Assert.Equal("INVALID_TRANSITION", (await Move("SELLING")).ErrorCode);   // COMPLETED → SELLING in the rule is ignored
    }

    [SkippableFact]
    public async Task Audit_completed_or_cancelled_phase_does_not_change_status_again()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var role = await RoleAsync(t, "PRJ_STRUCT", "prj.project.view", "prj.project.create", "prj.structure.manage");
        var (pm, _) = await UserAsync(t, "phasepm", role);
        var p = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", ProjectBody("PH1")), Created)).Id;
        var ph = await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{p}/phases", new { phaseCode = "GD1", phaseName = "Giai đoạn 1" }), Created);
        string Url() => $"/api/v1/prj/projects/{p}/phases/{ph.Id}";
        ph = await TenantScenario.Ok(pm.Put(Url(), new { phaseCode = "GD1", phaseName = "Giai đoạn 1", status = "ACTIVE", rowVersion = Rv(ph) }), Ok);
        ph = await TenantScenario.Ok(pm.Put(Url(), new { phaseCode = "GD1", phaseName = "Giai đoạn 1", status = "COMPLETED", rowVersion = Rv(ph) }), Ok);
        Assert.Equal("INVALID_TRANSITION", (await pm.Put(Url(), new { phaseCode = "GD1", phaseName = "Giai đoạn 1", status = "PLANNED", rowVersion = Rv(ph) })).ErrorCode);
        // Same status: descriptive edits still allowed.
        ph = await TenantScenario.Ok(pm.Put(Url(), new { phaseCode = "GD1", phaseName = "Giai đoạn 1 – đã xong", status = "COMPLETED", rowVersion = Rv(ph) }), Ok);
        Assert.Equal("Giai đoạn 1 – đã xong", ph.Data.GetProperty("phaseName").GetString());
    }

    [SkippableFact]
    public async Task Audit_land_records_block_project_deletion_and_approved_case_links_to_project()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var analystRole = await RoleAsync(t, "LAND_DEV", "prj.project.view", "prj.project.create", "prj.project.update", "doc.document.view", "doc.document.upload",
            "land.parcel.view", "land.parcel.manage", "ivm.case.view", "ivm.case.manage");
        var boardRole = await RoleAsync(t, "INVEST_BOARD", "ivm.case.view", "ivm.case.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "IVMCASE", workflowName = "Duyệt phương án đầu tư", documentType = "INVESTMENT_CASE",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Hội đồng đầu tư", approvalMode = "ANY", approverType = "ROLE", approverRoleId = boardRole } } }), Created);
        var (dev, _) = await UserAsync(t, "landdev", analystRole);
        var (board, _) = await UserAsync(t, "investboard", boardRole);

        var project = await TenantScenario.Ok(dev.Post("/api/v1/prj/projects", ProjectBody("LDEL")), Created);
        var p = project.Id;
        var parcelBody = new { parcelCode = "TD-A1", parcelName = "Khu đất A1", projectId = (long?)p, province = "Hà Nội", areaM2 = 5_000m, landUsePurpose = "ODT",
            rowVersion = (string?)null };
        var parcel = await TenantScenario.Ok(dev.Post("/api/v1/land/parcels", parcelBody), Created);
        // Regression: a duplicate parcel code answers 409 with its error code (the code and message were swapped).
        var dup = await dev.Post("/api/v1/land/parcels", parcelBody);
        Assert.Equal((HttpStatusCode.Conflict, "LAND_PARCEL_EXISTS"), (dup.Status, dup.ErrorCode));

        string DeleteUrl(JsonElement prj) => $"/api/v1/prj/projects/{p}?rowVersion={Uri.EscapeDataString(Rv(prj))}";
        Assert.Equal("PRJ_HAS_PARCELS", (await dev.Delete(DeleteUrl(project.Data))).ErrorCode);
        parcel = await TenantScenario.Ok(dev.Put($"/api/v1/land/parcels/{parcel.Id}", parcelBody with { projectId = null, rowVersion = Rv(parcel) }), Ok);

        // A case approved before its project is linked to it afterwards – once, only when approved.
        var feasibility = await UploadAsync(dev, "Feasibility A1");
        var caseBody = new { title = "Phương án khu A1", projectId = (long?)null, totalInvestment = 500_000_000_000m, expectedRevenue = 700_000_000_000m,
            expectedProfit = 120_000_000_000m, feasibilityDocumentId = (long?)feasibility, parcelIds = new[] { parcel.Id }, rowVersion = (string?)null };
        var c = await TenantScenario.Ok(dev.Post("/api/v1/ivm/cases", caseBody), Created);
        Assert.Equal("INVALID_TRANSITION", (await dev.Post($"/api/v1/ivm/cases/{c.Id}/link-project", new { projectId = p, rowVersion = Rv(c) })).ErrorCode);
        c = await TenantScenario.Ok(dev.Post($"/api/v1/ivm/cases/{c.Id}/submit", new { rowVersion = Rv(c) }), Ok);
        var inbox = await TenantScenario.Ok(board.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("documentType").GetString() == "INVESTMENT_CASE" && x.GetProperty("documentId").GetInt64() == c.Id);
        await TenantScenario.Ok(board.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action = "APPROVE", comment = "Thông qua" }), Ok);
        c = await TenantScenario.Ok(dev.Get($"/api/v1/ivm/cases/{c.Id}"), Ok);
        Assert.Equal("APPROVED", Status(c));
        Assert.Equal(HttpStatusCode.Forbidden, (await board.Post($"/api/v1/ivm/cases/{c.Id}/link-project", new { projectId = p, rowVersion = Rv(c) })).Status);
        Assert.Equal("IVM_PROJECT_INVALID", (await dev.Post($"/api/v1/ivm/cases/{c.Id}/link-project", new { projectId = 99999999, rowVersion = Rv(c) })).ErrorCode);
        var linked = await TenantScenario.Ok(dev.Post($"/api/v1/ivm/cases/{c.Id}/link-project", new { projectId = p, rowVersion = Rv(c) }), Ok);
        Assert.Equal((p, "APPROVED", 500_000_000_000m), (linked.Data.GetProperty("projectId").GetInt64(), Status(linked), linked.Data.GetProperty("totalInvestment").GetDecimal()));
        Assert.Equal("IVM_CASE_PROJECT_LINKED", (await dev.Post($"/api/v1/ivm/cases/{c.Id}/link-project", new { projectId = p, rowVersion = Rv(linked) })).ErrorCode);
        var ofProject = (await TenantScenario.Ok(dev.Get($"/api/v1/ivm/cases?projectId={p}"), Ok)).Data;
        Assert.Equal(c.Id, ofProject.EnumerateArray().Single().GetProperty("id").GetInt64());
        Assert.Empty((await TenantScenario.Ok(dev.Get("/api/v1/ivm/cases?projectId=99999999"), Ok)).Data.EnumerateArray());

        // The approved figures stay frozen in the database even through the link exception of the V166 trigger.
        await using (var conn = await RuntimeAsync(t))
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync("UPDATE ivm.InvestmentCase SET TotalInvestment = 1 WHERE Id = @Id;", new { Id = c.Id }));
            Assert.Equal(51201, e.Number);
        }

        // The project the approved case points to is not deleted.
        var prjNow = (await TenantScenario.Ok(dev.Get($"/api/v1/prj/projects/{p}"), Ok)).Data;
        Assert.Equal("PRJ_HAS_INVESTMENT_CASES", (await dev.Delete(DeleteUrl(prjNow))).ErrorCode);
        // A project without land records is still deleted as before.
        var other = await TenantScenario.Ok(dev.Post("/api/v1/prj/projects", ProjectBody("LDEL2")), Created);
        await TenantScenario.Ok(dev.Delete($"/api/v1/prj/projects/{other.Id}?rowVersion={Uri.EscapeDataString(Rv(other))}"), Ok);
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
