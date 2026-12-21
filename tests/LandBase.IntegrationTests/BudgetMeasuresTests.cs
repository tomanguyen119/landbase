using System.Text.Json;
using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// LD-020 (BR-FIN-01 / BR-FIN-02) – one definition of the budget measures, end to end through the API and the database:
/// Budget = approved version; Committed = orders / contractor contracts in force (a CLOSED order counts only what was received); Actual = accepted
/// work or valid invoices; Paid = money out; Remaining = Budget − max(Committed, Actual). The M18 comparison, the finance project position and the
/// Report Studio view give the same figures. FIN_BUDGET_CONTROL decides what happens when a new commitment passes Budget × (1 + tolerance):
/// ALLOW, WARN (default when not configured – never refuses), REQUIRE_APPROVAL (the approver's reason), BLOCK.
/// </summary>
public sealed partial class SalesTests
{
    private sealed record Ld020(TenantScenario T, long TenantId, ApiUser Pm, ApiUser Maker, ApiUser Approver, ApiUser Buyer, ApiUser Head,
        ApiUser Planner, ApiUser BudDirector, ApiUser Supervisor, ApiUser Cfo, long Project, long Supplier);

    private async Task<Ld020> Ld020ArrangeAsync(string code)
    {
        var (t, tenantId, pm, _, _, _, maker, approver, project, _, _, _, _, _) = await ArrangeAsync(1);
        var buyerRole = await RoleAsync(t, "LD20_BUYER", "prj.project.view", "doc.document.view", "doc.document.upload", "pur.supplier.view",
            "pur.supplier.manage", "pur.request.view", "pur.request.create", "pur.order.create", "pur.receipt.manage", "pur.invoice.record",
            "pur.contract.view", "pur.contract.manage", "pur.acceptance.manage", "bud.budget.view");
        var headRole = await RoleAsync(t, "LD20_HEAD", "prj.project.view", "doc.document.view", "pur.supplier.view", "pur.request.view",
            "pur.request.approve", "pur.order.issue", "pur.invoice.review", "pur.contract.view", "pur.contract.approve", "bud.budget.view");
        var tvgsRole = await RoleAsync(t, "LD20_SUPERVISOR", "prj.project.view", "pur.contract.view", "pur.acceptance.approve");
        var budRole = await RoleAsync(t, "LD20_PLANNER", "prj.project.view", "bud.budget.view", "bud.budget.manage");
        var budHead = await RoleAsync(t, "LD20_BUD_HEAD", "prj.project.view", "bud.budget.view", "bud.budget.approve");
        var cfoRole = await RoleAsync(t, "LD20_CFO", "prj.project.view", "rpt.dashboard.view", "bud.budget.view", "fin.payment.view");
        foreach (var (wf, type, variant, role) in new[] { ("PURREQ", "PURCHASE_REQUEST", (string?)"STANDARD", headRole), ("BUDGET", "BUDGET", "STANDARD", budHead),
                     ("RULE_ACC", "BUSINESS_RULE", "ACCOUNTING", t.ApproverRoleId) })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = wf, workflowName = wf, documentType = type, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var buyer = await UserWithRoleAsync(t, "ld20buyer", buyerRole);
        var head = await UserWithRoleAsync(t, "ld20head", headRole);
        var tvgs = await UserWithRoleAsync(t, "ld20tvgs", tvgsRole);
        var planner = await UserWithRoleAsync(t, "ld20planner", budRole);
        var budDirector = await UserWithRoleAsync(t, "ld20buddir", budHead);
        var cfo = await UserWithRoleAsync(t, "ld20cfo", cfoRole);
        foreach (var u in new[] { head, tvgs, budDirector }) await u.StepUp(TenantScenario.NewPassword);
        var sup = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = $"NT-{code}", supplierName = $"Công ty Xây dựng {code}",
            taxCode = "0109997" + code.PadLeft(3, '0')[^3..] }), Created);
        return new Ld020(t, tenantId, pm, maker, approver, buyer, head, planner, budDirector, tvgs, cfo, project, sup.Id);
    }

    private static async Task Ld020BudgetAsync(Ld020 s, long project, decimal amount)
    {
        var b = await TenantScenario.Ok(s.Planner.Post("/api/v1/bud/budgets", new { projectId = project, title = "Ngân sách LD-020",
            lines = new[] { new { costCode = "XD.MONG", description = "Phần móng", amount } } }), Created);
        b = await TenantScenario.Ok(s.Planner.Post($"/api/v1/bud/budgets/{b.Id}/submit", new { rowVersion = Rv(b) }), Ok);
        await TenantScenario.Ok(ActAsync(s.BudDirector, "BUDGET", b.Id, "APPROVE", "Đồng ý"), Ok);
    }

    /// <summary>A draft contractor contract of <paramref name="value"/> (one BOQ line of 1M đ units, cost code XD.MONG).</summary>
    private static async Task<ApiUser.Result> Ld020ContractAsync(Ld020 s, long project, decimal value) =>
        await TenantScenario.Ok(s.Buyer.Post("/api/v1/pur/contracts", new { supplierId = s.Supplier, projectId = project, contractType = "CONSTRUCTION",
            priceType = "FIXED_UNIT_PRICE", title = "Thi công móng", advanceAmount = 0m, advanceRecoveryPct = 0m, retentionPct = 0m, paymentTermDays = 15,
            lines = new[] { new { itemCode = "M01", description = "Bê tông móng", unit = "m3", quantity = value / 1_000_000m, unitPrice = 1_000_000m,
                costCode = "XD.MONG" } } }), Created);

    private static async Task<long> Ld020DocAsync(Ld020 s, string title) =>
        (await TenantScenario.Ok(s.Buyer.Upload("/api/v1/doc/documents", "ld20.pdf", DocumentTests.Pdf(title),
            new Dictionary<string, string> { ["title"] = title, ["category"] = "EVIDENCE", ["confidentiality"] = "INTERNAL" }), Created)).Id;

    private static async Task<ApiUser.Result> Ld020ActivateAsync(Ld020 s, ApiUser.Result c, string? overBudgetReason = null) =>
        await s.Head.Post($"/api/v1/pur/contracts/{c.Id}/activate", new { rowVersion = Rv(c), documentId = await Ld020DocAsync(s, "Hợp đồng đã ký"),
            signedDate = Today, overBudgetReason });

    /// <summary>An approved purchase request and a DRAFT order of <paramref name="amount"/> on cost code XD.MONG.</summary>
    private static async Task<ApiUser.Result> Ld020OrderAsync(Ld020 s, long project, decimal amount)
    {
        var lines = new[] { new { description = "Cọc bê tông", unit = "lô", quantity = 1m, unitPrice = amount, costCode = "XD.MONG" } };
        var req = await TenantScenario.Ok(s.Buyer.Post("/api/v1/pur/requests", new { projectId = project, title = "Vật tư móng", lines }), Created);
        req = await TenantScenario.Ok(s.Buyer.Post($"/api/v1/pur/requests/{req.Id}/submit", new { rowVersion = Rv(req) }), Ok);
        await TenantScenario.Ok(ActAsync(s.Head, "PURCHASE_REQUEST", req.Id, "APPROVE", "Đồng ý"), Ok);
        return await TenantScenario.Ok(s.Buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = s.Supplier, lines }), Created);
    }

    private static async Task<JsonElement> Ld020CompareAsync(Ld020 s, long project) =>
        (await TenantScenario.Ok(s.Planner.Get($"/api/v1/bud/projects/{project}/comparison"), Ok)).Data;

    private static (decimal Budget, decimal Committed, decimal Actual, decimal Paid, decimal Remaining) Measures(JsonElement c) =>
        (c.GetProperty("budgetAmount").GetDecimal(), c.GetProperty("committedAmount").GetDecimal(), c.GetProperty("actualAmount").GetDecimal(),
         c.GetProperty("paidAmount").GetDecimal(), c.GetProperty("remainingAmount").GetDecimal());

    private async Task<(decimal Remaining, decimal Committed, decimal Actual)> Ld020StudioAsync(Ld020 s, long project) =>
        await db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], c => c.QuerySingleAsync<(decimal, decimal, decimal)>(
            "SELECT ISNULL(SUM(RemainingAmount), 0), ISNULL(SUM(CommittedAmount), 0), ISNULL(SUM(ActualAmount), 0) FROM rpt.vw_BudgetCommitment WHERE ProjectId = @project",
            new { project }));

    private async Task<List<string>> Ld020AuditAsync(Ld020 s, string entity, long id) =>
        await db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], async c => (await c.QueryAsync<string>(
            "SELECT Action FROM core.AuditLog WHERE EntityName = @entity AND EntityId = @id AND Action LIKE 'BUDGET%' ORDER BY Id", new { entity, id })).ToList());

    [SkippableFact]
    public async Task Ld020_budget_100_contract_60_acceptance_70_leaves_30_and_every_reader_agrees()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await Ld020ArrangeAsync("201");
        var p = s.Project;
        await Ld020BudgetAsync(s, p, 100_000_000m);
        Assert.Equal((100_000_000m, 0m, 0m, 0m, 100_000_000m), Measures(await Ld020CompareAsync(s, p)));

        // contract of 60 in force: Committed 60, nothing accepted yet ⇒ Remaining 40
        var c = await Ld020ContractAsync(s, p, 60_000_000m);
        Assert.Equal(100_000_000m, Measures(await Ld020CompareAsync(s, p)).Remaining);               // a draft commits nothing
        c = await TenantScenario.Ok(Ld020ActivateAsync(s, c), Ok);
        Assert.Equal((100_000_000m, 60_000_000m, 0m, 0m, 40_000_000m), Measures(await Ld020CompareAsync(s, p)));
        Assert.Empty(await Ld020AuditAsync(s, "pur.ContractorContract", c.Id));                       // within budget: no warning

        // the whole contract accepted (60) + 10 of accepted work invoiced outside any order / registered contract ⇒ Actual 70
        var line = c.Data.GetProperty("lines")[0].GetProperty("id").GetInt64();
        c = await TenantScenario.Ok(s.Buyer.Post($"/api/v1/pur/contracts/{c.Id}/acceptances", new { acceptanceDate = Today,
            documentId = await Ld020DocAsync(s, "Biên bản nghiệm thu"), lines = new[] { new { contractLineId = line, quantity = 60m } } }), Created);
        var acc = c.Data.GetProperty("acceptances").EnumerateArray().Last();
        await TenantScenario.Ok(s.Supervisor.Post($"/api/v1/pur/acceptances/{acc.GetProperty("id").GetInt64()}/approve",
            new { rowVersion = acc.GetProperty("rowVersion").GetString() }), Ok);
        var inv = await TenantScenario.Ok(s.Buyer.Post("/api/v1/pur/supplier-invoices", new { supplierId = s.Supplier, contractRef = "BB-PHAT-SINH-01",
            projectId = p, costCode = "XD.MONG", invoiceNo = "LD20-0001", invoiceDate = Today, amountBeforeTax = 10_000_000m, vatAmount = 1_000_000m,
            totalAmount = 11_000_000m }), Created);
        await TenantScenario.Ok(s.Head.Post($"/api/v1/pur/supplier-invoices/{inv.Id}/accept", new { rowVersion = Rv(inv) }), Ok);

        // LD-020: Budget 100, Committed 60, Actual 70 ⇒ Remaining = 100 − max(60, 70) = 30 (not 40, not 100 − 60 − 70)
        var cmp = await Ld020CompareAsync(s, p);
        Assert.Equal((100_000_000m, 60_000_000m, 70_000_000m, 0m, 30_000_000m), Measures(cmp));
        Assert.False(cmp.GetProperty("overBudget").GetBoolean());
        var mong = Assert.Single(cmp.GetProperty("lines").EnumerateArray());
        Assert.Equal(("XD.MONG", 60_000_000m, 70_000_000m, 30_000_000m, true), (mong.GetProperty("costCode").GetString(),
            mong.GetProperty("committedAmount").GetDecimal(), mong.GetProperty("actualAmount").GetDecimal(), mong.GetProperty("remainingAmount").GetDecimal(),
            mong.GetProperty("inBudget").GetBoolean()));

        // the same figures in the finance project position and in Report Studio (one definition)
        var pos = (await TenantScenario.Ok(s.Cfo.Get($"/api/v1/fin/projects/{p}/position"), Ok)).Data.GetProperty("costs");
        Assert.Equal((100_000_000m, 60_000_000m, 70_000_000m, 30_000_000m), (pos.GetProperty("budget").GetDecimal(), pos.GetProperty("committed").GetDecimal(),
            pos.GetProperty("actual").GetDecimal(), pos.GetProperty("remainingBudget").GetDecimal()));
        Assert.Equal((30_000_000m, 60_000_000m, 70_000_000m), await Ld020StudioAsync(s, p));
    }

    [SkippableFact]
    public async Task Ld020_a_purchase_order_of_20_closed_after_receiving_5_commits_5_and_an_unconfigured_rule_only_warns()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await Ld020ArrangeAsync("202");
        var p = s.Project;
        await Ld020BudgetAsync(s, p, 100_000_000m);

        var po = await Ld020OrderAsync(s, p, 20_000_000m);
        po = await TenantScenario.Ok(s.Head.Post($"/api/v1/pur/orders/{po.Id}/issue", new { rowVersion = Rv(po) }), Ok);
        Assert.Equal((100_000_000m, 20_000_000m, 0m, 0m, 80_000_000m), Measures(await Ld020CompareAsync(s, p)));
        var line = po.Data.GetProperty("lines")[0].GetProperty("id").GetInt64();
        // 1 lot of 20M: a quarter received = 5M
        po = await TenantScenario.Ok(s.Buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { lines = new[] { new { orderLineId = line, quantity = 0.25m } } }), Ok);
        Assert.Equal("PARTIALLY_RECEIVED", po.Data.GetProperty("status").GetString());
        Assert.Equal((100_000_000m, 20_000_000m, 5_000_000m, 0m, 80_000_000m), Measures(await Ld020CompareAsync(s, p)));   // still open: 20 committed
        po = await TenantScenario.Ok(s.Buyer.Post($"/api/v1/pur/orders/{po.Id}/close", new { rowVersion = Rv(po), reason = "Phần còn lại không giao" }), Ok);
        Assert.Equal("CLOSED", po.Data.GetProperty("status").GetString());
        // LD-020: a closed order commits only what was received ⇒ Committed 5, Remaining 95 – in M18, in the position and in Report Studio
        var cmp = await Ld020CompareAsync(s, p);
        Assert.Equal((100_000_000m, 5_000_000m, 5_000_000m, 0m, 95_000_000m), Measures(cmp));
        Assert.Equal(1, cmp.GetProperty("orderCount").GetInt32());
        var pos = (await TenantScenario.Ok(s.Cfo.Get($"/api/v1/fin/projects/{p}/position"), Ok)).Data.GetProperty("costs");
        Assert.Equal((5_000_000m, 95_000_000m), (pos.GetProperty("committed").GetDecimal(), pos.GetProperty("remainingBudget").GetDecimal()));
        Assert.Equal((95_000_000m, 5_000_000m, 5_000_000m), await Ld020StudioAsync(s, p));

        // FIN_BUDGET_CONTROL not configured = WARN: an order taking Committed to 125 > 100 is still issued (the behaviour before the rule existed),
        // and the overrun is recorded on the order
        var big = await Ld020OrderAsync(s, p, 120_000_000m);
        big = await TenantScenario.Ok(s.Head.Post($"/api/v1/pur/orders/{big.Id}/issue", new { rowVersion = Rv(big) }), Ok);
        Assert.Equal("ISSUED", big.Data.GetProperty("status").GetString());
        Assert.Equal(["BUDGET_WARN"], await Ld020AuditAsync(s, "pur.PurchaseOrder", big.Id));
        Assert.Empty(await Ld020AuditAsync(s, "pur.PurchaseOrder", po.Id));
        cmp = await Ld020CompareAsync(s, p);
        Assert.Equal((125_000_000m, -25_000_000m, true), (cmp.GetProperty("committedAmount").GetDecimal(), cmp.GetProperty("remainingAmount").GetDecimal(),
            cmp.GetProperty("overBudget").GetBoolean()));
    }

    [SkippableFact]
    public async Task Ld020_FIN_BUDGET_CONTROL_allow_warn_require_approval_and_block_apply_above_budget_plus_tolerance()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await Ld020ArrangeAsync("203");
        // the rule's value is checked against its schema
        Assert.Equal("RULE_SCHEMA_INVALID", (await s.Maker.Post("/api/v1/core/rules/versions", new { ruleCode = "FIN_BUDGET_CONTROL",
            scopeLegalEntityId = s.T.LegalEntityId, value = new { overBudgetAction = "STOP", tolerancePct = 5 }, legalReference = "Quy chế tài chính (test)",
            effectiveFrom = Today })).ErrorCode);
        Assert.Equal("RULE_SCHEMA_INVALID", (await s.Maker.Post("/api/v1/core/rules/versions", new { ruleCode = "FIN_BUDGET_CONTROL",
            scopeLegalEntityId = s.T.LegalEntityId, value = new { overBudgetAction = "BLOCK", tolerancePct = 101 }, legalReference = "Quy chế tài chính (test)",
            effectiveFrom = Today })).ErrorCode);

        var n = 0;
        foreach (var action in new[] { "ALLOW", "WARN", "REQUIRE_APPROVAL", "BLOCK" })
        {
            // one project per action, its own approved rule version (project scope): budget 100, tolerance 10 % ⇒ limit 110
            var project = (await TenantScenario.Ok(s.Pm.Post("/api/v1/prj/projects", new { projectCode = $"LD20{++n}", projectName = $"Dự án LD-020 {action}",
                projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
            await Ld020BudgetAsync(s, project, 100_000_000m);
            var v = await TenantScenario.Ok(s.Maker.Post("/api/v1/core/rules/versions", new { ruleCode = "FIN_BUDGET_CONTROL", scopeLegalEntityId = s.T.LegalEntityId,
                scopeProjectId = project, value = new { overBudgetAction = action, tolerancePct = 10 }, legalReference = "Quy chế tài chính (test)",
                effectiveFrom = Today }), Created);
            await TenantScenario.Ok(s.Maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
            await TenantScenario.Ok(s.Approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);

            // 105 ≤ 110: within the tolerance – goes through whatever the action, nothing recorded
            var first = await TenantScenario.Ok(Ld020ActivateAsync(s, await Ld020ContractAsync(s, project, 105_000_000m)), Ok);
            Assert.Empty(await Ld020AuditAsync(s, "pur.ContractorContract", first.Id));

            // + 10 = 115 > 110: the action of the rule applies – to a contract put in force and to an order issued
            var second = await Ld020ContractAsync(s, project, 10_000_000m);
            var order = await Ld020OrderAsync(s, project, 10_000_000m);
            var activated = await Ld020ActivateAsync(s, second);
            var issued = await s.Head.Post($"/api/v1/pur/orders/{order.Id}/issue", new { rowVersion = Rv(order) });
            switch (action)
            {
                case "ALLOW":
                    Assert.Equal((Ok, Ok), (activated.Status, issued.Status));
                    Assert.Empty(await Ld020AuditAsync(s, "pur.ContractorContract", second.Id));
                    Assert.Empty(await Ld020AuditAsync(s, "pur.PurchaseOrder", order.Id));
                    break;
                case "WARN":
                    Assert.Equal((Ok, Ok), (activated.Status, issued.Status));
                    Assert.Equal(["BUDGET_WARN"], await Ld020AuditAsync(s, "pur.ContractorContract", second.Id));
                    Assert.Equal(["BUDGET_WARN"], await Ld020AuditAsync(s, "pur.PurchaseOrder", order.Id));
                    break;
                case "REQUIRE_APPROVAL":
                    Assert.Equal("BUD_OVER_BUDGET_APPROVAL_REQUIRED", activated.ErrorCode);
                    Assert.Equal("BUD_OVER_BUDGET_APPROVAL_REQUIRED", issued.ErrorCode);
                    Assert.Equal("DRAFT", (await TenantScenario.Ok(s.Buyer.Get($"/api/v1/pur/contracts/{second.Id}"), Ok)).Data.GetProperty("status").GetString());
                    // the approver approves the overrun explicitly, with a reason, on the same action
                    await TenantScenario.Ok(Ld020ActivateAsync(s, second, "Phát sinh gia cố móng theo yêu cầu thiết kế"), Ok);
                    await TenantScenario.Ok(s.Head.Post($"/api/v1/pur/orders/{order.Id}/issue", new { rowVersion = Rv(order),
                        overBudgetReason = "Vật tư bổ sung đã được giám đốc dự án chấp thuận" }), Ok);
                    Assert.Equal(["BUDGET_OVERRUN_APPROVED"], await Ld020AuditAsync(s, "pur.ContractorContract", second.Id));
                    Assert.Equal(["BUDGET_OVERRUN_APPROVED"], await Ld020AuditAsync(s, "pur.PurchaseOrder", order.Id));
                    break;
                case "BLOCK":
                    Assert.Equal("BUD_OVER_BUDGET", activated.ErrorCode);
                    Assert.Equal("BUD_OVER_BUDGET", issued.ErrorCode);
                    // a reason does not lift a block; nothing was committed
                    Assert.Equal("BUD_OVER_BUDGET", (await s.Head.Post($"/api/v1/pur/orders/{order.Id}/issue", new { rowVersion = Rv(order),
                        overBudgetReason = "Xin vượt ngân sách" })).ErrorCode);
                    Assert.Equal(105_000_000m, Measures(await Ld020CompareAsync(s, project)).Committed);
                    Assert.Empty(await Ld020AuditAsync(s, "pur.PurchaseOrder", order.Id));
                    break;
            }
        }
    }

    [SkippableFact]
    public async Task Ld020_FIN_BUDGET_CONTROL_is_serialised_per_project_so_two_concurrent_commitments_cannot_both_pass_a_block()
    {
        Skip.IfNot(db.Available, Skip_);
        var s = await Ld020ArrangeAsync("204");
        var p = s.Project;
        await Ld020BudgetAsync(s, p, 100_000_000m);
        var v = await TenantScenario.Ok(s.Maker.Post("/api/v1/core/rules/versions", new { ruleCode = "FIN_BUDGET_CONTROL", scopeLegalEntityId = s.T.LegalEntityId,
            scopeProjectId = p, value = new { overBudgetAction = "BLOCK", tolerancePct = 0 }, legalReference = "Quy chế tài chính (test)",
            effectiveFrom = Today }), Created);
        await TenantScenario.Ok(s.Maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(s.Approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);

        // Two orders of 60 against a budget of 100: each one alone fits, both together (120) do not. Exactly one may be issued – whichever gets the
        // project's budget lock first; the other then reads the first one's commitment and is refused.
        var a = await Ld020OrderAsync(s, p, 60_000_000m);
        var b = await Ld020OrderAsync(s, p, 60_000_000m);
        var race = await RaceOnBudgetLockAsync(s, p,
            () => s.Head.Post($"/api/v1/pur/orders/{a.Id}/issue", new { rowVersion = Rv(a) }),
            () => s.Head.Post($"/api/v1/pur/orders/{b.Id}/issue", new { rowVersion = Rv(b) }));
        AssertOneCommitmentPassed(race);
        var loserId = race[0].Status == Ok ? b.Id : a.Id;
        Assert.Equal("DRAFT", (await TenantScenario.Ok(s.Buyer.Get($"/api/v1/pur/orders/{loserId}"), Ok)).Data.GetProperty("status").GetString());
        Assert.Equal(60_000_000m, Measures(await Ld020CompareAsync(s, p)).Committed);

        // The lock is per project, not per document type: an order and a contract put in force together (30 each, 40 left) – one passes.
        var o = await Ld020OrderAsync(s, p, 30_000_000m);
        var c = await Ld020ContractAsync(s, p, 30_000_000m);
        var doc = await Ld020DocAsync(s, "Hợp đồng đã ký");
        AssertOneCommitmentPassed(await RaceOnBudgetLockAsync(s, p,
            () => s.Head.Post($"/api/v1/pur/contracts/{c.Id}/activate", new { rowVersion = Rv(c), documentId = doc, signedDate = Today }),
            () => s.Head.Post($"/api/v1/pur/orders/{o.Id}/issue", new { rowVersion = Rv(o) })));
        Assert.Equal(90_000_000m, Measures(await Ld020CompareAsync(s, p)).Committed);
    }

    /// <summary>
    /// Makes two requests really overlap: the test holds the project's budget lock (bud.budget-control.{tenant}.{project}) from its own connection,
    /// starts both, checks that both are waiting for it (neither has answered), then lets them go together. Without the serialisation in
    /// FIN_BUDGET_CONTROL both would answer while the lock is held and both would read the same Committed.
    /// </summary>
    private async Task<ApiUser.Result[]> RaceOnBudgetLockAsync(Ld020 s, long project, Func<Task<ApiUser.Result>> first, Func<Task<ApiUser.Result>> second) =>
        await db.AsTenantAdminAsync(s.TenantId, [s.T.LegalEntityId], async conn =>
        {
            var res = $"bud.budget-control.{s.TenantId}.{project}";
            Assert.True(await conn.ExecuteScalarAsync<int>("""
                DECLARE @r int;
                EXEC @r = sys.sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 5000;
                SELECT @r;
                """, new { res }) >= 0);
            Task<ApiUser.Result[]> both;
            try
            {
                both = Task.WhenAll(Task.Run(first), Task.Run(second));
                await Task.Delay(TimeSpan.FromSeconds(2));
                Assert.False(both.IsCompleted, "Both commitments must wait for the project's budget lock.");
            }
            finally
            {
                await conn.ExecuteAsync("EXEC sys.sp_releaseapplock @Resource = @res, @LockOwner = 'Session';", new { res });
            }
            return await both;
        });

    /// <summary>
    /// Exactly one of two racing commitments goes through; which one is not asserted (both orderings are legitimate). The loser is refused by the
    /// budget check (it saw the winner's commitment); under heavy load its wait for the project lock may instead end in 409 CONCURRENCY_CONFLICT –
    /// also a refusal, the user retries.
    /// </summary>
    private static void AssertOneCommitmentPassed(ApiUser.Result[] race)
    {
        Assert.Single(race, r => r.Status == Ok);
        var lost = Assert.Single(race, r => r.Status != Ok);
        Assert.Contains(lost.ErrorCode, new[] { "BUD_OVER_BUDGET", "CONCURRENCY_CONFLICT" });
    }
}
