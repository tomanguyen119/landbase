using System.Net;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 26 end-to-end (M16 slice 1, ADR-033): asset registered with a fixed cost; transfer to a custodian and project is logged; disposal requested
/// and approved in workflow ASSET_DISPOSAL by someone else; a pending or disposed asset cannot move.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Assets_are_registered_transferred_with_a_log_and_disposed_only_after_approval_by_another_person()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var keeperRole = await RoleAsync(t, "AST_KEEPER", "prj.project.view", "ast.asset.view", "ast.asset.manage");
        var approverRole = await RoleAsync(t, "AST_APPROVER", "ast.asset.view", "ast.disposal.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "ASTDISP", workflowName = "Duyệt thanh lý", documentType = "ASSET_DISPOSAL",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Giám đốc tài chính", approvalMode = "ANY", approverType = "ROLE", approverRoleId = approverRole } } }), Created);
        var keeper = await UserWithRoleAsync(t, "astkeeper", keeperRole);
        var approver = await UserWithRoleAsync(t, "astapprover", approverRole);
        var me = (await TenantScenario.Ok(keeper.Get("/api/v1/auth/me"), Ok)).Data.GetProperty("userId").GetInt64();
        string St(ApiUser.Result r) => r.Data.GetProperty("status").GetString()!;

        Assert.Equal("VALIDATION_ERROR", (await keeper.Post("/api/v1/ast/assets", new { assetCode = "TS001", assetName = "Máy phát", category = "MAY_MOC",
            acquisitionDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), acquisitionCost = 1m })).ErrorCode);
        var a = await TenantScenario.Ok(keeper.Post("/api/v1/ast/assets", new { assetCode = "TS001", assetName = "Máy phát điện 250kVA", category = "may_moc",
            serialNo = "GEN-250-01", acquisitionDate = "2026-11-02", acquisitionCost = 455_000_000.4m, location = "Kho tổng" }), Created);
        Assert.Equal((455_000_000m, "MAY_MOC", "ACTIVE"), (a.Data.GetProperty("acquisitionCost").GetDecimal(), a.Data.GetProperty("category").GetString(), St(a)));
        Assert.Equal(HttpStatusCode.Conflict, (await keeper.Post("/api/v1/ast/assets", new { assetCode = "TS001", assetName = "Trùng", category = "X1",
            acquisitionDate = "2026-11-02", acquisitionCost = 1m })).Status);
        Assert.Equal("AST_PO_INVALID", (await keeper.Post("/api/v1/ast/assets", new { assetCode = "TS002", assetName = "Không có đơn", category = "X1",
            acquisitionDate = "2026-11-02", acquisitionCost = 1m, purchaseOrderId = 999999 })).ErrorCode);

        // Transfer: to the project site and a custodian – logged.
        Assert.Equal("AST_NO_CHANGE", (await keeper.Post($"/api/v1/ast/assets/{a.Id}/transfer", new { rowVersion = Rv(a), location = "Kho tổng" })).ErrorCode);
        a = await TenantScenario.Ok(keeper.Post($"/api/v1/ast/assets/{a.Id}/transfer", new { rowVersion = Rv(a), location = "Công trường tháp A",
            custodianUserId = me, projectId = project, note = "Phục vụ thi công móng" }), Ok);
        Assert.Equal((project, me), (a.Data.GetProperty("projectId").GetInt64(), a.Data.GetProperty("custodianUserId").GetInt64()));
        Assert.Equal(["REGISTER", "TRANSFER"], a.Data.GetProperty("movements").EnumerateArray().Select(m => m.GetProperty("movementType").GetString()!).ToArray());
        var list = await TenantScenario.Ok(keeper.Get($"/api/v1/ast/assets?projectId={project}"), Ok);
        Assert.Equal(1, list.Data.GetProperty("total").GetInt64());

        // Disposal: pending blocks transfers; the requester cannot approve; rejected → ACTIVE; approved by another person → DISPOSED.
        a = await TenantScenario.Ok(keeper.Post($"/api/v1/ast/assets/{a.Id}/dispose", new { rowVersion = Rv(a), reason = "Hư hỏng không sửa được", disposalValue = 20_000_000m }), Ok);
        Assert.Equal("PENDING_DISPOSAL", St(a));
        Assert.Equal("AST_LOCKED", (await keeper.Post($"/api/v1/ast/assets/{a.Id}/transfer", new { rowVersion = Rv(a), location = "Kho" })).ErrorCode);
        await TenantScenario.Ok(ActAsync(approver, "ASSET_DISPOSAL", a.Id, "REJECT", "Cần biên bản giám định"), Ok);
        a = await TenantScenario.Ok(keeper.Get($"/api/v1/ast/assets/{a.Id}"), Ok);
        Assert.Equal("ACTIVE", St(a));
        a = await TenantScenario.Ok(keeper.Post($"/api/v1/ast/assets/{a.Id}/dispose", new { rowVersion = Rv(a), reason = "Hư hỏng – đã có biên bản giám định" }), Ok);
        await TenantScenario.Ok(ActAsync(approver, "ASSET_DISPOSAL", a.Id, "APPROVE", "Đồng ý thanh lý"), Ok);
        a = await TenantScenario.Ok(keeper.Get($"/api/v1/ast/assets/{a.Id}"), Ok);
        Assert.Equal("DISPOSED", St(a));
        Assert.Equal("DISPOSE", a.Data.GetProperty("movements").EnumerateArray().Last().GetProperty("movementType").GetString());
        Assert.Equal("AST_LOCKED", (await keeper.Put($"/api/v1/ast/assets/{a.Id}", new { assetName = "Đổi tên", category = "X1", rowVersion = Rv(a) })).ErrorCode);
        // ------------------------------------------------------------------ depreciation (ADR-042): straight line, prepared, confirmed by another person
        var prepRole = await RoleAsync(t, "AST_DEP", "prj.project.view", "ast.asset.view", "ast.asset.manage", "ast.depreciation.prepare",
            "gl.account.view", "gl.account.manage", "gl.period.manage", "gl.journal.view", "gl.journal.create", "gl.postingrule.manage");
        var confRole = await RoleAsync(t, "AST_DEP_CONF", "ast.asset.view", "ast.depreciation.confirm");
        var prep = await UserWithRoleAsync(t, "astprep", prepRole);
        var conf = await UserWithRoleAsync(t, "astconf", confRole);
        await prep.StepUp(TenantScenario.NewPassword);
        await conf.StepUp(TenantScenario.NewPassword);
        var b = await TenantScenario.Ok(prep.Post("/api/v1/ast/assets", new { assetCode = "TS010", assetName = "Xe nâng", category = "MAY_MOC",
            acquisitionDate = "2026-11-01", acquisitionCost = 120_000_001m, projectId = project }), Created);
        Assert.Equal("VALIDATION_ERROR", (await prep.Put($"/api/v1/ast/assets/{b.Id}/depreciation", new { rowVersion = Rv(b), usefulLifeMonths = 24,
            depreciationStartDate = "2026-10-01" })).ErrorCode); // before acquisition
        var dep = await TenantScenario.Ok(prep.Put($"/api/v1/ast/assets/{b.Id}/depreciation", new { rowVersion = Rv(b), usefulLifeMonths = 24,
            depreciationStartDate = "2026-11-01", residualValue = 1m }), Ok);
        Assert.Equal((5_000_000m, 120_000_000m), (dep.Data.GetProperty("monthlyAmount").GetDecimal(), dep.Data.GetProperty("depreciable").GetDecimal()));
        Assert.Equal("VALIDATION_ERROR", (await prep.Post("/api/v1/ast/depreciation-runs", new { periodCode = "2099-01" })).ErrorCode);
        var nov = await TenantScenario.Ok(prep.Post("/api/v1/ast/depreciation-runs", new { periodCode = "2026-11" }), Ok);
        Assert.Equal(("DRAFT", 1, 5_000_000m), (St(nov), nov.Data.GetProperty("assetCount").GetInt32(), nov.Data.GetProperty("totalAmount").GetDecimal()));
        nov = await TenantScenario.Ok(prep.Post("/api/v1/ast/depreciation-runs", new { periodCode = "2026-11" }), Ok); // recalculated in place
        Assert.Equal(1, nov.Data.GetProperty("lines").GetArrayLength());
        Assert.Equal("FORBIDDEN", (await prep.Post($"/api/v1/ast/depreciation-runs/{nov.Id}/confirm", new { rowVersion = Rv(nov) })).ErrorCode);
        nov = await TenantScenario.Ok(conf.Post($"/api/v1/ast/depreciation-runs/{nov.Id}/confirm", new { rowVersion = Rv(nov) }), Ok);
        Assert.Equal("CONFIRMED", St(nov));
        Assert.Equal("AST_RUN_CONFIRMED", (await prep.Post("/api/v1/ast/depreciation-runs", new { periodCode = "2026-11" })).ErrorCode);
        b = await TenantScenario.Ok(prep.Get($"/api/v1/ast/assets/{b.Id}"), Ok);
        Assert.Equal("AST_DEPRECIATION_LOCKED", (await prep.Put($"/api/v1/ast/assets/{b.Id}/depreciation", new { rowVersion = Rv(b), usefulLifeMonths = 12,
            depreciationStartDate = "2026-11-01" })).ErrorCode);
        var dec = await TenantScenario.Ok(prep.Post("/api/v1/ast/depreciation-runs", new { periodCode = "2026-12" }), Ok);
        var line = dec.Data.GetProperty("lines")[0];
        Assert.Equal((2, 5_000_000m, 5_000_000m, 10_000_000m), (line.GetProperty("monthIndex").GetInt32(), line.GetProperty("amount").GetDecimal(),
            line.GetProperty("accumulatedBefore").GetDecimal(), line.GetProperty("accumulatedAfter").GetDecimal()));
        dep = await TenantScenario.Ok(prep.Get($"/api/v1/ast/assets/{b.Id}/depreciation"), Ok);
        Assert.Equal((5_000_000m, 115_000_001m), (dep.Data.GetProperty("accumulated").GetDecimal(), dep.Data.GetProperty("netBookValue").GetDecimal()));

        // Confirmed lines become journal drafts through the accountant's rule for the asset category (ADR-041).
        var expense = await TenantScenario.Ok(prep.Post("/api/v1/gl/accounts", new { accountCode = "627", accountName = "Chi phí sản xuất chung",
            accountType = "EXPENSE", normalBalance = "DEBIT" }), Created);
        var accumulated = await TenantScenario.Ok(prep.Post("/api/v1/gl/accounts", new { accountCode = "214", accountName = "Hao mòn TSCĐ",
            accountType = "ASSET", normalBalance = "CREDIT" }), Created);
        var p11 = await TenantScenario.Ok(prep.Post("/api/v1/gl/periods", new { periodCode = "2026-11" }), Created);
        await TenantScenario.Ok(prep.Post("/api/v1/gl/posting-rules", new { sourceType = "DEPRECIATION", variant = "MAY_MOC", debitAccountId = expense.Id,
            creditAccountId = accumulated.Id }), Created);
        var run = await TenantScenario.Ok(prep.Post("/api/v1/gl/auto-entries", new { periodId = p11.Id }), Ok);
        Assert.Equal(1, run.Data.GetProperty("created").GetInt32());
        var entry = await TenantScenario.Ok(prep.Get($"/api/v1/gl/entries/{run.Data.GetProperty("entryIds")[0].GetInt64()}"), Ok);
        Assert.Equal(("DEPRECIATION", 5_000_000m, "DRAFT"), (entry.Data.GetProperty("sourceType").GetString(), entry.Data.GetProperty("totalDebit").GetDecimal(),
            entry.Data.GetProperty("status").GetString()));
    }
}
