using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>Approval engine end-to-end through HTTP (06 §3.4, 03 §4, 05 §9): chains, delegation, return, withdrawal and SoD.</summary>
[Collection(SqlCollection.Name)]
public sealed class WorkflowTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private static object Rounding(string mode = "AWAY_FROM_ZERO") => new { currency = "VND", decimals = 0, mode, level = "LINE" };

    /// <summary>Creates a user and gives them a role; a critical role is approved by the second administrator.</summary>
    private static async Task<long> UserWithRoleAsync(TenantScenario t, string name, long roleId, object? scope = null)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = scope ?? new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        return id;
    }

    private static async Task<long> DraftAsync(TenantScenario t, ApiUser maker, string effectiveFrom = "2027-01-01") =>
        (await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId = t.LegalEntityId,
            value = Rounding(), effectiveFrom }), Created)).Id;

    private static async Task<List<JsonElement>> InboxAsync(ApiUser u) =>
        (await TenantScenario.Ok(u.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray().ToList();

    private static async Task<string> VersionStatusAsync(ApiUser u, long id) =>
        (await TenantScenario.Ok(u.Get($"/api/v1/core/rules/versions/{id}"), Ok)).Data.GetProperty("status").GetString()!;

    [SkippableFact]
    public async Task Critical_role_assignments_wait_for_a_second_administrator()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var x = await TenantScenario.CreateUser(t.Admin, "candidate", t.LegalEntityId);
        var scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var a = await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{x}/role-assignments", new { roleId = t.ApproverRoleId, scope }), Created);
        Assert.Equal("PENDING_APPROVAL", a.Data.GetProperty("status").GetString());

        var candidate = await t.SignInAsync(Api, "candidate");
        Assert.DoesNotContain("core.rule.approve", (await candidate.Get("/api/v1/auth/me")).Data.GetProperty("permissions").EnumerateArray()
            .Select(p => p.GetString()));                                         // a pending assignment grants nothing
        Assert.Empty(await InboxAsync(t.Admin));                                  // the assigner never approves
        var task = Assert.Single(await InboxAsync(t.Admin2));
        var taskId = task.GetProperty("taskId").GetInt64();
        var foreign = await t.Admin.Post($"/api/v1/wf/tasks/{taskId}/act", new { action = "APPROVE" });
        Assert.Equal((HttpStatusCode.NotFound, "NOT_FOUND"), (foreign.Status, foreign.ErrorCode)); // someone else's task does not exist
        Assert.Equal("VALIDATION_ERROR", (await t.Admin2.Post($"/api/v1/wf/tasks/{taskId}/act", new { action = "REJECT" })).ErrorCode);
        Assert.Equal("INVALID_TRANSITION", (await t.Admin2.Post($"/api/v1/wf/tasks/{taskId}/act", new { action = "RETURN", comment = "?" })).ErrorCode);
        await TenantScenario.Ok(t.Admin2.Post($"/api/v1/wf/tasks/{taskId}/act", new { action = "REJECT", comment = "Chưa có quyết định bổ nhiệm" }), Ok);
        Assert.Equal("WF_TASK_CLOSED", (await t.Admin2.Post($"/api/v1/wf/tasks/{taskId}/act", new { action = "APPROVE" })).ErrorCode);
        var list = (await t.Admin.Get($"/api/v1/core/users/{x}/role-assignments")).Data.EnumerateArray().ToList();
        Assert.Equal("REJECTED", Assert.Single(list).GetProperty("status").GetString());

        // A pending assignment that is revoked disappears from the approver's inbox.
        var again = await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{x}/role-assignments", new { roleId = t.ApproverRoleId, scope }), Created);
        Assert.Single(await InboxAsync(t.Admin2));
        await TenantScenario.Ok(t.Admin.Delete($"/api/v1/core/users/{x}/role-assignments/{again.Id}"), Ok);
        Assert.Empty(await InboxAsync(t.Admin2));

        // Approved: effective on the next request, and the approval is on record.
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{x}/role-assignments", new { roleId = t.ApproverRoleId, scope }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        Assert.Contains("core.rule.approve", (await candidate.Get("/api/v1/auth/me")).Data.GetProperty("permissions").EnumerateArray()
            .Select(p => p.GetString()));

        // The second administrator cannot be the approver of their own role: nobody else is entitled, so nothing is created.
        var admin2Id = (await t.Admin2.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        var self = await t.Admin.Post($"/api/v1/core/users/{admin2Id}/role-assignments", new { roleId = t.ApproverRoleId, scope });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "WF_NO_APPROVER"), (self.Status, self.ErrorCode));
        Assert.Empty((await t.Admin.Get($"/api/v1/core/users/{admin2Id}/role-assignments")).Data.EnumerateArray());
    }

    [SkippableFact]
    public async Task Two_level_chain_with_delegation_four_eyes_and_full_history()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var cfoId = await UserWithRoleAsync(t, "cfo", t.ApproverRoleId);
        var deputyId = await UserWithRoleAsync(t, "deputy", t.ApproverRoleId);
        await UserWithRoleAsync(t, "outsider", t.MakerRoleId);

        // A more specific definition (this legal entity) wins over the scenario's tenant-wide one.
        var def = await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC_LE1", workflowName = "Quy tắc kế toán LE1",
            documentType = "BUSINESS_RULE", variant = "ACCOUNTING", legalEntityId = t.LegalEntityId, priority = 0, steps = new object[]
            {
                new { stepNo = 1, stepName = "Kế toán trưởng", approvalMode = "ANY", approverType = "USER", approverUserId = t.ApproverId, slaHours = 24 },
                new { stepNo = 2, stepName = "Giám đốc tài chính", approvalMode = "ANY", approverType = "USER", approverUserId = cfoId },
            } }), Created);

        var approver = await t.SignInAsync(Api, "approver");
        var cfo = await t.SignInAsync(Api, "cfo");
        var deputy = await t.SignInAsync(Api, "deputy");
        var maker = await t.SignInAsync(Api, "maker");
        foreach (var u in new[] { approver, cfo, deputy }) await u.StepUp(TenantScenario.NewPassword);

        // Absence: the approver delegates to the deputy (who holds the permission) – new tasks go to the deputy.
        await TenantScenario.Ok(approver.Post("/api/v1/wf/delegations", new { toUserId = deputyId, documentType = "BUSINESS_RULE",
            startDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), endDate = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd"), reason = "Nghỉ phép" }), Created);
        Assert.Equal("WF_DELEGATION_OVERLAP", (await approver.Post("/api/v1/wf/delegations", new { toUserId = cfoId,
            startDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), endDate = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd") })).ErrorCode);
        var mine = await approver.Get("/api/v1/wf/delegations");
        Assert.True(mine.Status == System.Net.HttpStatusCode.OK, mine.ToString());
        Assert.Contains(mine.Data.EnumerateArray(), d => d.GetProperty("toUserId").GetInt64() == deputyId && d.GetProperty("toName").GetString() is { Length: > 0 });
        // The CFO delegates to the maker, who cannot approve rules: ignored, the CFO keeps the task.
        await TenantScenario.Ok(cfo.Post("/api/v1/wf/delegations", new { toUserId = t.MakerId,
            startDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), endDate = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd") }), Created);

        var id = await DraftAsync(t, maker);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id}/submit"), Ok);
        Assert.Empty(await InboxAsync(approver));
        var step1 = Assert.Single(await InboxAsync(deputy));
        Assert.Equal(t.ApproverId, step1.GetProperty("delegatedFromUserId").GetInt64());
        Assert.NotEqual(JsonValueKind.Null, step1.GetProperty("dueAt").ValueKind);
        Assert.Equal("CONFLICT", (await deputy.Post($"/api/v1/wf/tasks/{step1.GetProperty("taskId").GetInt64()}/act",
            new { action = "APPROVE", rowVersion = "AAAAAAAAAAA=" })).ErrorCode);

        // Rule shortcut acts on the caller's task; first level done, still pending.
        var r1 = await TenantScenario.Ok(deputy.Post($"/api/v1/core/rules/versions/{id}/approve", new { comment = "OK cấp 1" }), Ok);
        Assert.Equal("PENDING_APPROVAL", r1.Data.GetProperty("status").GetString());
        Assert.Equal("WF_NO_PENDING_TASK", (await deputy.Post($"/api/v1/core/rules/versions/{id}/approve")).ErrorCode);

        // Second level: the CFO hands the task over to the (returned) approver, who has not approved a level of this request yet.
        var step2 = Assert.Single(await InboxAsync(cfo));
        Assert.Equal(2, step2.GetProperty("stepNo").GetInt32());
        Assert.Equal("VALIDATION_ERROR", (await cfo.Post($"/api/v1/wf/tasks/{step2.GetProperty("taskId").GetInt64()}/act",
            new { action = "DELEGATE", delegateToUserId = deputyId })).ErrorCode);          // four eyes: the deputy already approved
        await TenantScenario.Ok(cfo.Post($"/api/v1/wf/tasks/{step2.GetProperty("taskId").GetInt64()}/act",
            new { action = "DELEGATE", delegateToUserId = t.ApproverId, comment = "Đi công tác" }), Ok);
        Assert.Empty(await InboxAsync(cfo));
        var r2 = await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{id}/approve"), Ok);
        Assert.Equal("APPROVED", r2.Data.GetProperty("status").GetString());
        Assert.Equal(t.ApproverId, (await maker.Get($"/api/v1/core/rules/versions/{id}")).Data.GetProperty("approvedBy").GetInt64());

        var instance = (await TenantScenario.Ok(maker.Get($"/api/v1/wf/documents/BUSINESS_RULE/{id}"), Ok)).Data;
        Assert.Equal(def.Id, instance.GetProperty("definitionId").GetInt64());
        Assert.Equal("APPROVED", instance.GetProperty("status").GetString());
        Assert.Equal(["SUBMIT", "APPROVE", "DELEGATE", "APPROVE", "COMPLETE"],
            instance.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString()));
        Assert.Equal(["APPROVED", "DELEGATED", "APPROVED"], instance.GetProperty("tasks").EnumerateArray().Select(x => x.GetProperty("status").GetString()));
        Assert.Equal(2, (await TenantScenario.Ok(deputy.Get("/api/v1/wf/tasks?box=done"), Ok)).Data.GetProperty("total").GetInt64()
                        + (await TenantScenario.Ok(cfo.Get("/api/v1/wf/tasks?box=done"), Ok)).Data.GetProperty("total").GetInt64());

        // Someone who took no part and has no wf.instance.view sees nothing.
        var outsider = await t.SignInAsync(Api, "outsider");
        Assert.Equal(JsonValueKind.Null, (await outsider.Get($"/api/v1/wf/documents/BUSINESS_RULE/{id}")).Data.ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Get($"/api/v1/wf/instances/{instance.GetProperty("id").GetInt64()}")).Status);

        // The maker was told; notifications are private to their recipient.
        var notes = (await TenantScenario.Ok(maker.Get("/api/v1/me/notifications?unreadOnly=true"), Ok)).Data;
        Assert.Contains(notes.GetProperty("items").EnumerateArray(), n => n.GetProperty("title").GetString()!.StartsWith("Đã phê duyệt"));
        var noteId = notes.GetProperty("items")[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Post($"/api/v1/me/notifications/{noteId}/read")).Status);
        await TenantScenario.Ok(maker.Post("/api/v1/me/notifications/read-all"), Ok);
        Assert.Equal(0, (await maker.Get("/api/v1/me/notifications")).Data.GetProperty("unread").GetInt32());

        // ADR-068: a stuck task (the deputy is away) is moved by an administrator to another approver – reason required,
        // never to themselves, never to the submitter, and only to someone who holds the approve permission.
        var id2 = await DraftAsync(t, maker);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id2}/submit"), Ok);
        var stuck = Assert.Single(await InboxAsync(deputy)).GetProperty("taskId").GetInt64();
        Assert.Equal(HttpStatusCode.Forbidden, (await maker.Post($"/api/v1/wf/tasks/{stuck}/reassign", new { toUserId = t.ApproverId, reason = "x" })).Status);
        await t.Admin.StepUp(TenantScenario.NewPassword);
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Admin.Post($"/api/v1/wf/tasks/{stuck}/reassign", new { toUserId = t.ApproverId })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Admin.Post($"/api/v1/wf/tasks/{stuck}/reassign", new { toUserId = t.MakerId, reason = "x" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Admin.Post($"/api/v1/wf/tasks/{stuck}/reassign", new { toUserId = t.ApproverId + 100000, reason = "x" })).Status);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/wf/tasks/{stuck}/reassign", new { toUserId = t.ApproverId, reason = "Người duyệt nghỉ đột xuất" }), Ok);
        Assert.Empty(await InboxAsync(deputy));
        Assert.Single(await InboxAsync(approver));
        Assert.Equal("WF_TASK_CLOSED", (await t.Admin.Post($"/api/v1/wf/tasks/{stuck}/reassign", new { toUserId = cfoId, reason = "x" })).ErrorCode);
        var inst2 = (await TenantScenario.Ok(maker.Get($"/api/v1/wf/documents/BUSINESS_RULE/{id2}"), Ok)).Data;
        Assert.Contains(inst2.GetProperty("history").EnumerateArray(), h => h.GetProperty("action").GetString() == "REASSIGN");
    }

    [SkippableFact]
    public async Task Return_withdraw_missing_definition_and_revoked_approvers()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);

        // Return for revision: back to draft with the reason; the maker resubmits.
        var id = await DraftAsync(t, maker);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id}/submit"), Ok);
        var task = Assert.Single(await InboxAsync(approver)).GetProperty("taskId").GetInt64();
        await TenantScenario.Ok(approver.Post($"/api/v1/wf/tasks/{task}/act", new { action = "RETURN", comment = "Thiếu căn cứ pháp lý" }), Ok);
        Assert.Equal("DRAFT", await VersionStatusAsync(maker, id));
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id}/submit"), Ok);

        // Withdrawal by the submitter only.
        var instanceId = Assert.Single(await InboxAsync(approver)).GetProperty("instanceId").GetInt64();
        Assert.Equal(HttpStatusCode.Forbidden, (await approver.Post($"/api/v1/wf/instances/{instanceId}/cancel")).Status);
        await TenantScenario.Ok(maker.Post($"/api/v1/wf/instances/{instanceId}/cancel", new { comment = "Sửa lại giá trị" }), Ok);
        Assert.Equal("DRAFT", await VersionStatusAsync(maker, id));
        Assert.Empty(await InboxAsync(approver));
        Assert.Equal("INVALID_TRANSITION", (await maker.Post($"/api/v1/wf/instances/{instanceId}/cancel")).ErrorCode);

        // An approver whose role is revoked while the task is pending can no longer decide.
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id}/submit"), Ok);
        task = Assert.Single(await InboxAsync(approver)).GetProperty("taskId").GetInt64();
        var aid = (await t.Admin.Get($"/api/v1/core/users/{t.ApproverId}/role-assignments")).Data[0].GetProperty("id").GetInt64();
        await TenantScenario.Ok(t.Admin.Delete($"/api/v1/core/users/{t.ApproverId}/role-assignments/{aid}"), Ok);
        Assert.Equal("FORBIDDEN", (await approver.Post($"/api/v1/wf/tasks/{task}/act", new { action = "APPROVE" })).ErrorCode);
        Assert.Equal("PENDING_APPROVAL", await VersionStatusAsync(maker, id));

        // No definition ⇒ no submission (no default approver); the version stays a draft.
        var stuck = (await TenantScenario.Ok(maker.Get($"/api/v1/wf/documents/BUSINESS_RULE/{id}"), Ok)).Data.GetProperty("id").GetInt64();
        await TenantScenario.Ok(maker.Post($"/api/v1/wf/instances/{stuck}/cancel"), Ok); // the maker withdraws the stuck request
        var defs = (await t.Admin.Get("/api/v1/wf/definitions?documentType=BUSINESS_RULE")).Data.EnumerateArray().ToList();
        foreach (var d in defs) await TenantScenario.Ok(t.Admin.Post($"/api/v1/wf/definitions/{d.GetProperty("id").GetInt64()}/deactivate"), Ok);
        var none = await maker.Post($"/api/v1/core/rules/versions/{id}/submit");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "WF_NOT_CONFIGURED"), (none.Status, none.ErrorCode));
        Assert.Equal("DRAFT", await VersionStatusAsync(maker, id));
    }

    [SkippableFact]
    public async Task Definitions_cannot_route_approvals_to_people_without_the_permission()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        object Def(string approverType, long? roleId = null, long? userId = null, string documentType = "BUSINESS_RULE", string? variant = "ACCOUNTING") =>
            new { workflowCode = "X_" + approverType, workflowName = "x", documentType, variant, priority = 1,
                  steps = new[] { new { stepNo = 1, stepName = "s", approvalMode = "ANY", approverType, approverRoleId = roleId, approverUserId = userId } } };

        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/wf/definitions", Def("ROLE", roleId: t.MakerRoleId))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/wf/definitions", Def("USER", userId: t.MakerId))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/wf/definitions", Def("TENANT_ADMIN"))).ErrorCode); // admins are not rule approvers
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/wf/definitions", Def("ROLE", roleId: t.ApproverRoleId, variant: "WEATHER"))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/wf/definitions", Def("ROLE", roleId: t.ApproverRoleId, documentType: "NOPE"))).ErrorCode);
        var maker = await t.SignInAsync(Api, "maker");
        Assert.Equal("FORBIDDEN", (await maker.Post("/api/v1/wf/definitions", Def("ROLE", roleId: t.ApproverRoleId))).ErrorCode);

        // Saving again creates version 2 and retires version 1.
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", Def("ROLE", roleId: t.ApproverRoleId)), Created);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", Def("ROLE", roleId: t.ApproverRoleId)), Created);
        var all = (await t.Admin.Get("/api/v1/wf/definitions?documentType=BUSINESS_RULE&includeInactive=true")).Data.EnumerateArray()
            .Where(d => d.GetProperty("workflowCode").GetString() == "X_ROLE").ToList();
        Assert.Equal([(2, true), (1, false)], all.Select(d => (d.GetProperty("versionNo").GetInt32(), d.GetProperty("isActive").GetBoolean())));

        // Two equally specific definitions with the same priority are ambiguous: refused rather than picked arbitrarily.
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC_BIS", workflowName = "dup",
            documentType = "BUSINESS_RULE", variant = "ACCOUNTING", priority = 1,
            steps = new[] { new { stepNo = 1, stepName = "s", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var id = await DraftAsync(t, maker);
        Assert.Equal("WF_DEFINITION_AMBIGUOUS", (await maker.Post($"/api/v1/core/rules/versions/{id}/submit")).ErrorCode);

        var types = (await maker.Get("/api/v1/wf/document-types")).Data.EnumerateArray().ToList();
        Assert.All(types, x => Assert.EndsWith(".approve", x.GetProperty("approvePermission").GetString()));
    }

    [SkippableFact]
    public async Task Self_approval_is_off_by_default_and_never_possible_for_rights_administration_or_security()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        object Def(string code, string documentType, string? variant, bool? allowSelfApproval) => allowSelfApproval is { } allow
            ? new { workflowCode = code, workflowName = code, documentType, variant, priority = 1, allowSelfApproval = allow,
                    steps = new[] { new { stepNo = 1, stepName = "s", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }
            : new { workflowCode = code, workflowName = code, documentType, variant, priority = 1,
                    steps = new[] { new { stepNo = 1, stepName = "s", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } };

        // ADR-129: the document types API says where the option exists.
        var types = (await TenantScenario.Ok(t.Admin.Get("/api/v1/wf/document-types"), Ok)).Data.EnumerateArray()
            .ToDictionary(x => x.GetProperty("code").GetString()!, x => x.GetProperty("selfApprovalPossible").GetBoolean());
        Assert.False(types["ROLE_ASSIGNMENT"]);
        Assert.False(types["AI_DATA_POLICY"]);
        Assert.False(types["BUSINESS_RULE"]);
        Assert.True(types["PRICE_LIST"]);
        Assert.True(types["PAYMENT_REQUEST"]);

        // Refused for rights / administration / security, whatever else the definition says.
        foreach (var (type, variant) in new[] { ("ROLE_ASSIGNMENT", (string?)null), ("BUSINESS_RULE", "ACCOUNTING") })
        {
            var r = await t.Admin.Post("/api/v1/wf/definitions", Def("SELF_" + type, type, variant, true));
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "WF_SELF_APPROVAL_NOT_ALLOWED_FOR_TYPE"), (r.Status, r.ErrorCode));
        }

        // Omitted = false (additive contract); the flag is part of the audited definition.
        var plain = await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", Def("RULE_PLAIN", "BUSINESS_RULE", "TAX", null)), Created);
        var listed = (await TenantScenario.Ok(t.Admin.Get("/api/v1/wf/definitions"), Ok)).Data.EnumerateArray().ToList();
        Assert.All(listed, d => Assert.False(d.GetProperty("allowSelfApproval").GetBoolean()));
        var tenantId = (await t.Admin.Get("/api/v1/auth/me")).Data.GetProperty("tenantId").GetInt64();
        var after = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.QuerySingleAsync<string>(
            "SELECT AfterJson FROM core.AuditLog WHERE EntityName = 'wf.WorkflowDefinition' AND EntityId = @Id AND Action = 'CREATE'", new { plain.Id }));
        Assert.Contains("\"allowSelfApproval\":false", after.Replace(" ", ""));

        // Default behaviour unchanged: the maker of a rule version never receives its task.
        var maker = await t.SignInAsync(Api, "maker");
        var id = await DraftAsync(t, maker);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{id}/submit"), Ok);
        Assert.Empty(await InboxAsync(maker));
    }

    [SkippableFact]
    public async Task Approval_history_and_saved_definitions_are_protected_in_the_database()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        await using var conn = new SqlConnection(db.RuntimeConnectionString);
        await conn.OpenAsync();
        var tenantId = (await t.Admin.Get("/api/v1/auth/me")).Data.GetProperty("tenantId").GetInt64();
        await conn.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId, @read_only = 1", new { tenantId });
        Assert.True(await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowHistory") > 0);
        await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync("UPDATE wf.WorkflowHistory SET Comment = N'x'"));
        await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync("DELETE FROM wf.WorkflowHistory"));
        await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync("UPDATE wf.WorkflowStep SET ApproverType = 'USER'"));
        var ex = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync("UPDATE wf.WorkflowDefinition SET Priority = Priority + 1"));
        Assert.Equal(51010, ex.Number);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM wf.WorkflowInstance i WHERE i.TenantId <> @tenantId", new { tenantId })); // RLS
    }
}
