using System.Net;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 24 end-to-end (M15 slice 1, ADR-031): supplier; purchase request of a project approved in workflow PURCHASE_REQUEST (not by its author);
/// order from the approved request within its estimate, issued by a second person to an active supplier; receipts line by line up to the
/// ordered quantity, the order becomes RECEIVED.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Purchases_go_from_approved_request_to_order_issued_by_a_second_person_to_receipt()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var buyerRole = await RoleAsync(t, "PUR_BUYER", "prj.project.view", "pur.supplier.view", "pur.supplier.manage", "pur.request.view", "pur.request.create",
            "pur.order.create", "pur.receipt.manage");
        var headRole = await RoleAsync(t, "PUR_HEAD", "prj.project.view", "pur.supplier.view", "pur.request.view", "pur.request.approve", "pur.order.issue");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "PURREQ", workflowName = "Duyệt đề nghị mua", documentType = "PURCHASE_REQUEST",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Trưởng mua hàng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        var buyer = await UserWithRoleAsync(t, "purbuyer", buyerRole);
        var head = await UserWithRoleAsync(t, "purhead", headRole);
        await head.StepUp(TenantScenario.NewPassword);
        string St(ApiUser.Result r) => r.Data.GetProperty("status").GetString()!;

        // ------------------------------------------------------------------ supplier
        Assert.Equal("VALIDATION_ERROR", (await buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCC01", supplierName = "Thép Việt", taxCode = "12345" })).ErrorCode);
        var sup = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCC01", supplierName = "Công ty Thép Việt", taxCode = "0101234567",
            contactName = "Anh Nam", contactPhone = "0901000111" }), Created);
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCC02", supplierName = "Trùng MST", taxCode = "0101234567" })).Status);

        // ------------------------------------------------------------------ request → workflow approval (author cannot approve)
        var items = new[] { new { description = "Thép D16", unit = "tấn", quantity = 10m, unitPrice = 15_000_000m },
                            new { description = "Xi măng PCB40", unit = "bao", quantity = 200m, unitPrice = 90_000m } };
        var req = await TenantScenario.Ok(buyer.Post("/api/v1/pur/requests", new { projectId = project, title = "Vật tư móng tháp A", lines = items }), Created);
        Assert.Equal(168_000_000m, req.Data.GetProperty("estimatedAmount").GetDecimal());
        var noOrder = await buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = sup.Id, lines = items });
        Assert.Equal("PUR_REQUEST_NOT_APPROVED", noOrder.ErrorCode);
        req = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/requests/{req.Id}/submit", new { rowVersion = Rv(req) }), Ok);
        Assert.Equal("PENDING_APPROVAL", St(req));
        Assert.Equal("PUR_REQUEST_LOCKED", (await buyer.Put($"/api/v1/pur/requests/{req.Id}", new { projectId = project, title = "Sửa", lines = items, rowVersion = Rv(req) })).ErrorCode);
        await TenantScenario.Ok(ActAsync(head, "PURCHASE_REQUEST", req.Id, "APPROVE", "Đúng dự toán"), Ok);
        req = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/requests/{req.Id}"), Ok);
        Assert.Equal("APPROVED", St(req));

        // ------------------------------------------------------------------ order within the estimate; issued by the head, not the buyer
        var over = new[] { new { description = "Thép D16", unit = "tấn", quantity = 12m, unitPrice = 15_000_000m } };
        Assert.Equal("PUR_OVER_ESTIMATE", (await buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = sup.Id, lines = over })).ErrorCode);
        var steel = new[] { new { description = "Thép D16", unit = "tấn", quantity = 10m, unitPrice = 14_800_000m, costCode = "xd.mong" } };
        Assert.Equal("VALIDATION_ERROR", (await buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = sup.Id, lines = steel,
            paymentTermDays = 400 })).ErrorCode);
        // Paid 45 days after delivery (ADR-059): the cash-flow outlook dates the outflow accordingly.
        var po = await TenantScenario.Ok(buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = sup.Id, vatAmount = 14_800_000m, lines = steel,
            terms = "Giao tại công trường", paymentTermDays = 45 }), Created);
        Assert.Equal(45, po.Data.GetProperty("paymentTermDays").GetInt32());
        Assert.Equal((148_000_000m, 162_800_000m, "DRAFT"),
            (po.Data.GetProperty("subTotal").GetDecimal(), po.Data.GetProperty("totalAmount").GetDecimal(), St(po)));
        Assert.Equal("FORBIDDEN", (await buyer.Post($"/api/v1/pur/orders/{po.Id}/issue", new { rowVersion = Rv(po) })).ErrorCode);

        // A blocked supplier gets nothing issued.
        var blocked = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/suppliers/{sup.Id}/block", new { rowVersion = Rv(sup), reason = "Đang rà soát chất lượng" }), Ok);
        Assert.Equal("PUR_ORDER_ISSUE", (await head.Post($"/api/v1/pur/orders/{po.Id}/issue", new { rowVersion = Rv(po) })).ErrorCode);
        await TenantScenario.Ok(buyer.Post($"/api/v1/pur/suppliers/{sup.Id}/unblock", new { rowVersion = Rv(blocked) }), Ok);
        po = await TenantScenario.Ok(head.Post($"/api/v1/pur/orders/{po.Id}/issue", new { rowVersion = Rv(po) }), Ok);
        Assert.Equal("ISSUED", St(po));
        Assert.Equal("PUR_ORDER_LOCKED", (await buyer.Put($"/api/v1/pur/orders/{po.Id}", new { supplierId = sup.Id, lines = steel, rowVersion = Rv(po) })).ErrorCode);
        req = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/requests/{req.Id}"), Ok);
        Assert.Equal(148_000_000m, req.Data.GetProperty("orderedAmount").GetDecimal());

        // ------------------------------------------------------------------ receipts: partial, never past the ordered quantity, then full
        var line = po.Data.GetProperty("lines")[0].GetProperty("id").GetInt64();
        Assert.Equal("VALIDATION_ERROR", (await buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { lines = new[] { new { orderLineId = line, quantity = 11m } } })).ErrorCode);
        po = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { note = "Đợt 1", lines = new[] { new { orderLineId = line, quantity = 4m } } }), Ok);
        Assert.Equal("PARTIALLY_RECEIVED", St(po));
        // Cash-flow outlook (ADR-052/059): what is still to be delivered (6 t × 14.8M, ex-VAT), due 45 days after the expected date (order date):
        // never this month, within the next two;
        // customer inflows stay hidden without col.schedule.view.
        var cfo = await UserWithRoleAsync(t, "cfoview", await RoleAsync(t, "CF_VIEW", "prj.project.view", "rpt.dashboard.view", "pur.request.view"));
        var cf = await TenantScenario.Ok(cfo.Get("/api/v1/rpt/cash-flow?months=3"), Ok);
        Assert.False(cf.Data.GetProperty("inflowVisible").GetBoolean());
        Assert.Equal(3, cf.Data.GetProperty("months").GetArrayLength());
        var first = cf.Data.GetProperty("months")[0];
        Assert.Equal(0m, first.GetProperty("committedOutflow").GetDecimal());
        Assert.Equal(88_800_000m, cf.Data.GetProperty("months").EnumerateArray().Sum(m => m.GetProperty("committedOutflow").GetDecimal()));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, first.GetProperty("expectedInflow").ValueKind);
        Assert.Equal("VALIDATION_ERROR", (await cfo.Get("/api/v1/rpt/cash-flow?months=40")).ErrorCode);
        Assert.Equal("INVALID_TRANSITION", (await buyer.Post($"/api/v1/pur/orders/{po.Id}/cancel", new { rowVersion = Rv(po), reason = "Không cần nữa" })).ErrorCode);
        po = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { lines = new[] { new { orderLineId = line, quantity = 6m } } }), Ok);
        Assert.Equal("RECEIVED", St(po));
        Assert.Equal(2, po.Data.GetProperty("receipts").GetArrayLength());
        Assert.Equal("PUR_ORDER_NOT_ISSUED", (await buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { lines = new[] { new { orderLineId = line, quantity = 1m } } })).ErrorCode);

        // The request cannot be cancelled once ordered; it is closed instead.
        Assert.Equal("PUR_REQUEST_HAS_ORDERS", (await buyer.Post($"/api/v1/pur/requests/{req.Id}/cancel", new { rowVersion = Rv(req), reason = "Không mua nữa" })).ErrorCode);
        req = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/requests/{req.Id}/close", new { rowVersion = Rv(req), reason = "Đã mua đủ thép" }), Ok);
        Assert.Equal("CLOSED", St(req));
        var orders = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/orders?requestId={req.Id}"), Ok);
        Assert.Equal(1, orders.Data.GetProperty("total").GetInt64());
        // ------------------------------------------------------------------ vendor portal (ADR-046): issued orders of the supplier only
        var vendorUser = new { userType = "VENDOR", partnerId = sup.Id, userName = "ncc.thep", email = "ncc.thep@example.test", fullName = "NCC Thép",
            initialPassword = TenantScenario.Password, legalEntityIds = new[] { t.LegalEntityId } };
        // suppliers belong to a legal entity (row-level security): the account is opened by a user administrator of that legal entity
        var userAdmin = await UserWithRoleAsync(t, "useradm", await RoleAsync(t, "USER_ADMIN", "core.user.view", "core.user.manage"));
        await userAdmin.StepUp(TenantScenario.NewPassword);
        Assert.Equal("VALIDATION_ERROR", (await userAdmin.Post("/api/v1/core/portal-users", vendorUser with { partnerId = 999_999_999L })).ErrorCode);
        await TenantScenario.Ok(userAdmin.Post("/api/v1/core/portal-users", vendorUser), Created);
        // the tenant administrator administers every legal entity of the tenant without being a member of one: the supplier is looked up in the
        // legal entity of the request (row-level security of that legal entity), never across legal entities or tenants
        var le2 = (await t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2P", legalName = "Công ty dự án 2", entityType = "PROJECT_COMPANY" })).Id;
        var adminVendor = vendorUser with { userName = "ncc.thep2", email = "ncc.thep2@example.test" };
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/core/portal-users", adminVendor with { legalEntityIds = new[] { le2 } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/core/portal-users", adminVendor with { partnerId = 999_999_999L })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/core/portal-users", adminVendor with { legalEntityIds = new[] { t.LegalEntityId, le2 } })).ErrorCode);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/portal-users", adminVendor), Created);
        // a user administrator who is not tenant administrator links only suppliers of its working legal entity
        Assert.Equal("VALIDATION_ERROR", (await userAdmin.Post("/api/v1/core/portal-users", adminVendor with { userName = "ncc.thep3",
            email = "ncc.thep3@example.test", legalEntityIds = new[] { le2 } })).ErrorCode);
        var ncc = await t.SignInAsync(Api, "ncc.thep");
        var vOrders = (await TenantScenario.Ok(ncc.Get("/api/v1/vendor/me/orders"), Ok)).Data;
        Assert.Equal(po.Id, Assert.Single(vOrders.EnumerateArray()).GetProperty("id").GetInt64());
        var vDetail = (await TenantScenario.Ok(ncc.Get($"/api/v1/vendor/me/orders/{po.Id}"), Ok)).Data;
        Assert.Equal(10m, vDetail.GetProperty("lines")[0].GetProperty("receivedQuantity").GetDecimal());
        Assert.Equal(2, vDetail.GetProperty("receipts").GetArrayLength());
        Assert.Equal("USER_TYPE_FORBIDDEN", (await ncc.Get($"/api/v1/pur/orders/{po.Id}")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await buyer.Get("/api/v1/vendor/me/orders")).ErrorCode);
        // ------------------------------------------------------------------ M18 (ADR-032): budget versions approved in workflow BUDGET; v2 supersedes v1;
        // the comparison shows the issued order against the approved budget.
        var budRole = await RoleAsync(t, "BUD_PLANNER", "prj.project.view", "bud.budget.view", "bud.budget.manage");
        var budHead = await RoleAsync(t, "BUD_HEAD", "prj.project.view", "bud.budget.view", "bud.budget.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "BUDGET", workflowName = "Duyệt ngân sách", documentType = "BUDGET",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Giám đốc dự án", approvalMode = "ANY", approverType = "ROLE", approverRoleId = budHead } } }), Created);
        var planner = await UserWithRoleAsync(t, "budplanner", budRole);
        var director = await UserWithRoleAsync(t, "buddirector", budHead);
        var cost = new[] { new { costCode = "XD.MONG", description = "Phần móng", amount = 120_000_000m }, new { costCode = "XD.THAN", description = "Phần thân", amount = 30_000_000m } };
        Assert.Equal("VALIDATION_ERROR", (await planner.Post("/api/v1/bud/budgets", new { projectId = project, title = "Lặp mã",
            lines = new[] { cost[0], cost[0] } })).ErrorCode);
        var v1 = await TenantScenario.Ok(planner.Post("/api/v1/bud/budgets", new { projectId = project, title = "Ngân sách thi công", lines = cost }), Created);
        Assert.Equal((150_000_000m, 1), (v1.Data.GetProperty("totalAmount").GetDecimal(), v1.Data.GetProperty("versionNo").GetInt32()));
        Assert.Equal("BUD_OPEN_VERSION", (await planner.Post("/api/v1/bud/budgets", new { projectId = project, title = "Thêm", lines = cost })).ErrorCode);
        v1 = await TenantScenario.Ok(planner.Post($"/api/v1/bud/budgets/{v1.Id}/submit", new { rowVersion = Rv(v1) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "BUDGET", v1.Id, "APPROVE", "Đồng ý"), Ok);
        var cmp = await TenantScenario.Ok(planner.Get($"/api/v1/bud/projects/{project}/comparison"), Ok);
        Assert.Equal((150_000_000m, 148_000_000m, 2_000_000m, false),
            (cmp.Data.GetProperty("budgetAmount").GetDecimal(), cmp.Data.GetProperty("committedAmount").GetDecimal(),
             cmp.Data.GetProperty("remainingAmount").GetDecimal(), cmp.Data.GetProperty("overBudget").GetBoolean()));
        // Per cost code (ADR-040): the order line's code (upper-cased) is matched to the budget line.
        var mong = cmp.Data.GetProperty("lines")[0];
        Assert.Equal(("XD.MONG", 120_000_000m, 148_000_000m, true, true),
            (mong.GetProperty("costCode").GetString(), mong.GetProperty("budgetAmount").GetDecimal(), mong.GetProperty("committedAmount").GetDecimal(),
             mong.GetProperty("inBudget").GetBoolean(), mong.GetProperty("overBudget").GetBoolean()));
        Assert.Equal((0m, false), (cmp.Data.GetProperty("lines")[1].GetProperty("committedAmount").GetDecimal(),
            cmp.Data.GetProperty("lines")[1].GetProperty("overBudget").GetBoolean()));
        var v2 = await TenantScenario.Ok(planner.Post("/api/v1/bud/budgets", new { projectId = project, title = "Điều chỉnh",
            lines = new[] { new { costCode = "XD.MONG", description = "Phần móng", amount = 140_000_000m } } }), Created);
        Assert.Equal(2, v2.Data.GetProperty("versionNo").GetInt32());
        v2 = await TenantScenario.Ok(planner.Post($"/api/v1/bud/budgets/{v2.Id}/submit", new { rowVersion = Rv(v2) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "BUDGET", v2.Id, "APPROVE", "Đồng ý điều chỉnh"), Ok);
        Assert.Equal("SUPERSEDED", St(await TenantScenario.Ok(planner.Get($"/api/v1/bud/budgets/{v1.Id}"), Ok)));
        cmp = await TenantScenario.Ok(planner.Get($"/api/v1/bud/projects/{project}/comparison"), Ok);
        Assert.Equal((140_000_000m, true, 2), (cmp.Data.GetProperty("budgetAmount").GetDecimal(), cmp.Data.GetProperty("overBudget").GetBoolean(),
            cmp.Data.GetProperty("versionNo").GetInt32()));
        Assert.Equal("FORBIDDEN", (await buyer.Get($"/api/v1/bud/projects/{project}/comparison")).ErrorCode);

        // ------------------------------------------------------------------ automatic journal drafts from goods receipts (ADR-041)
        var accRole = await RoleAsync(t, "GL_ACC", "gl.account.view", "gl.account.manage", "gl.period.manage", "gl.journal.view", "gl.journal.create",
            "gl.postingrule.manage");
        var postRole = await RoleAsync(t, "GL_POST", "gl.account.view", "gl.journal.view", "gl.journal.post");
        var acc = await UserWithRoleAsync(t, "glauto", accRole);
        var chief = await UserWithRoleAsync(t, "glchief2", postRole);
        await acc.StepUp(TenantScenario.NewPassword);
        await chief.StepUp(TenantScenario.NewPassword);
        var material = await TenantScenario.Ok(acc.Post("/api/v1/gl/accounts", new { accountCode = "152", accountName = "Nguyên vật liệu", accountType = "ASSET",
            normalBalance = "DEBIT", requiresProject = true }), Created);
        var payable = await TenantScenario.Ok(acc.Post("/api/v1/gl/accounts", new { accountCode = "331", accountName = "Phải trả người bán", accountType = "LIABILITY",
            normalBalance = "CREDIT" }), Created);
        var month = DateTime.UtcNow.AddHours(7);
        var period = await TenantScenario.Ok(acc.Post("/api/v1/gl/periods", new { periodCode = month.ToString("yyyy-MM") }), Created);
        // No rule yet: nothing is guessed, the documents are reported.
        var run = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        Assert.Equal(0, run.Data.GetProperty("created").GetInt32());
        Assert.Contains(run.Data.GetProperty("missingRules").EnumerateArray(), m => m.GetProperty("sourceType").GetString() == "GOODS_RECEIPT"
            && m.GetProperty("documents").GetInt32() == 2 && m.GetProperty("amount").GetDecimal() == 148_000_000m);
        Assert.Equal("FORBIDDEN", (await chief.Post("/api/v1/gl/posting-rules", new { sourceType = "GOODS_RECEIPT", debitAccountId = material.Id,
            creditAccountId = payable.Id })).ErrorCode);
        var rule = await TenantScenario.Ok(acc.Post("/api/v1/gl/posting-rules", new { sourceType = "GOODS_RECEIPT", debitAccountId = material.Id,
            creditAccountId = payable.Id, description = "Nhập vật tư công trình" }), Created);
        Assert.Equal("GL_RULE_EXISTS", (await acc.Post("/api/v1/gl/posting-rules", new { sourceType = "GOODS_RECEIPT", debitAccountId = payable.Id,
            creditAccountId = material.Id })).ErrorCode);
        run = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        Assert.Equal(2, run.Data.GetProperty("created").GetInt32());
        var ids = run.Data.GetProperty("entryIds").EnumerateArray().Select(x => x.GetInt64()).ToList();
        var draft = await TenantScenario.Ok(acc.Get($"/api/v1/gl/entries/{ids[0]}"), Ok);
        Assert.Equal(("GOODS_RECEIPT", "DRAFT", 59_200_000m), (draft.Data.GetProperty("sourceType").GetString(), draft.Data.GetProperty("status").GetString(),
            draft.Data.GetProperty("totalDebit").GetDecimal()));
        Assert.Equal(project, draft.Data.GetProperty("lines")[0].GetProperty("projectId").GetInt64());
        // Idempotent: running again prepares nothing more.
        run = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        Assert.Equal((0, 2), (run.Data.GetProperty("created").GetInt32(), run.Data.GetProperty("alreadyJournalised").GetInt32()));
        // Adjustable before posting: the accountant edits the draft (here: the description and an adjusted amount), then a second person posts.
        var today = month.ToString("yyyy-MM-dd");
        object L(long a, decimal d, decimal c) => new { accountId = a, debit = d, credit = c, description = "Điều chỉnh theo hóa đơn", projectId = project };
        draft = await TenantScenario.Ok(acc.Put($"/api/v1/gl/entries/{ids[0]}", new { entryDate = today, description = "Nhập thép đợt 1 (điều chỉnh)",
            lines = new[] { L(material.Id, 59_000_000m, 0), L(payable.Id, 0, 59_000_000m) }, rowVersion = Rv(draft) }), Ok);
        Assert.Equal(("GOODS_RECEIPT", 59_000_000m), (draft.Data.GetProperty("sourceType").GetString(), draft.Data.GetProperty("totalDebit").GetDecimal()));
        draft = await TenantScenario.Ok(acc.Post($"/api/v1/gl/entries/{ids[0]}/submit", new { rowVersion = Rv(draft) }), Ok);
        draft = await TenantScenario.Ok(chief.Post($"/api/v1/gl/entries/{ids[0]}/post", new { rowVersion = Rv(draft) }), Ok);
        Assert.Equal("POSTED", draft.Data.GetProperty("status").GetString());
        // A cancelled draft frees its document: the next run prepares it again.
        var second = await TenantScenario.Ok(acc.Get($"/api/v1/gl/entries/{ids[1]}"), Ok);
        await TenantScenario.Ok(acc.Post($"/api/v1/gl/entries/{ids[1]}/cancel", new { rowVersion = Rv(second), reason = "Lập lại theo quy tắc mới" }), Ok);
        rule = await TenantScenario.Ok(acc.Post($"/api/v1/gl/posting-rules/{rule.Id}/deactivate", new { rowVersion = Rv(rule) }), Ok);
        Assert.Equal("INACTIVE", rule.Data.GetProperty("status").GetString());
        run = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        Assert.Equal((0, 1), (run.Data.GetProperty("created").GetInt32(), run.Data.GetProperty("alreadyJournalised").GetInt32()));
        await TenantScenario.Ok(acc.Post("/api/v1/gl/posting-rules", new { sourceType = "GOODS_RECEIPT", debitAccountId = material.Id, creditAccountId = payable.Id }), Created);
        run = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        Assert.Equal(1, run.Data.GetProperty("created").GetInt32());
    }
}
