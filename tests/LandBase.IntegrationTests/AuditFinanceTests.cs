using System.Text.Json;
using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// A06 audit (ADR-117) – the figures a developer must never mix, proven with numbers on one project, end to end through the API:
/// a deposit is cash, not revenue; signing a contract creates the receivable schedule and contract value, not revenue; money waiting on a receipt does
/// not reduce receivables until it is allocated; accounting revenue comes only from POSTED ledger lines on accounts declared REVENUE (a posting rule
/// that would credit every receipt to revenue needs the chief accountant's explicit confirmation); budget remaining = budget − max(committed, actual)
/// (LD-020, the M18 definition) and money paid is a separate figure. Each part of the project finance position follows its own source permission.
/// </summary>
public sealed partial class SalesTests
{
    private static decimal D(JsonElement e, string part, string field) => e.GetProperty(part).GetProperty(field).GetDecimal();

    [SkippableFact]
    public async Task Audit_finance_deposit_is_cash_not_revenue_signing_creates_receivables_not_revenue_and_allocation_reduces_outstanding()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, project, tower, units, planId, custA, _) = await ArrangeAsync(1);
        var p1 = units[0];
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        // a long scenario on a shared machine: step-up is refreshed right before each sensitive action (it expires after a few minutes)
        static Task Fresh(ApiUser u) => u.StepUp(TenantScenario.NewPassword);
        await Fresh(t.Admin);
        await Fresh(t.Admin2);

        var accountingRole = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm", "col.receipt.allocate");
        var cfoRole = await RoleAsync(t, "CFO_VIEW", "prj.project.view", "rpt.dashboard.view", "ctr.contract.view", "col.schedule.view", "pay.receipt.view",
            "gl.journal.view", "bud.budget.view", "fin.payment.view", "fin.cash.view");
        var narrowRole = await RoleAsync(t, "CASH_ONLY", "prj.project.view", "rpt.dashboard.view", "pay.receipt.view");
        var noDashRole = await RoleAsync(t, "NO_DASH", "prj.project.view", "pay.receipt.view", "ctr.contract.view");
        var glRole = await RoleAsync(t, "GL_ACC", "gl.account.view", "gl.account.manage", "gl.period.manage", "gl.journal.view", "gl.journal.create",
            "gl.postingrule.manage", "prj.project.view");
        var glChiefRole = await RoleAsync(t, "GL_CHIEF", "gl.account.view", "gl.journal.view", "gl.journal.post");
        var legalRole = await RoleAsync(t, "LEGAL", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.template.manage", "ctr.contract.view", "ctr.contract.check", "ctr.contract.legalreview");
        var legalHeadRole = await RoleAsync(t, "LEGAL_HEAD", "prj.project.view", "ctr.template.view", "ctr.template.approve", "ctr.contract.view",
            "ctr.contract.approve");
        var clerkRole = await RoleAsync(t, "CONTRACT_ADMIN", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.contract.view", "ctr.contract.create", "ctr.contract.check", "ctr.contract.sign.record", "col.schedule.view");
        var verifierRole = await RoleAsync(t, "CONTRACT_VERIFIER", "prj.project.view", "sal.transaction.view", "ctr.contract.view",
            "ctr.contract.sign.record", "ctr.contract.sign.verify", "col.schedule.view");
        var authRole = await RoleAsync(t, "SIGNING_ADMIN", "core.signingauthority.view", "core.signingauthority.manage", "doc.document.view",
            "doc.document.upload");
        foreach (var (code, wfType, role) in new[] { ("TPL", "CONTRACT_TEMPLATE", legalHeadRole), ("HDMB", "SALE_CONTRACT", legalHeadRole) })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType,
                variant = "STANDARD", priority = 0,
                steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }), Created);
        var cashier = await UserWithRoleAsync(t, "cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "accountant", accountingRole);
        var cfo = await UserWithRoleAsync(t, "cfo", cfoRole);
        var narrow = await UserWithRoleAsync(t, "cashonly", narrowRole);
        var noDash = await UserWithRoleAsync(t, "nodash", noDashRole);
        var gl = await UserWithRoleAsync(t, "glacc", glRole);
        var glChief = await UserWithRoleAsync(t, "glchief", glChiefRole);
        var legal = await UserWithRoleAsync(t, "legal", legalRole);
        var legalHead = await UserWithRoleAsync(t, "legalhead", legalHeadRole);
        var clerk = await UserWithRoleAsync(t, "clerk", clerkRole);
        var verifier = await UserWithRoleAsync(t, "verifier", verifierRole);
        var auth1 = await UserWithRoleAsync(t, "sigadmin1", authRole);
        var auth2 = await UserWithRoleAsync(t, "sigadmin2", authRole);
        async Task<long> UserId(ApiUser u) => (await u.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        async Task<long> Upload(ApiUser u, string title, string category) =>
            (await TenantScenario.Ok(u.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
                new Dictionary<string, string> { ["title"] = title, ["category"] = category, ["confidentiality"] = "INTERNAL" }), Created)).Id;
        async Task<JsonElement> Position(ApiUser? u = null) =>
            (await TenantScenario.Ok((u ?? cfo).Get($"/api/v1/fin/projects/{project}/position"), Ok)).Data;

        // ------------------------------------------------------------------ AUD06-01 baseline: nothing anywhere
        var pos = await Position();
        Assert.Equal((0m, 0m, 0m, 0m), (D(pos, "contracts", "signedValueIncVat"), D(pos, "receivables", "outstanding"), D(pos, "cashIn", "confirmed"),
            D(pos, "revenue", "recognised")));
        Assert.Equal(0, pos.GetProperty("hiddenCount").GetInt32());
        Assert.NotEmpty(pos.GetProperty("notAvailable").EnumerateArray());
        Assert.Equal("FORBIDDEN", (await noDash.Get($"/api/v1/fin/projects/{project}/position")).ErrorCode);
        Assert.Equal("NOT_FOUND", (await cfo.Get("/api/v1/fin/projects/999999999/position")).ErrorCode);

        // ------------------------------------------------------------------ AUD06-02 a deposit of 300M, confirmed by a second person: cash, not revenue
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = planId, customerId = custA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        await Fresh(sales);
        await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var receipt = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 300_000_000m, bankReference = "FT26AUD601" }), Created);
        pos = await Position();
        Assert.Equal((0m, 1, 300_000_000m), (D(pos, "cashIn", "confirmed"), pos.GetProperty("cashIn").GetProperty("pendingReceipts").GetInt32(),
            D(pos, "cashIn", "pending")));   // recorded, not confirmed: not money received yet
        await Fresh(accountant);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{receipt.Id}/confirm"), Ok);
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));
        pos = await Position();
        Assert.Equal((300_000_000m, 300_000_000m, 300_000_000m, 0m), (D(pos, "cashIn", "confirmed"), D(pos, "cashIn", "allocated"),
            D(pos, "cashIn", "depositAllocated"), D(pos, "cashIn", "unallocated")));
        Assert.Equal((0, 0m), (pos.GetProperty("contracts").GetProperty("signedCount").GetInt32(), D(pos, "contracts", "signedValueIncVat")));
        Assert.Equal((300_000_000m, 300_000_000m, 0m), (D(pos, "receivables", "scheduled"), D(pos, "receivables", "collected"),
            D(pos, "receivables", "outstanding")));
        Assert.Equal((0m, 0m), (D(pos, "revenue", "recognised"), D(pos, "revenue", "notPostedYet")));
        // the same money in the actual cash flow (fin.cash.view) – cash in, not revenue
        var pa = await TenantScenario.Ok(cfo.Get($"/api/v1/rpt/cash-flow/plan-actual?projectId={project}"), Ok);
        Assert.Equal(300_000_000m, pa.Data.GetProperty("months").EnumerateArray()
            .Single(m => m.GetProperty("month").GetString() == BusinessToday.ToString("yyyy-MM")).GetProperty("actualIn").GetDecimal());

        // ------------------------------------------------------------------ AUD06-03 ledger: crediting every receipt to revenue needs explicit confirmation
        await Fresh(gl);
        var bank = await TenantScenario.Ok(gl.Post("/api/v1/gl/accounts", new { accountCode = "1121", accountName = "Tiền gửi VND", accountType = "ASSET",
            normalBalance = "DEBIT" }), Created);
        var advance = await TenantScenario.Ok(gl.Post("/api/v1/gl/accounts", new { accountCode = "131KH", accountName = "Người mua trả tiền trước",
            accountType = "LIABILITY", normalBalance = "CREDIT" }), Created);
        var revenue = await TenantScenario.Ok(gl.Post("/api/v1/gl/accounts", new { accountCode = "5117", accountName = "Doanh thu kinh doanh BĐS",
            accountType = "REVENUE", normalBalance = "CREDIT" }), Created);
        var period = await TenantScenario.Ok(gl.Post("/api/v1/gl/periods", new { periodCode = BusinessToday.ToString("yyyy-MM") }), Created);
        var asRevenue = await gl.Post("/api/v1/gl/posting-rules", new { sourceType = "RECEIPT", debitAccountId = bank.Id, creditAccountId = revenue.Id });
        Assert.Equal("GL_RULE_CUSTOMER_MONEY_AS_REVENUE", asRevenue.ErrorCode);
        Assert.Equal("GL_RULE_CUSTOMER_MONEY_AS_REVENUE", (await gl.Post("/api/v1/gl/posting-rules", new { sourceType = "CUSTOMER_REFUND",
            debitAccountId = revenue.Id, creditAccountId = bank.Id })).ErrorCode);
        Assert.Empty((await TenantScenario.Ok(gl.Get("/api/v1/gl/posting-rules"), Ok)).Data.EnumerateArray());
        await TenantScenario.Ok(gl.Post("/api/v1/gl/posting-rules", new { sourceType = "RECEIPT", debitAccountId = bank.Id, creditAccountId = advance.Id,
            description = "Tiền khách trả trước" }), Created);
        var run = await TenantScenario.Ok(gl.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        var draftId = Assert.Single(run.Data.GetProperty("entryIds").EnumerateArray()).GetInt64();
        var draft = await TenantScenario.Ok(gl.Post($"/api/v1/gl/entries/{draftId}/submit", new { rowVersion = Rv(await TenantScenario.Ok(gl.Get($"/api/v1/gl/entries/{draftId}"), Ok)) }), Ok);
        await Fresh(glChief);
        await TenantScenario.Ok(glChief.Post($"/api/v1/gl/entries/{draftId}/post", new { rowVersion = Rv(draft) }), Ok);
        pos = await Position();
        Assert.Equal((0m, 0), (D(pos, "revenue", "recognised"), pos.GetProperty("revenue").GetProperty("postedEntries").GetInt32()));   // 131, not 511
        Assert.Equal(1, pos.GetProperty("revenue").GetProperty("revenueAccounts").GetInt32());
        // a manual revenue entry: a draft is shown apart and never counted; once posted by a second person it is revenue
        object Line(long account, decimal debit, decimal credit) => new { accountId = account, debit, credit, description = (string?)null, projectId = project };
        var manual = await TenantScenario.Ok(gl.Post("/api/v1/gl/entries", new { entryDate = Today, description = "Ghi nhận doanh thu (kiểm thử)",
            lines = new[] { Line(advance.Id, 5_000_000, 0), Line(revenue.Id, 0, 5_000_000) } }), Created);
        pos = await Position();
        Assert.Equal((0m, 5_000_000m), (D(pos, "revenue", "recognised"), D(pos, "revenue", "notPostedYet")));
        manual = await TenantScenario.Ok(gl.Post($"/api/v1/gl/entries/{manual.Id}/submit", new { rowVersion = Rv(manual) }), Ok);
        await Fresh(glChief);
        await TenantScenario.Ok(glChief.Post($"/api/v1/gl/entries/{manual.Id}/post", new { rowVersion = Rv(manual) }), Ok);
        pos = await Position();
        Assert.Equal((5_000_000m, 0m), (D(pos, "revenue", "recognised"), D(pos, "revenue", "notPostedYet")));
        Assert.Equal(300_000_000m, D(pos, "cashIn", "confirmed"));   // the ledger entry moved no customer money

        // ------------------------------------------------------------------ AUD06-04 the contract is signed: contract value and receivables, still no revenue
        var tplDoc = await Upload(legal, "Mau HDMB A06", "TEMPLATE");
        var tpl = await TenantScenario.Ok(legal.Post("/api/v1/ctr/templates", new { legalEntityId = t.LegalEntityId, templateCode = "HDMB-A06",
            templateName = "Hợp đồng mua bán căn hộ", contractKind = "SALE_APARTMENT", documentId = tplDoc, effectiveFrom = Today }), Created);
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{tpl.Id}/submit", new { rowVersion = Rv(tpl) }), Ok);
        await Fresh(legalHead);
        await TenantScenario.Ok(ActAsync(legalHead, "CONTRACT_TEMPLATE", tpl.Id, "APPROVE"), Ok);
        await Fresh(approver);
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_OFFSET", new { offsetInto = "PRINCIPAL_IN_SEQUENCE" });
        var contractDoc = await Upload(clerk, "HDMB A06 v1", "CONTRACT");
        var c = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/contracts", new { transactionId = tx, templateId = tpl.Id, documentId = contractDoc,
            signerUserId = await UserId(director), expectedSignDate = BusinessToday.AddDays(2).ToString("yyyy-MM-dd") }), Created);
        var incVat = c.Data.GetProperty("contractValueIncVat").GetDecimal();
        var exVat = c.Data.GetProperty("contractValueExVat").GetDecimal();
        pos = await Position();
        Assert.Equal((0, 1, incVat, 0m), (pos.GetProperty("contracts").GetProperty("signedCount").GetInt32(),
            pos.GetProperty("contracts").GetProperty("inProgressCount").GetInt32(), D(pos, "contracts", "inProgressValueIncVat"),
            D(pos, "contracts", "signedValueIncVat")));   // a draft is not a signed contract
        await Fresh(auth1);
        await Fresh(auth2);
        var authDoc = await Upload(auth1, "Giay uy quyen A06", "LEGAL");
        var sa = await TenantScenario.Ok(auth1.Post("/api/v1/core/signing-authorities", new { legalEntityId = t.LegalEntityId, userId = await UserId(director),
            documentScope = "SALE_CONTRACT", maxAmount = 10_000_000_000m, authorizationDocNo = "UQ-A06", documentId = authDoc, validFrom = Today }), Created);
        await TenantScenario.Ok(auth2.Post($"/api/v1/core/signing-authorities/{sa.Id}/approve"), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "CONTRACT");
        var inReview = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{c.Id}/checks/run", new { rowVersion = Rv(c), submitForReview = true }), Ok);
        Assert.Equal("LEGAL_REVIEW", Status(inReview));
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/contracts/{c.Id}/legal-review", new { rowVersion = Rv(inReview), decision = "APPROVE",
            note = "Đã đối chiếu giấy tờ gốc của khách." }), Ok);
        await Fresh(legalHead);
        await TenantScenario.Ok(ActAsync(legalHead, "SALE_CONTRACT", c.Id, "APPROVE", "Đồng ý ký"), Ok);
        var approved = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{c.Id}"), Ok);
        var scan = await Upload(clerk, "HDMB A06 da ky", "CONTRACT");
        var recorded = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{c.Id}/record-signed", new { rowVersion = Rv(approved), signedDate = Today,
            signedDocumentId = scan }), Ok);
        await Fresh(verifier);
        Assert.Equal("SIGNED", Status(await TenantScenario.Ok(verifier.Post($"/api/v1/ctr/contracts/{c.Id}/verify-signed", new { rowVersion = Rv(recorded) }), Ok)));

        pos = await Position();
        Assert.Equal((1, exVat, incVat), (pos.GetProperty("contracts").GetProperty("signedCount").GetInt32(), D(pos, "contracts", "signedValueExVat"),
            D(pos, "contracts", "signedValueIncVat")));
        // the schedule is the contract value (deposit carried over), what is still owed = contract value − money collected
        Assert.Equal((incVat, 300_000_000m, incVat - 300_000_000m), (D(pos, "receivables", "scheduled"), D(pos, "receivables", "collected"),
            D(pos, "receivables", "outstanding")));
        var r = pos.GetProperty("receivables");
        Assert.Equal(D(pos, "receivables", "outstanding"), D(pos, "receivables", "notDue") + D(pos, "receivables", "noDueDate")
            + D(pos, "receivables", "dueInGrace") + D(pos, "receivables", "overdue"));
        Assert.True(r.GetProperty("dueInGrace").GetDecimal() > 0);   // the ON_SIGNING instalment is due today
        Assert.Equal(5_000_000m, D(pos, "revenue", "recognised"));   // unchanged by the signature
        Assert.Equal(300_000_000m, D(pos, "cashIn", "confirmed"));    // unchanged by the signature
        // the executive dashboard says the same: contract value is "doanh số ký", cash is "tiền thực thu" – two figures, never added
        var kpis = (await TenantScenario.Ok(cfo.Get($"/api/v1/rpt/dashboard?projectId={project}"), Ok)).Data.GetProperty("kpis").EnumerateArray()
            .ToDictionary(k => k.GetProperty("code").GetString()!, k => k);
        Assert.Equal(exVat, kpis["SAL_CONTRACT_VALUE"].GetProperty("value").GetDecimal());
        Assert.False(kpis.ContainsKey("FIN_REV_RECOGNIZED"));

        // ------------------------------------------------------------------ AUD06-05 a partial payment: waiting money does not reduce receivables until allocated
        var onSigning = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0].GetProperty("installments")
            .EnumerateArray().Single(x => x.GetProperty("triggerType").GetString() == "ON_SIGNING");
        var onSigningId = onSigning.GetProperty("id").GetInt64();
        Assert.True(onSigning.GetProperty("amountDue").GetDecimal() > 100_000_000m);
        var second = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 100_000_000m, bankReference = "FT26AUD602" }), Created);
        await Fresh(accountant);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{second.Id}/confirm"), Ok);   // no COL_ALLOCATION_ORDER: the money waits (BQ-63)
        pos = await Position();
        Assert.Equal((400_000_000m, 100_000_000m), (D(pos, "cashIn", "confirmed"), D(pos, "cashIn", "unallocated")));
        Assert.Equal(incVat - 300_000_000m, D(pos, "receivables", "outstanding"));
        await TenantScenario.Ok(cashier.Post($"/api/v1/pay/receipts/{second.Id}/allocations", new { lines = new[] { new { installmentId = onSigningId,
            amount = 100_000_000m } }, note = "Khách nộp một phần đợt ký HĐ" }), Ok);
        pos = await Position();
        Assert.Equal((400_000_000m, 0m, 400_000_000m), (D(pos, "cashIn", "confirmed"), D(pos, "cashIn", "unallocated"), D(pos, "cashIn", "allocated")));
        Assert.Equal((400_000_000m, incVat - 400_000_000m), (D(pos, "receivables", "collected"), D(pos, "receivables", "outstanding")));
        Assert.Equal(D(pos, "receivables", "scheduled"), D(pos, "receivables", "collected") + D(pos, "receivables", "waived")
            + D(pos, "receivables", "outstanding"));
        Assert.Equal(5_000_000m, D(pos, "revenue", "recognised"));
        var inst = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0].GetProperty("installments")
            .EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == onSigningId);
        Assert.Equal(("PARTIALLY_PAID", 100_000_000m), (inst.GetProperty("status").GetString(), inst.GetProperty("amountPaid").GetDecimal()));

        // ------------------------------------------------------------------ AUD06-06 each part follows its source permission
        var limited = await Position(narrow);
        Assert.Equal(400_000_000m, D(limited, "cashIn", "confirmed"));
        foreach (var part in new[] { "contracts", "receivables", "revenue", "costs" })
            Assert.Equal(JsonValueKind.Null, limited.GetProperty(part).ValueKind);
        Assert.Equal(5, limited.GetProperty("hiddenCount").GetInt32());   // contracts, schedules, ledger, budget, payments
    }

    [SkippableFact]
    public async Task Audit_finance_budget_remaining_is_budget_minus_committed_and_paid_cost_is_a_separate_figure()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var buyerRole = await RoleAsync(t, "BUYER", "prj.project.view", "pur.supplier.view", "pur.supplier.manage", "pur.supplier.bank.request",
            "pur.request.view", "pur.request.create", "pur.order.create", "pur.receipt.manage", "pur.invoice.record");
        var headRole = await RoleAsync(t, "BUY_HEAD", "prj.project.view", "pur.supplier.view", "pur.request.view", "pur.request.approve", "pur.order.issue",
            "pur.supplier.bank.approve", "pur.invoice.review");
        var budRole = await RoleAsync(t, "BUD_PLANNER", "prj.project.view", "bud.budget.view", "bud.budget.manage");
        var budHead = await RoleAsync(t, "BUD_HEAD", "prj.project.view", "bud.budget.view", "bud.budget.approve");
        var accRole = await RoleAsync(t, "AP_ACC", "prj.project.view", "pur.supplier.view", "fin.payable.view", "fin.payment.view", "fin.payment.request",
            "fin.cash.view", "fin.cash.manage");
        var chiefRole = await RoleAsync(t, "AP_CHIEF", "prj.project.view", "fin.payment.view", "fin.payment.approve", "fin.payment.execute", "fin.cash.view");
        var cfoRole = await RoleAsync(t, "CFO_VIEW", "prj.project.view", "rpt.dashboard.view", "bud.budget.view", "fin.payment.view");
        foreach (var (code, type, role) in new[] { ("PURREQ", "PURCHASE_REQUEST", headRole), ("BUDGET", "BUDGET", budHead), ("PAYREQ", "PAYMENT_REQUEST", chiefRole) })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = type,
                variant = "STANDARD", priority = 0,
                steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }), Created);
        var buyer = await UserWithRoleAsync(t, "buyer", buyerRole);
        var head = await UserWithRoleAsync(t, "buyhead", headRole);
        var planner = await UserWithRoleAsync(t, "planner", budRole);
        var budDirector = await UserWithRoleAsync(t, "buddirector", budHead);
        var acc = await UserWithRoleAsync(t, "apacc", accRole);
        var chief = await UserWithRoleAsync(t, "apchief", chiefRole);
        var cfo = await UserWithRoleAsync(t, "cfo", cfoRole);
        foreach (var u in new[] { head, acc, chief, budDirector }) await u.StepUp(TenantScenario.NewPassword);
        async Task<JsonElement> Position() => (await TenantScenario.Ok(cfo.Get($"/api/v1/fin/projects/{project}/position"), Ok)).Data;

        // ------------------------------------------------------------------ AUD06-07 approved budget 200M on one cost code
        var b = await TenantScenario.Ok(planner.Post("/api/v1/bud/budgets", new { projectId = project, title = "Ngân sách móng",
            lines = new[] { new { costCode = "XD.MONG", description = "Phần móng", amount = 200_000_000m } } }), Created);
        b = await TenantScenario.Ok(planner.Post($"/api/v1/bud/budgets/{b.Id}/submit", new { rowVersion = Rv(b) }), Ok);
        await TenantScenario.Ok(ActAsync(budDirector, "BUDGET", b.Id, "APPROVE", "Đồng ý"), Ok);
        var pos = await Position();
        Assert.Equal((200_000_000m, 0m, 200_000_000m), (D(pos, "costs", "budget"), D(pos, "costs", "committed"), D(pos, "costs", "remainingBudget")));
        Assert.Equal(JsonValueKind.Null, pos.GetProperty("contracts").ValueKind);   // no ctr.contract.view

        // ------------------------------------------------------------------ an order of 100M issued: committed, nothing paid yet
        var sup = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCC-A06", supplierName = "Công ty Xây lắp A06",
            taxCode = "0109992006" }), Created);
        var req = await TenantScenario.Ok(buyer.Post("/api/v1/pur/requests", new { projectId = project, title = "Thi công móng",
            lines = new[] { new { description = "Cọc", unit = "cái", quantity = 10m, unitPrice = 10_000_000m } } }), Created);
        req = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/requests/{req.Id}/submit", new { rowVersion = Rv(req) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "PURCHASE_REQUEST", req.Id, "APPROVE", "Đồng ý"), Ok);
        var po = await TenantScenario.Ok(buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = sup.Id, vatAmount = 10_000_000m,
            lines = new[] { new { description = "Cọc", unit = "cái", quantity = 10m, unitPrice = 10_000_000m, costCode = "XD.MONG" } } }), Created);
        po = await TenantScenario.Ok(head.Post($"/api/v1/pur/orders/{po.Id}/issue", new { rowVersion = Rv(po) }), Ok);
        pos = await Position();
        Assert.Equal((100_000_000m, 0m, 100_000_000m, 0m), (D(pos, "costs", "committed"), D(pos, "costs", "received"), D(pos, "costs", "remainingBudget"),
            D(pos, "costs", "paidToSuppliers")));
        var cmp = await TenantScenario.Ok(planner.Get($"/api/v1/bud/projects/{project}/comparison"), Ok);
        Assert.Equal((D(pos, "costs", "committed"), D(pos, "costs", "remainingBudget")),
            (cmp.Data.GetProperty("committedAmount").GetDecimal(), cmp.Data.GetProperty("remainingAmount").GetDecimal()));   // same M18 definition

        // ------------------------------------------------------------------ AUD06-08 half delivered, invoiced and paid: cost incurred ≠ cost paid ≠ committed
        var poLine = po.Data.GetProperty("lines")[0].GetProperty("id").GetInt64();
        await TenantScenario.Ok(buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { lines = new[] { new { orderLineId = poLine, quantity = 5m } } }), Ok);
        var inv = await TenantScenario.Ok(buyer.Post("/api/v1/pur/supplier-invoices", new { supplierId = sup.Id, orderId = po.Id, invoiceNo = "A06-0001",
            invoiceDate = Today, amountBeforeTax = 50_000_000m, vatAmount = 5_000_000m, totalAmount = 55_000_000m }), Created);
        await TenantScenario.Ok(head.Post($"/api/v1/pur/supplier-invoices/{inv.Id}/accept", new { rowVersion = Rv(inv) }), Ok);
        var change = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/suppliers/{sup.Id}/bank-changes", new { bankName = "Vietcombank",
            bankAccountNo = "0011001236006", bankAccountName = "CONG TY XAY LAP A06", reason = "Công văn của nhà cung cấp" }), Created);
        await TenantScenario.Ok(head.Post($"/api/v1/pur/supplier-bank-changes/{change.Id}/approve"), Ok);
        var pr = await TenantScenario.Ok(acc.Post("/api/v1/fin/payment-requests", new { payeeType = "SUPPLIER", supplierId = sup.Id, purpose = "Thanh toán HĐ A06-0001",
            method = "BANK_TRANSFER", payeeBankAccountNo = "0011001236006", allocations = new[] { new { invoiceId = inv.Id, amount = 55_000_000m } } }), Created);
        pr = await TenantScenario.Ok(acc.Post($"/api/v1/fin/payment-requests/{pr.Id}/submit", new { rowVersion = Rv(pr) }), Ok);
        await TenantScenario.Ok(ActAsync(chief, "PAYMENT_REQUEST", pr.Id, "APPROVE", "Đồng ý chi"), Ok);
        pr = await TenantScenario.Ok(acc.Get($"/api/v1/fin/payment-requests/{pr.Id}"), Ok);
        var bankAcc = await TenantScenario.Ok(acc.Post("/api/v1/fin/cash-accounts", new { accountCode = "TGNH-A06", accountName = "TGNH A06", kind = "BANK",
            bankName = "Vietcombank", bankAccountNo = "0071000126006", openingBalance = 500_000_000m, openingDate = Today }), Created);
        await TenantScenario.Ok(chief.Post($"/api/v1/fin/payment-requests/{pr.Id}/pay", new { cashAccountId = bankAcc.Id, bankReference = "FT26A06OUT",
            rowVersion = Rv(pr) }), Ok);
        pos = await Position();
        Assert.Equal((100_000_000m, 50_000_000m, 55_000_000m, 100_000_000m), (D(pos, "costs", "committed"), D(pos, "costs", "received"),
            D(pos, "costs", "paidToSuppliers"), D(pos, "costs", "remainingBudget")));   // paid incl. VAT; remaining by commitment before VAT

        // ------------------------------------------------------------------ AUD06-09 the rest will not be delivered: the order is closed
        po = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/orders/{po.Id}"), Ok);
        await TenantScenario.Ok(buyer.Post($"/api/v1/pur/orders/{po.Id}/close", new { rowVersion = Rv(po), reason = "Đổi phương án móng" }), Ok);
        cmp = await TenantScenario.Ok(planner.Get($"/api/v1/bud/projects/{project}/comparison"), Ok);
        var view = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.QuerySingleAsync<decimal>(
            "SELECT SUM(RemainingAmount) FROM rpt.vw_BudgetCommitment WHERE ProjectId = @project", new { project }));
        // AUD06-F02 fixed by LD-020 (one definition in M18, V178): a closed order commits only what was received (50M) and the actual cost is 50M,
        // so remaining = 200M − max(50M, 50M) = 150M – the same figure in M18, in the finance position and in Report Studio.
        Assert.Equal((50_000_000m, 50_000_000m, 150_000_000m), (cmp.Data.GetProperty("committedAmount").GetDecimal(),
            cmp.Data.GetProperty("actualAmount").GetDecimal(), cmp.Data.GetProperty("remainingAmount").GetDecimal()));
        Assert.Equal(150_000_000m, view);
        pos = await Position();
        Assert.Equal((50_000_000m, 150_000_000m), (D(pos, "costs", "committed"), D(pos, "costs", "remainingBudget")));
    }
}
