using System.Net;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-122 (decision LD-014): a legal hold on a unit or one of its transactions. Placing it needs a second person's approval (workflow LGL_HOLD –
/// the drafter / submitter never gets the task) and only then does it block; while ACTIVE it refuses swap, refund, handover and re-release with
/// LEGAL_HOLD_ACTIVE (contract / appendix signing is exercised on the signed-contract chain, ContractTests); lifting is four-eyes too and the
/// hold keeps applying until the lift is approved; another tenant never sees it; the database refuses a hold activated without approval.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class LegalHoldTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static DateOnly TodayVn => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    private sealed record Setup(TenantScenario T, long TenantId, ApiUser Pc, ApiUser Head, ApiUser Director, ApiUser Ops, long Project, long UnitA,
        long UnitB, long Tx, long Plan, long Customer);

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static string Status(ApiUser.Result r) => r.Data.GetProperty("status").GetString()!;

    private static async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserWithRoleAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        await u.StepUp(TenantScenario.NewPassword);
        return u;
    }

    private static async Task<long> UserIdAsync(ApiUser u) => (await u.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();

    private static async Task<List<JsonElement>> HoldTasksAsync(ApiUser u, long holdId) =>
        (await TenantScenario.Ok(u.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray()
            .Where(x => x.GetProperty("documentType").GetString() == "LGL_HOLD" && x.GetProperty("documentId").GetInt64() == holdId).ToList();

    private static async Task<ApiUser.Result> ActAsync(ApiUser approver, long holdId, string action, string? comment = null)
    {
        var task = Assert.Single(await HoldTasksAsync(approver, holdId));
        return await approver.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action, comment });
    }

    private async Task<Setup> SetupAsync(string prefix)
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var pcRole = await RoleAsync(t, "LEGAL_PC", "prj.project.view", "prj.project.create", "prop.property.view", "lgl.document.view", "lgl.hold.manage");
        var headRole = await RoleAsync(t, "LEGAL_HEAD", "prj.project.view", "prop.property.view", "lgl.document.view", "lgl.hold.manage", "lgl.hold.approve");
        var opsRole = await RoleAsync(t, "OPS", "prj.project.view", "prop.property.view", "prop.status.change", "prop.property.rerelease",
            "sal.transaction.view", "sal.swap.create", "hdo.plan.view", "hdo.plan.manage", "fin.refund.request", "fin.payment.view");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "LGLHOLD", workflowName = "Phong tỏa pháp lý",
            documentType = "LGL_HOLD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Trưởng pháp chế", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        var pc = await UserWithRoleAsync(t, prefix + "pc", pcRole);
        var head = await UserWithRoleAsync(t, prefix + "head", headRole);
        var director = await UserWithRoleAsync(t, prefix + "director", headRole);
        var ops = await UserWithRoleAsync(t, prefix + "ops", opsRole);
        var project = (await TenantScenario.Ok(pc.Post("/api/v1/prj/projects", new { projectCode = "PT" + prefix.ToUpperInvariant(),
            projectName = "Dự án phong tỏa", projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;

        await using var sys = new SqlConnection(db.AdminDbConnectionString);
        var tenantId = await sys.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
        var owner = await UserIdAsync(ops);
        var approvedBy = await UserIdAsync(head);
        var seeded = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.QuerySingleAsync<(long A, long B, long Tx, long Plan, long Customer)>("""
            DECLARE @sub bigint, @pt bigint, @a bigint, @b bigint, @cust bigint, @tx bigint, @plan bigint;
            INSERT crm.Customer (TenantId, CustomerCode, CustomerType, FullName, FullNameNormalized)
                VALUES (@t, 'KH-PT', 'INDIVIDUAL', N'Khách phong tỏa', N'KHACH PHONG TOA'); SET @cust = SCOPE_IDENTITY();
            INSERT prj.Subdivision (TenantId, LegalEntityId, ProjectId, SubdivisionCode, SubdivisionName, SubdivisionType)
                VALUES (@t, @le, @p, 'K1', N'Khu 1', 'ZONE'); SET @sub = SCOPE_IDENTITY();
            INSERT prop.PropertyType (TenantId, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis)
                VALUES (@t, 'CH', N'Căn hộ', 'APARTMENT', 1, 'LUMPSUM'); SET @pt = SCOPE_IDENTITY();
            INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                VALUES (@t, @le, @p, @sub, 'A-01', @pt, 'LUMPSUM'); SET @a = SCOPE_IDENTITY();
            INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                VALUES (@t, @le, @p, @sub, 'B-01', @pt, 'LUMPSUM'); SET @b = SCOPE_IDENTITY();
            -- A property starts NOT_RELEASED (PROP_STATUS_INITIAL); the status procedure moves the seed straight to the state under test.
            DECLARE @now datetime2(3) = SYSUTCDATETIME(); DECLARE @versions TABLE (StatusVersion int);
            INSERT @versions EXEC prop.usp_ApplyPropertyStatus @PropertyId = @a, @DimensionCode = 'SALES', @FromStatus = 'NOT_RELEASED', @ToStatus = 'DEPOSITED',
                @ExpectedVersion = 0, @At = @now;
            INSERT @versions EXEC prop.usp_ApplyPropertyStatus @PropertyId = @b, @DimensionCode = 'SALES', @FromStatus = 'NOT_RELEASED', @ToStatus = 'CANCELLED',
                @ExpectedVersion = 0, @At = @now;
            INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                SalesUserId, Status, IsActive, StatusChangedAt)
                VALUES (@t, @le, 'GD-PT-1', @p, @sub, @a, @cust, 'DIRECT', @owner, 'DEPOSITED', 1, SYSUTCDATETIME()); SET @tx = SCOPE_IDENTITY();
            INSERT hdo.HandoverPlan (TenantId, LegalEntityId, PlanNo, ProjectId, PlanName, PlannedStart, PlannedEnd, OwnerUserId, Status, ApprovedBy, ApprovedAt)
                VALUES (@t, @le, 'KHBG-PT', @p, N'Bàn giao thử', @today, DATEADD(DAY, 60, @today), @owner, 'APPROVED', @approvedBy, SYSUTCDATETIME());
            SET @plan = SCOPE_IDENTITY();
            SELECT @a AS A, @b AS B, @tx AS Tx, @plan AS [Plan], @cust AS Customer;
            """, new { t = tenantId, le = t.LegalEntityId, p = project, owner, approvedBy, today = TodayVn.ToDateTime(TimeOnly.MinValue) }));
        return new Setup(t, tenantId, pc, head, director, ops, project, seeded.A, seeded.B, seeded.Tx, seeded.Plan, seeded.Customer);
    }

    // ------------------------------------------------------------------------------------------------- the operations a hold must refuse

    private static Task<ApiUser.Result> SwapAsync(Setup s) =>
        s.Ops.Post("/api/v1/sal/swaps", new { fromTransactionId = s.Tx, toPropertyId = s.UnitB, reason = "Khách muốn đổi căn" });

    private static Task<ApiUser.Result> RefundAsync(Setup s) =>
        s.Ops.Post("/api/v1/fin/refunds", new { customerId = s.Customer, transactionId = s.Tx, reasonType = "CANCELLATION", reason = "Hoàn cọc",
            amount = 1_000_000m, method = "CASH", payeeName = "Khách phong tỏa" });

    private static Task<ApiUser.Result> HandoverAsync(Setup s) => s.Ops.Post($"/api/v1/hdo/plans/{s.Plan}/items", new { transactionId = s.Tx });

    private static async Task<ApiUser.Result> RereleaseAsync(Setup s)
    {
        var unit = await TenantScenario.Ok(s.Ops.Get($"/api/v1/prop/properties/{s.UnitB}"), Ok);
        return await s.Ops.Post($"/api/v1/prop/properties/{s.UnitB}/status-changes", new { dimension = "SALES", toStatus = "NOT_RELEASED",
            reason = "Mở bán lại sau hủy", rowVersion = Rv(unit) });
    }

    private static async Task<ApiUser.Result> PlaceAsync(Setup s, ApiUser drafter, ApiUser approver, long propertyId, long? transactionId)
    {
        var draft = await TenantScenario.Ok(drafter.Post("/api/v1/lgl/legal-holds", new { propertyId, transactionId,
            reason = "Tranh chấp hợp đồng đặt cọc giữa các đồng sở hữu", legalBasis = "Quyết định áp dụng biện pháp khẩn cấp tạm thời số 12/2026/QĐ-BPKCTT",
            referenceNo = "12/2026/QĐ-BPKCTT" }), Created);
        var pending = await TenantScenario.Ok(drafter.Post($"/api/v1/lgl/legal-holds/{draft.Id}/submit", new { rowVersion = Rv(draft) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(pending));
        Assert.Empty(await HoldTasksAsync(drafter, draft.Id));   // the drafter / submitter never approves (four eyes)
        await TenantScenario.Ok(ActAsync(approver, draft.Id, "APPROVE", "Đúng căn cứ"), Ok);
        var active = await TenantScenario.Ok(drafter.Get($"/api/v1/lgl/legal-holds/{draft.Id}"), Ok);
        Assert.Equal("ACTIVE", Status(active));
        return active;
    }

    [SkippableFact]
    public async Task Legal_hold_needs_approval_blocks_the_LD014_operations_while_active_and_is_lifted_four_eyes()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await SetupAsync("a");

        // ------------------------------------------------------------------ a draft / pending hold does not block anything yet
        var draft = await TenantScenario.Ok(s.Head.Post("/api/v1/lgl/legal-holds", new { propertyId = s.UnitA, transactionId = s.Tx,
            reason = "Tòa án thụ lý tranh chấp", legalBasis = "Thông báo thụ lý vụ án số 45/TB-TLVA", referenceNo = "45/TB-TLVA" }), Created);
        Assert.Equal(("DRAFT", "PTPL-"), (Status(draft), draft.Data.GetProperty("holdNo").GetString()![..5]));
        Assert.Equal("VALIDATION_ERROR", (await s.Pc.Post("/api/v1/lgl/legal-holds", new { propertyId = s.UnitB, transactionId = s.Tx,
            reason = "x", legalBasis = "y" })).ErrorCode);   // the transaction is not one of the unit's
        Assert.Equal("FORBIDDEN", (await s.Ops.Post("/api/v1/lgl/legal-holds", new { propertyId = s.UnitA, reason = "x", legalBasis = "y" })).ErrorCode);
        var pending = await TenantScenario.Ok(s.Head.Post($"/api/v1/lgl/legal-holds/{draft.Id}/submit", new { rowVersion = Rv(draft) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(pending));
        Assert.NotEqual("LEGAL_HOLD_ACTIVE", (await SwapAsync(s)).ErrorCode);
        Assert.NotEqual("LEGAL_HOLD_ACTIVE", (await HandoverAsync(s)).ErrorCode);
        // four eyes: the drafter / submitter holds the approve permission but never gets the task; a second person approves
        Assert.Empty(await HoldTasksAsync(s.Head, draft.Id));
        var approved = await TenantScenario.Ok(ActAsync(s.Director, draft.Id, "APPROVE", "Đủ căn cứ phong tỏa"), Ok);
        var hold = await TenantScenario.Ok(s.Pc.Get($"/api/v1/lgl/legal-holds/{draft.Id}"), Ok);
        Assert.Equal("ACTIVE", Status(hold));
        Assert.Equal(await UserIdAsync(s.Director), hold.Data.GetProperty("approvedBy").GetInt64());
        Assert.Equal(await UserIdAsync(s.Head), hold.Data.GetProperty("placedBy").GetInt64());

        // ------------------------------------------------------------------ ACTIVE on the transaction: swap, refund, handover refused (422)
        foreach (var refused in new[] { await SwapAsync(s), await RefundAsync(s), await HandoverAsync(s) })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.Status);
            Assert.Equal("LEGAL_HOLD_ACTIVE", refused.ErrorCode);
        }
        // reads keep working; the other unit (no hold) is not affected
        await TenantScenario.Ok(s.Ops.Get($"/api/v1/sal/transactions/{s.Tx}"), Ok);
        Assert.NotEqual("LEGAL_HOLD_ACTIVE", (await RereleaseAsync(s)).ErrorCode);

        // ------------------------------------------------------------------ a unit-level hold on B blocks its re-release (preview says so too)
        var unitHold = await PlaceAsync(s, s.Pc, s.Head, s.UnitB, null);
        Assert.Equal(JsonValueKind.Null, unitHold.Data.GetProperty("transactionId").ValueKind);
        Assert.Equal("LEGAL_HOLD_ACTIVE", (await RereleaseAsync(s)).ErrorCode);
        var preview = await TenantScenario.Ok(s.Ops.Post($"/api/v1/prop/properties/{s.UnitB}/status-changes/preview",
            new { dimension = "SALES", toStatus = "NOT_RELEASED", reason = "Mở bán lại" }), Ok);
        Assert.Equal((false, "LEGAL_HOLD_ACTIVE"), (preview.Data.GetProperty("allowed").GetBoolean(), preview.Data.GetProperty("errorCode").GetString()));
        // swapping into a held unit is refused as well (checked once the source is free – after its own hold is lifted below)

        // ------------------------------------------------------------------ lifting is four-eyes: requested by one, still ACTIVE until another approves
        Assert.Equal("VALIDATION_ERROR", (await s.Director.Post($"/api/v1/lgl/legal-holds/{draft.Id}/lift", new { rowVersion = Rv(hold) })).ErrorCode);
        var liftReq = await TenantScenario.Ok(s.Director.Post($"/api/v1/lgl/legal-holds/{draft.Id}/lift",
            new { rowVersion = Rv(hold), reason = "Bản án đã có hiệu lực, các bên hòa giải thành" }), Ok);
        Assert.Equal(("ACTIVE", true), (Status(liftReq), liftReq.Data.GetProperty("liftPending").GetBoolean()));
        Assert.Equal("LGL_HOLD_LIFT_PENDING", (await s.Director.Post($"/api/v1/lgl/legal-holds/{draft.Id}/lift",
            new { rowVersion = Rv(liftReq), reason = "lần hai" })).ErrorCode);
        Assert.Equal("LEGAL_HOLD_ACTIVE", (await HandoverAsync(s)).ErrorCode);   // still held while the lift waits
        Assert.Empty(await HoldTasksAsync(s.Director, draft.Id));                 // the requester never approves the lift
        // a rejected lift keeps the hold ACTIVE without a pending request
        await TenantScenario.Ok(ActAsync(s.Head, draft.Id, "REJECT", "Chưa có bản án"), Ok);
        var afterReject = await TenantScenario.Ok(s.Pc.Get($"/api/v1/lgl/legal-holds/{draft.Id}"), Ok);
        Assert.Equal(("ACTIVE", false), (Status(afterReject), afterReject.Data.GetProperty("liftPending").GetBoolean()));
        Assert.Equal("LEGAL_HOLD_ACTIVE", (await SwapAsync(s)).ErrorCode);
        // second lift request, approved by someone else → LIFTED, the operations are no longer refused for the hold
        var lift2 = await TenantScenario.Ok(s.Pc.Post($"/api/v1/lgl/legal-holds/{draft.Id}/lift",
            new { rowVersion = Rv(afterReject), reason = "Bản án phúc thẩm có hiệu lực" }), Ok);
        Assert.Empty(await HoldTasksAsync(s.Pc, draft.Id));
        await TenantScenario.Ok(ActAsync(s.Head, draft.Id, "APPROVE", "Gỡ"), Ok);
        var lifted = await TenantScenario.Ok(s.Pc.Get($"/api/v1/lgl/legal-holds/{draft.Id}"), Ok);
        Assert.Equal("LIFTED", Status(lifted));
        Assert.Equal(await UserIdAsync(s.Head), lifted.Data.GetProperty("liftedBy").GetInt64());
        Assert.Equal(await UserIdAsync(s.Pc), lifted.Data.GetProperty("liftRequestedBy").GetInt64());
        Assert.Equal(["CREATE", "SUBMIT", "APPROVE", "LIFT_REQUEST", "LIFT_REJECT", "LIFT_REQUEST", "LIFT_APPROVE"],
            lifted.Data.GetProperty("history").EnumerateArray().Select(e => e.GetProperty("action").GetString()).ToList());
        Assert.Equal("INVALID_TRANSITION", (await s.Pc.Post($"/api/v1/lgl/legal-holds/{draft.Id}/lift",
            new { rowVersion = Rv(lifted), reason = "lại" })).ErrorCode);   // LIFTED is final
        _ = lift2;
        _ = approved;

        var swap = await SwapAsync(s);   // the source is free; the target B is still held at unit level
        Assert.Equal("LEGAL_HOLD_ACTIVE", swap.ErrorCode);
        Assert.NotEqual("LEGAL_HOLD_ACTIVE", (await RefundAsync(s)).ErrorCode);   // now refused only for its own reasons (nothing received)
        Assert.Equal("HDO_DEAL_NOT_CONTRACTED", (await HandoverAsync(s)).ErrorCode);

        // ------------------------------------------------------------------ the list shows the active hold first; a withdrawn placement goes back to DRAFT
        var list = await TenantScenario.Ok(s.Pc.Get($"/api/v1/lgl/legal-holds?propertyId={s.UnitB}"), Ok);
        Assert.Equal("ACTIVE", list.Data[0].GetProperty("status").GetString());
        var d2 = await TenantScenario.Ok(s.Pc.Post("/api/v1/lgl/legal-holds", new { propertyId = s.UnitA, reason = "Kê biên", legalBasis = "QĐ kê biên 7/QĐ-THADS" }),
            Created);
        var p2 = await TenantScenario.Ok(s.Pc.Post($"/api/v1/lgl/legal-holds/{d2.Id}/submit", new { rowVersion = Rv(d2) }), Ok);
        Assert.Equal("FORBIDDEN", (await s.Head.Post($"/api/v1/lgl/legal-holds/{d2.Id}/withdraw", new { rowVersion = Rv(p2), reason = "x" })).ErrorCode);
        var back = await TenantScenario.Ok(s.Pc.Post($"/api/v1/lgl/legal-holds/{d2.Id}/withdraw", new { rowVersion = Rv(p2), reason = "Bổ sung hồ sơ" }), Ok);
        Assert.Equal("DRAFT", Status(back));
        Assert.Empty(await HoldTasksAsync(s.Head, d2.Id));
        await TenantScenario.Ok(s.Pc.Delete($"/api/v1/lgl/legal-holds/{d2.Id}?rowVersion={Uri.EscapeDataString(Rv(back))}"), Ok);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Pc.Get($"/api/v1/lgl/legal-holds/{d2.Id}")).Status);
        // a rejected placement is final and never blocks
        var d3 = await TenantScenario.Ok(s.Pc.Post("/api/v1/lgl/legal-holds", new { propertyId = s.UnitA, reason = "Nghi ngờ", legalBasis = "Đơn khiếu nại" }),
            Created);
        await TenantScenario.Ok(s.Pc.Post($"/api/v1/lgl/legal-holds/{d3.Id}/submit", new { rowVersion = Rv(d3) }), Ok);
        await TenantScenario.Ok(ActAsync(s.Head, d3.Id, "REJECT", "Không đủ căn cứ"), Ok);
        Assert.Equal("REJECTED", Status(await TenantScenario.Ok(s.Pc.Get($"/api/v1/lgl/legal-holds/{d3.Id}"), Ok)));
        Assert.Equal("HDO_DEAL_NOT_CONTRACTED", (await HandoverAsync(s)).ErrorCode);

        // ------------------------------------------------------------------ database guard: no activation without approval, target immutable
        await db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], async c =>
        {
            // ACTIVE without an approver is refused by the CHECK constraint; a final hold cannot be reopened (trigger)
            await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE lgl.LegalHold SET Status = 'ACTIVE' WHERE Id = @Id", new { d3.Id }));
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE lgl.LegalHold SET Status = 'DRAFT' WHERE Id = @Id", new { d3.Id }));
            Assert.Contains("LGL_HOLD_TRANSITION", e.Message);
            var e2 = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("""
                INSERT lgl.LegalHold (TenantId, LegalEntityId, ProjectId, PropertyId, Reason, LegalBasis, IsDeleted)
                VALUES (@TenantId, @Le, @Project, @UnitA, N'x', N'y', 1);
                """, new { s.TenantId, Le = s.T.LegalEntityId, s.Project, s.UnitA }));
            Assert.Contains("LGL_HOLD_TRANSITION", e2.Message);
            var e3 = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("""
                INSERT lgl.LegalHold (TenantId, LegalEntityId, ProjectId, PropertyId, TransactionId, Reason, LegalBasis)
                VALUES (@TenantId, @Le, @Project, @UnitB, @Tx, N'x', N'y');
                """, new { s.TenantId, Le = s.T.LegalEntityId, s.Project, s.UnitB, s.Tx }));
            Assert.Contains("LGL_HOLD_TARGET", e3.Message);
            return 0;
        });
    }

    [SkippableFact]
    public async Task Legal_holds_are_isolated_per_tenant()
    {
        Skip.IfNot(db.Available, Skip_);
        var a = await SetupAsync("i");
        var b = await SetupAsync("j");
        var held = await PlaceAsync(a, a.Pc, a.Head, a.UnitA, a.Tx);

        // tenant B: no read, no list entry, no hold on A's unit, its own deal is not blocked by A's hold
        Assert.Equal(HttpStatusCode.NotFound, (await b.Pc.Get($"/api/v1/lgl/legal-holds/{held.Id}")).Status);
        Assert.Empty((await TenantScenario.Ok(b.Pc.Get($"/api/v1/lgl/legal-holds?propertyId={a.UnitA}"), Ok)).Data.EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await b.Pc.Post("/api/v1/lgl/legal-holds", new { propertyId = a.UnitA, reason = "x", legalBasis = "y" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Pc.Post($"/api/v1/lgl/legal-holds/{held.Id}/lift", new { rowVersion = Rv(held), reason = "x" })).Status);
        Assert.Equal("LEGAL_HOLD_ACTIVE", (await HandoverAsync(a)).ErrorCode);
        Assert.Equal("HDO_DEAL_NOT_CONTRACTED", (await HandoverAsync(b)).ErrorCode);
        // row-level security: tenant B's session sees no row of tenant A
        Assert.Equal(0, await db.AsTenantAdminAsync(b.TenantId, [b.T.LegalEntityId],
            c => c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM lgl.LegalHold WHERE Id = @Id", new { held.Id })));
        Assert.Equal(0, await db.AsTenantAdminAsync(b.TenantId, [b.T.LegalEntityId],
            c => c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM lgl.LegalHoldEvent WHERE HoldId = @Id", new { held.Id })));
        Assert.Equal(1, await db.AsTenantAdminAsync(a.TenantId, [a.T.LegalEntityId],
            c => c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM lgl.LegalHold WHERE Id = @Id AND Status = 'ACTIVE'", new { held.Id })));
    }

    /// <summary>For the signed-contract chain (ContractTests): legal team of the chain's tenant, workflow LGL_HOLD, an ACTIVE hold on the
    /// transaction. Returns a function lifting it four-eyes.</summary>
    internal static async Task<Func<Task>> PlaceOnChainAsync(ApiFactory api, TenantScenario t, long propertyId, long transactionId)
    {
        async Task<ApiUser> UserAsync(string name, long roleId)
        {
            var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
                new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
            await t.ApproveAllPendingAsync(t.Admin2);
            var u = await t.SignInAsync(api, name);
            u.LegalEntityHeader = t.LegalEntityId.ToString();
            await u.StepUp(TenantScenario.NewPassword);
            return u;
        }
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "LGL_HOLD_TEAM", name = "Phong tỏa",
            permissions = new[] { "prj.project.view", "lgl.document.view", "lgl.hold.manage", "lgl.hold.approve" } }), Created)).Id;
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "LGLHOLD", workflowName = "Phong tỏa pháp lý",
            documentType = "LGL_HOLD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Pháp chế", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }), Created);
        var one = await UserAsync("holdpc1", role);
        var two = await UserAsync("holdpc2", role);
        var draft = await TenantScenario.Ok(one.Post("/api/v1/lgl/legal-holds", new { propertyId, transactionId, reason = "Tranh chấp",
            legalBasis = "Quyết định áp dụng biện pháp khẩn cấp tạm thời" }), Created);
        await TenantScenario.Ok(one.Post($"/api/v1/lgl/legal-holds/{draft.Id}/submit", new { rowVersion = Rv(draft) }), Ok);
        await TenantScenario.Ok(ActAsync(two, draft.Id, "APPROVE"), Ok);
        return async () =>
        {
            var h = await TenantScenario.Ok(one.Get($"/api/v1/lgl/legal-holds/{draft.Id}"), Ok);
            await TenantScenario.Ok(one.Post($"/api/v1/lgl/legal-holds/{draft.Id}/lift", new { rowVersion = Rv(h), reason = "Đã giải quyết xong" }), Ok);
            await TenantScenario.Ok(ActAsync(two, draft.Id, "APPROVE"), Ok);
            Assert.Equal("LIFTED", Status(await TenantScenario.Ok(one.Get($"/api/v1/lgl/legal-holds/{draft.Id}"), Ok)));
        };
    }
}
