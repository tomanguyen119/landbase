using System.Net;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// M02 HR slice 1 (ADR-074): departments of a legal entity (tree, head, no cycle), positions, employee profiles (department, position, direct
/// manager, no cycle) and the workflow approver types DEPARTMENT_HEAD / DIRECT_MANAGER resolved from the submitter's profile, with every engine
/// invariant kept (approve permission on the legal entity, submitter excluded, nobody qualifies ⇒ WF_NO_APPROVER).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class HrTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static object RoundingValue => new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" };

    private static async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private static async Task AssignAsync(TenantScenario t, long userId, long roleId)
    {
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{userId}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
    }

    private async Task<(ApiUser User, long Id)> UserAsync(TenantScenario t, string name, params long[] roleIds)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        foreach (var r in roleIds) await AssignAsync(t, id, r);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return (u, id);
    }

    private static Task DefineAsync(TenantScenario t, string approverType) =>
        TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC", workflowName = "Duyệt quy tắc kế toán",
            documentType = "BUSINESS_RULE", variant = "ACCOUNTING", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Theo tổ chức", approvalMode = "ANY", approverType } } }), Created);

    private static async Task<ApiUser.Result> SubmitRuleAsync(TenantScenario t, ApiUser submitter)
    {
        var v = await TenantScenario.Ok(submitter.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId = t.LegalEntityId,
            value = RoundingValue, legalReference = "Quyết định nội bộ (test)", effectiveFrom = "2027-01-01" }), Created);
        var r = await submitter.Post($"/api/v1/core/rules/versions/{v.Id}/submit");
        return r.Status == Ok ? v : r;
    }

    private static async Task<List<(long TaskId, long DocumentId)>> InboxAsync(ApiUser u) =>
        (await TenantScenario.Ok(u.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray()
            .Where(x => x.GetProperty("documentType").GetString() == "BUSINESS_RULE")
            .Select(x => (x.GetProperty("taskId").GetInt64(), x.GetProperty("documentId").GetInt64())).ToList();

    private static async Task RejectAsync(ApiUser approver, long documentId)
    {
        var task = (await InboxAsync(approver)).Single(x => x.DocumentId == documentId);
        await TenantScenario.Ok(approver.Post($"/api/v1/wf/tasks/{task.TaskId}/act", new { action = "REJECT", comment = "Kiểm thử định tuyến" }), Ok);
    }

    [SkippableFact]
    public async Task Org_chart_departments_positions_and_employee_profiles_refuse_cycles_and_are_audited()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var (hr, _) = await UserAsync(t, "hrmanager", await RoleAsync(t, "HR_ORG", "hr.org.view", "hr.org.manage"));
        var (viewer, viewerId) = await UserAsync(t, "hrviewer", await RoleAsync(t, "HR_VIEW", "hr.org.view"));

        // Departments: tree within the legal entity, code unique, cycles refused, permission checked.
        Assert.Equal("FORBIDDEN", (await viewer.Post("/api/v1/hr/departments", new { departmentCode = "BGD", departmentName = "Ban giám đốc" })).ErrorCode);
        var root = await TenantScenario.Ok(hr.Post("/api/v1/hr/departments", new { departmentCode = "bgd", departmentName = "Ban giám đốc",
            headUserId = t.ApproverId }), Created);
        Assert.Equal(("BGD", "approver"), (root.Data.GetProperty("departmentCode").GetString(), root.Data.GetProperty("headName").GetString()));
        var kt = await TenantScenario.Ok(hr.Post("/api/v1/hr/departments", new { departmentCode = "KT", departmentName = "Phòng kế toán",
            parentDepartmentId = root.Id, headUserId = t.ApproverId }), Created);
        var team = await TenantScenario.Ok(hr.Post("/api/v1/hr/departments", new { departmentCode = "KT-TH", departmentName = "Tổ tổng hợp",
            parentDepartmentId = kt.Id }), Created);
        Assert.Equal(HttpStatusCode.Conflict, (await hr.Post("/api/v1/hr/departments", new { departmentCode = "KT", departmentName = "Trùng" })).Status);
        Assert.Equal("HR_DEPARTMENT_PARENT_INVALID", (await hr.Post("/api/v1/hr/departments", new { departmentCode = "X1", departmentName = "Không cha",
            parentDepartmentId = 999999 })).ErrorCode);
        Assert.Equal("HR_DEPARTMENT_CYCLE", (await hr.Put($"/api/v1/hr/departments/{root.Id}", new { departmentName = "Ban giám đốc",
            parentDepartmentId = team.Id, headUserId = t.ApproverId, rowVersion = Rv(root) })).ErrorCode);
        Assert.Equal("HR_DEPARTMENT_CYCLE", (await hr.Put($"/api/v1/hr/departments/{kt.Id}", new { departmentName = "Phòng kế toán",
            parentDepartmentId = kt.Id, rowVersion = Rv(kt) })).ErrorCode);
        Assert.Equal("HR_USER_INVALID", (await hr.Post("/api/v1/hr/departments", new { departmentCode = "X2", departmentName = "Trưởng lạ",
            headUserId = 999999 })).ErrorCode);
        team = await TenantScenario.Ok(hr.Put($"/api/v1/hr/departments/{team.Id}", new { departmentName = "Tổ tổng hợp – kế toán",
            parentDepartmentId = root.Id, rowVersion = Rv(team) }), Ok);
        Assert.Equal(root.Id, team.Data.GetProperty("parentDepartmentId").GetInt64());
        Assert.Equal(3, (await TenantScenario.Ok(viewer.Get("/api/v1/hr/departments"), Ok)).Data.GetArrayLength());

        // Positions catalogue.
        var pos = await TenantScenario.Ok(hr.Post("/api/v1/hr/positions", new { positionCode = "KTV", positionName = "Kế toán viên" }), Created);
        Assert.Equal(HttpStatusCode.Conflict, (await hr.Post("/api/v1/hr/positions", new { positionCode = "KTV", positionName = "Trùng" })).Status);

        // Employee profiles: one per internal user, department + position + manager; manager cycles refused.
        var mgrId = await TenantScenario.CreateUser(t.Admin, "ktt", t.LegalEntityId);
        var maker = await TenantScenario.Ok(hr.Post("/api/v1/hr/employees", new { userId = t.MakerId, employeeCode = "NV001", departmentId = kt.Id,
            positionId = pos.Id, managerUserId = mgrId, startDate = "2026-01-05" }), Created);
        Assert.Equal(("maker", "ktt", "Kế toán viên", "ACTIVE"), (maker.Data.GetProperty("fullName").GetString(), maker.Data.GetProperty("managerName").GetString(),
            maker.Data.GetProperty("positionName").GetString(), maker.Data.GetProperty("status").GetString()));
        Assert.Equal("HR_EMPLOYEE_EXISTS", (await hr.Post("/api/v1/hr/employees", new { userId = t.MakerId, employeeCode = "NV009", departmentId = kt.Id,
            startDate = "2026-01-05" })).ErrorCode);
        Assert.Equal("HR_MANAGER_CYCLE", (await hr.Post("/api/v1/hr/employees", new { userId = mgrId, employeeCode = "NV002", departmentId = kt.Id,
            managerUserId = mgrId, startDate = "2026-01-05" })).ErrorCode);
        Assert.Equal("HR_MANAGER_CYCLE", (await hr.Post("/api/v1/hr/employees", new { userId = mgrId, employeeCode = "NV002", departmentId = kt.Id,
            managerUserId = t.MakerId, startDate = "2026-01-05" })).ErrorCode); // maker → ktt → maker
        var mgr = await TenantScenario.Ok(hr.Post("/api/v1/hr/employees", new { userId = mgrId, employeeCode = "NV002", departmentId = kt.Id,
            managerUserId = t.ApproverId, startDate = "2026-01-05" }), Created);
        // approver → maker would close approver → maker → ktt → approver.
        Assert.Equal("HR_MANAGER_CYCLE", (await hr.Post("/api/v1/hr/employees", new { userId = t.ApproverId, employeeCode = "NV003", departmentId = root.Id,
            managerUserId = t.MakerId, startDate = "2026-01-05" })).ErrorCode);
        var list = await TenantScenario.Ok(viewer.Get($"/api/v1/hr/employees?departmentId={kt.Id}"), Ok);
        Assert.Equal(2, list.Data.GetProperty("total").GetInt64());
        Assert.Equal("FORBIDDEN", (await viewer.Put($"/api/v1/hr/employees/{mgr.Id}", new { employeeCode = "NV002", departmentId = kt.Id,
            startDate = "2026-01-05", rowVersion = Rv(mgr) })).ErrorCode);

        // A department with active employees cannot be deactivated; an employee who left needs the leaving date.
        Assert.Equal("HR_DEPARTMENT_IN_USE", (await hr.Put($"/api/v1/hr/departments/{kt.Id}", new { departmentName = "Phòng kế toán",
            parentDepartmentId = root.Id, headUserId = t.ApproverId, isActive = false, rowVersion = Rv(kt) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await hr.Put($"/api/v1/hr/employees/{mgr.Id}", new { employeeCode = "NV002", departmentId = kt.Id,
            startDate = "2026-01-05", status = "LEFT", rowVersion = Rv(mgr) })).ErrorCode);
        mgr = await TenantScenario.Ok(hr.Put($"/api/v1/hr/employees/{mgr.Id}", new { employeeCode = "NV002", departmentId = team.Id, positionId = pos.Id,
            managerUserId = viewerId, startDate = "2026-01-05", status = "LEFT", leftDate = "2026-06-30", rowVersion = Rv(mgr) }), Ok);
        Assert.Equal(("LEFT", "hrviewer", team.Id), (mgr.Data.GetProperty("status").GetString(), mgr.Data.GetProperty("managerName").GetString(),
            mgr.Data.GetProperty("departmentId").GetInt64()));

        // Another tenant does not see this org chart.
        var other = await TenantScenario.CreateAsync(db, Api);
        var (stranger, _) = await UserAsync(other, "hrmanager", await RoleAsync(other, "HR_ORG", "hr.org.view", "hr.org.manage"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/hr/departments/{kt.Id}")).Status);
        Assert.Equal(0, (await TenantScenario.Ok(stranger.Get("/api/v1/hr/departments"), Ok)).Data.GetArrayLength());

        await using var conn = new SqlConnection(db.SystemConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var audited = (await conn.QueryAsync<string>(
            "SELECT EntityName + ':' + Action FROM core.AuditLog WHERE EntityName LIKE 'hr.%' AND EntityId IN @ids ORDER BY Id",
            new { ids = new[] { team.Id, mgr.Id } })).ToList();
        Assert.Contains("hr.Department:UPDATE", audited);
        Assert.Contains("hr.EmployeeProfile:UPDATE", audited);
    }

    [SkippableFact]
    public async Task Workflow_routes_to_the_direct_manager_or_department_head_only_when_they_may_approve_and_are_not_the_submitter()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var (hr, _) = await UserAsync(t, "hrmanager", await RoleAsync(t, "HR_ORG", "hr.org.view", "hr.org.manage"));
        var (viewer, viewerId) = await UserAsync(t, "hrviewer", await RoleAsync(t, "HR_VIEW", "hr.org.view")); // no core.rule.approve
        // ktt: approves rules (direct manager of the maker) and, later, also prepares them (head of their own department).
        var (ktt, kttId) = await UserAsync(t, "ktt", t.ApproverRoleId);
        await ktt.StepUp(TenantScenario.NewPassword);
        var head = await t.SignInAsync(Api, "approver");
        head.LegalEntityHeader = t.LegalEntityId.ToString();
        await head.StepUp(TenantScenario.NewPassword);
        var maker = await t.SignInAsync(Api, "maker");
        maker.LegalEntityHeader = t.LegalEntityId.ToString();

        // The definition editor accepts the two org-chart types and nothing unknown.
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC", workflowName = "x",
            documentType = "BUSINESS_RULE", variant = "ACCOUNTING", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "x", approvalMode = "ANY", approverType = "SUPERVISOR" } } })).ErrorCode);

        var kt = await TenantScenario.Ok(hr.Post("/api/v1/hr/departments", new { departmentCode = "KT", departmentName = "Phòng kế toán",
            headUserId = t.ApproverId }), Created);
        var emp = await TenantScenario.Ok(hr.Post("/api/v1/hr/employees", new { userId = t.MakerId, employeeCode = "NV001", departmentId = kt.Id,
            managerUserId = kttId, startDate = "2026-01-05" }), Created);

        // DIRECT_MANAGER → ktt only.
        await DefineAsync(t, "DIRECT_MANAGER");
        var v1 = await SubmitRuleAsync(t, maker);
        Assert.True(v1.Status == Created, v1.ToString());
        Assert.Contains(v1.Id, (await InboxAsync(ktt)).Select(x => x.DocumentId));
        Assert.DoesNotContain(v1.Id, (await InboxAsync(head)).Select(x => x.DocumentId));
        await RejectAsync(ktt, v1.Id);

        // DEPARTMENT_HEAD → the head of the maker's department only.
        await DefineAsync(t, "DEPARTMENT_HEAD");
        var v2 = await SubmitRuleAsync(t, maker);
        Assert.True(v2.Status == Created, v2.ToString());
        Assert.Contains(v2.Id, (await InboxAsync(head)).Select(x => x.DocumentId));
        Assert.DoesNotContain(v2.Id, (await InboxAsync(ktt)).Select(x => x.DocumentId));
        await RejectAsync(head, v2.Id);

        // A manager without core.rule.approve on the legal entity is not an approver: WF_NO_APPROVER, nothing is submitted.
        emp = await TenantScenario.Ok(hr.Put($"/api/v1/hr/employees/{emp.Id}", new { employeeCode = "NV001", departmentId = kt.Id, managerUserId = viewerId,
            startDate = "2026-01-05", rowVersion = Rv(emp) }), Ok);
        await DefineAsync(t, "DIRECT_MANAGER");
        Assert.Equal("WF_NO_APPROVER", (await SubmitRuleAsync(t, maker)).ErrorCode);
        Assert.Empty(await InboxAsync(viewer));

        // A submitter who heads their own department is excluded (never approves their own request): WF_NO_APPROVER.
        await AssignAsync(t, kttId, t.MakerRoleId);
        var ban = await TenantScenario.Ok(hr.Post("/api/v1/hr/departments", new { departmentCode = "TC", departmentName = "Phòng tài chính",
            headUserId = kttId }), Created);
        await TenantScenario.Ok(hr.Post("/api/v1/hr/employees", new { userId = kttId, employeeCode = "NV002", departmentId = ban.Id,
            startDate = "2026-01-05" }), Created);
        await DefineAsync(t, "DEPARTMENT_HEAD");
        // New sign-in so the added role is in the token.
        var kttFresh = new ApiUser(Api.CreateClient());
        await kttFresh.Login(t.Code, "ktt", TenantScenario.NewPassword);
        kttFresh.LegalEntityHeader = t.LegalEntityId.ToString();
        Assert.Equal("WF_NO_APPROVER", (await SubmitRuleAsync(t, kttFresh)).ErrorCode);
        // …while the maker of the department with a qualified head is still routed to that head.
        Assert.True((await SubmitRuleAsync(t, maker)).Status == Created);
        Assert.Single(await InboxAsync(head));
    }
}
