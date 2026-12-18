using System.Text.Json;
using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-092 – the price by payment method comes from a configured formula (ADR-091, group PRICE_BY_PAYMENT_METHOD):
///  • a payment method version names the formula (checked on save, approved version required on submit);
///  • a quotation priced by it keeps code, version and evaluation snapshot; confirming a newer version never changes it and the snapshot
///    replays identically; a method without formula prices exactly as before; formula errors propagate;
///  • a payment method change before signing uses the formula and the replacement quotation keeps its snapshot;
///  • after signing the recalculated price becomes the contract price through the signed amendment (effective on its signing date): paid money
///    stays, the remainder is re-scheduled, no journal entry; a new total below the money collected is refused.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Price_by_payment_method_comes_from_a_confirmed_formula_frozen_on_quotations_and_amends_a_signed_contract_price()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, stdId, custA, custB) = await ArrangeAsync(3);
        var (p1, p2, p3) = (units[0], units[1], units[2]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 100, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_OFFSET", new { offsetInto = "PRINCIPAL_IN_SEQUENCE" });
        await ApproveRuleAsync(maker, approver, t, "COL_ALLOCATION_ORDER", new { order = "DUE_DATE_THEN_SEQ", components = new[] { "PRINCIPAL" },
            allowPrepayment = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        const decimal list = 3_775_000_000m;   // 75.5 m² × 50 000 000

        // ------------------------------------------------------------------ the formula: configured by the tenant, confirmed by its author (no approval)
        var fmlRole = await RoleAsync(t, "FML", "core.formula.view", "core.formula.manage", "core.formula.simulate");
        var fml = await UserWithRoleAsync(t, "fml", fmlRole);
        await fml.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(fml.Post("/api/v1/core/formulas/variables", new { code = "GIA_NIEM_YET", name = "Giá niêm yết chưa VAT", dataType = "DECIMAL",
            unit = "VND", sourceType = "SYSTEM", systemFieldKey = "QUOTE.LIST_PRICE_EX_VAT" }), Created);
        await TenantScenario.Ok(fml.Post("/api/v1/core/formulas/variables", new { code = "CK_NHANH", name = "Tỷ lệ chiết khấu thanh toán nhanh",
            dataType = "DECIMAL", sourceType = "INPUT", defaultValue = "0.05" }), Created);
        async Task<long> FormulaAsync(string code, string expression, DateOnly from, bool confirm = true)
        {
            var f = await TenantScenario.Ok(fml.Post("/api/v1/core/formulas", new { code, name = code, groupCode = "PRICE_BY_PAYMENT_METHOD",
                resultType = "DECIMAL", unit = "VND" }), Created);
            var v = await TenantScenario.Ok(fml.Post($"/api/v1/core/formulas/{f.Id}/versions", new { expression, effectiveFrom = from.ToString("yyyy-MM-dd"),
                resultDecimals = 0 }), Created);
            if (confirm) await TenantScenario.Ok(fml.Post($"/api/v1/core/formulas/versions/{v.Id}/confirm"), Ok);
            return confirm ? f.Id : v.Id;
        }
        var fastV1 = await FormulaAsync("GIA_PT_NHANH", "GIA_NIEM_YET * (1 - CK_NHANH)", BusinessToday.AddDays(-30), confirm: false);
        await FormulaAsync("GIA_LOI", "GIA_NIEM_YET / (CK_NHANH - CK_NHANH)", BusinessToday.AddDays(-30));
        await FormulaAsync("GIA_THAP", "GIA_NIEM_YET * 0.01", BusinessToday.AddDays(-30));

        // ------------------------------------------------------------------ payment methods naming a formula
        object Line(short seq, string name, string trigger, string basis, decimal? pct = null, int? days = null) =>
            new { seqNo = seq, lineName = name, triggerType = trigger, basisType = basis, pct, daysOffset = days };
        var lines = new[]
        {
            Line(1, "Ký HĐMB", "ON_SIGNING", "PCT_OF_PRICE_EX_VAT", 30), Line(2, "Sau 60 ngày", "DAYS_AFTER_SIGNING", "PCT_OF_PRICE_EX_VAT", 40, 60),
            Line(3, "Bàn giao", "ON_HANDOVER", "REMAINDER"), Line(4, "Nhận sổ", "ON_CERTIFICATE", "PCT_OF_PRICE_EX_VAT", 5),
        };
        Assert.Equal("PROP_PAYMENT_PLAN_FORMULA_INVALID", (await pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "X",
            planName = "Sai", planType = "CUSTOM", effectiveFrom = Today, lines, priceFormulaCode = "KHONG_CO" })).ErrorCode);
        var fast = await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "FAST",
            planName = "Thanh toán nhanh", planType = "FAST", effectiveFrom = Today, lines, priceFormulaCode = "gia_pt_nhanh" }), Created);
        Assert.Equal("GIA_PT_NHANH", fast.Data.GetProperty("priceFormulaCode").GetString());
        // the formula has only a draft: the method cannot be submitted
        Assert.Equal("PROP_PAYMENT_PLAN_FORMULA_NOT_APPROVED", (await pm.Post($"/api/v1/prop/payment-plan-templates/{fast.Id}/submit",
            new { rowVersion = Rv(fast) })).ErrorCode);
        await TenantScenario.Ok(fml.Post($"/api/v1/core/formulas/versions/{fastV1}/confirm"), Ok);
        var picker = await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/price-formulas?projectId={project}"), Ok);
        Assert.Contains(picker.Data.EnumerateArray(), x => x.GetProperty("code").GetString() == "GIA_PT_NHANH"
                                                          && x.GetProperty("approvedVersionNo").GetInt32() == 1);
        async Task<long> ApprovedPlanAsync(ApiUser.Result draft)
        {
            await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{draft.Id}/submit", new { rowVersion = Rv(draft) }), Ok);
            await TenantScenario.Ok(ActAsync(director, "PAYMENT_PLAN_TEMPLATE", draft.Id, "APPROVE"), Ok);
            return draft.Id;
        }
        var fastId = await ApprovedPlanAsync(await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/{fast.Id}"), Ok));
        var badId = await ApprovedPlanAsync(await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project,
            planCode = "BAD", planName = "Công thức lỗi", planType = "CUSTOM", effectiveFrom = Today, lines, priceFormulaCode = "GIA_LOI" }), Created));
        var tinyId = await ApprovedPlanAsync(await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project,
            planCode = "TINY", planName = "Giá rất thấp", planType = "CUSTOM", effectiveFrom = Today, lines, priceFormulaCode = "GIA_THAP" }), Created));

        // ------------------------------------------------------------------ quotations: the formula sets the price after discount; without one nothing changes
        var plain = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations/calculate", new { propertyId = p3, paymentPlanTemplateId = stdId }), Ok);
        Assert.Equal((list, JsonValueKind.Null), (plain.Data.GetProperty("pricing").GetProperty("netPriceExVat").GetDecimal(),
            plain.Data.GetProperty("priceFormula").ValueKind));
        Assert.Equal("FORMULA_DIVIDE_BY_ZERO", (await sales.Post("/api/v1/sal/quotations/calculate", new { propertyId = p3, paymentPlanTemplateId = badId })).ErrorCode);

        var h2 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }), Created);
        var tx2 = h2.Data.GetProperty("transactionId").GetInt64();
        var q2 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/quotations", new { propertyId = p2, paymentPlanTemplateId = fastId, customerId = custB,
            transactionId = tx2 }), Created);
        var f2 = q2.Data.GetProperty("priceFormula");
        Assert.Equal(("GIA_PT_NHANH", 1, 3_586_250_000m), (f2.GetProperty("code").GetString(), f2.GetProperty("versionNo").GetInt32(),
            q2.Data.GetProperty("netPriceExVat").GetDecimal()));
        Assert.Equal(list - 3_586_250_000m, q2.Data.GetProperty("discountTotal").GetDecimal());
        var snap2 = f2.GetProperty("snapshotId").GetInt64();
        var issued2 = await TenantScenario.Ok(sales2.Post($"/api/v1/sal/quotations/{q2.Id}/issue", new { rowVersion = Rv(q2) }), Ok);
        var accepted2 = await TenantScenario.Ok(sales2.Post($"/api/v1/sal/quotations/{q2.Id}/accept", new { rowVersion = Rv(issued2),
            acceptanceChannel = "IN_PERSON" }), Ok);

        // a newer version from today: the issued quotation keeps version 1 and its snapshot replays identically
        var fastFormulaId = await FormulaIdAsync("GIA_PT_NHANH");
        var v2 = await TenantScenario.Ok(fml.Post($"/api/v1/core/formulas/{fastFormulaId}/versions",
            new { expression = "GIA_NIEM_YET * (1 - CK_NHANH * 2)", effectiveFrom = Today, resultDecimals = 0 }), Created);
        await TenantScenario.Ok(fml.Post($"/api/v1/core/formulas/versions/{v2.Id}/confirm"), Ok);
        var again = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/quotations/{q2.Id}"), Ok);
        Assert.Equal((1, snap2, 3_586_250_000m), (again.Data.GetProperty("priceFormula").GetProperty("versionNo").GetInt32(),
            again.Data.GetProperty("priceFormula").GetProperty("snapshotId").GetInt64(), again.Data.GetProperty("netPriceExVat").GetDecimal()));
        var replay = await TenantScenario.Ok(fml.Post($"/api/v1/core/formulas/snapshots/{snap2}/replay"), Ok);
        Assert.True(replay.Data.GetProperty("identical").GetBoolean(), replay.ToString());
        Assert.Single((await TenantScenario.Ok(fml.Get($"/api/v1/core/formulas/snapshots?sourceType=sal.Quotation&sourceId={q2.Id}"), Ok)).Data.EnumerateArray());
        var calc2 = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations/calculate", new { propertyId = p3, paymentPlanTemplateId = fastId }), Ok);
        Assert.Equal((2, 3_397_500_000m), (calc2.Data.GetProperty("priceFormula").GetProperty("versionNo").GetInt32(),
            calc2.Data.GetProperty("pricing").GetProperty("netPriceExVat").GetDecimal()));

        // ------------------------------------------------------------------ change before signing: the formula prices the replacement quotation
        var clerkRole = await RoleAsync(t, "CONTRACT_ADMIN", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.contract.view", "ctr.contract.create", "ctr.contract.check", "ctr.contract.sign.record", "col.schedule.view",
            "ctr.paymentmethod.change.request");
        var pmcApproverRole = await RoleAsync(t, "PMC_APPROVER", "prj.project.view", "sal.transaction.view", "ctr.contract.view",
            "ctr.paymentmethod.change.approve");
        var legalRole = await RoleAsync(t, "LEGAL", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.template.manage", "ctr.contract.view", "ctr.contract.check", "ctr.contract.legalreview");
        var legalHeadRole = await RoleAsync(t, "LEGAL_HEAD", "prj.project.view", "ctr.template.view", "ctr.template.approve", "ctr.contract.view",
            "ctr.contract.approve");
        var verifierRole = await RoleAsync(t, "CONTRACT_VERIFIER", "prj.project.view", "sal.transaction.view", "ctr.contract.view",
            "ctr.contract.sign.record", "ctr.contract.sign.verify", "col.schedule.view");
        var accountingRole = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm");
        var authRole = await RoleAsync(t, "SIGNING_ADMIN", "core.signingauthority.view", "core.signingauthority.manage", "doc.document.view",
            "doc.document.upload");
        foreach (var (code, wfType, variant, role) in new[]
                 {
                     ("TPL", "CONTRACT_TEMPLATE", "STANDARD", legalHeadRole), ("HDMB", "SALE_CONTRACT", "STANDARD", legalHeadRole),
                     ("PMC", "PAYMENT_METHOD_CHANGE", "STANDARD", pmcApproverRole), ("PMC_AMEND", "PAYMENT_METHOD_CHANGE", "AMENDMENT", pmcApproverRole),
                 })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var clerk = await UserWithRoleAsync(t, "clerk", clerkRole);
        var pmcApprover = await UserWithRoleAsync(t, "pmcapprover", pmcApproverRole);
        var legal = await UserWithRoleAsync(t, "legal", legalRole);
        var legalHead = await UserWithRoleAsync(t, "legalhead", legalHeadRole);
        var verifier = await UserWithRoleAsync(t, "verifier", verifierRole);
        var cashier = await UserWithRoleAsync(t, "cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "accountant", accountingRole);
        foreach (var u in new[] { clerk, pmcApprover, legalHead, verifier, accountant, sales2 }) await u.StepUp(TenantScenario.NewPassword);
        async Task<long> UserId(ApiUser u) => (await u.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        async Task<long> Upload(ApiUser u, string title, string category) =>
            (await TenantScenario.Ok(u.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
                new Dictionary<string, string> { ["title"] = title, ["category"] = category, ["confidentiality"] = "INTERNAL" }), Created)).Id;

        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx1 = h1.Data.GetProperty("transactionId").GetInt64();
        var q1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = stdId, customerId = custA,
            transactionId = tx1 }), Created);
        Assert.Equal((list, JsonValueKind.Null), (q1.Data.GetProperty("netPriceExVat").GetDecimal(), q1.Data.GetProperty("priceFormula").ValueKind));
        var issued1 = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q1.Id}/issue", new { rowVersion = Rv(q1) }), Ok);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q1.Id}/accept", new { rowVersion = Rv(issued1), acceptanceChannel = "IN_PERSON" }), Ok);
        Assert.Equal("FORMULA_DIVIDE_BY_ZERO", (await clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx1,
            toPlanId = badId })).ErrorCode);   // no silent fallback to the default price
        var pv1 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx1, toPlanId = fastId }), Ok);
        var rp1 = pv1.Data.GetProperty("reprice");
        Assert.Equal(("PRICE_FORMULA_BY_PAYMENT_METHOD", "GIA_PT_NHANH", 2), (rp1.GetProperty("repricerCode").GetString(),
            rp1.GetProperty("formulaCode").GetString(), rp1.GetProperty("formulaVersionNo").GetInt32()));
        Assert.Equal(3_397_500_000m, pv1.Data.GetProperty("to").GetProperty("netPriceExVat").GetDecimal());
        Assert.NotEmpty(rp1.GetProperty("formulaTrace").EnumerateArray());
        var req1 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx1, toPlanId = fastId,
            reason = "Khách chọn thanh toán nhanh", consentChannel = "IN_PERSON" }), Created);
        var pmcSnap = req1.Data.GetProperty("formulaSnapshotId").GetInt64();
        var pmcSnapView = await TenantScenario.Ok(fml.Get($"/api/v1/core/formulas/snapshots/{pmcSnap}"), Ok);
        Assert.Equal((2, "ctr.PaymentMethodChange"), (pmcSnapView.Data.GetProperty("versionNo").GetInt32(), pmcSnapView.Data.GetProperty("sourceType").GetString()));
        await TenantScenario.Ok(ActAsync(pmcApprover, "PAYMENT_METHOD_CHANGE", req1.Id, "APPROVE"), Ok);
        var done1 = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/payment-method-changes/{req1.Id}"), Ok);
        Assert.Equal("APPROVED", Status(done1));
        var nq1 = await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{done1.Data.GetProperty("newQuotationId").GetInt64()}"), Ok);
        Assert.Equal(("ACCEPTED", fastId, 3_397_500_000m), (Status(nq1), nq1.Data.GetProperty("paymentPlanTemplateId").GetInt64(),
            nq1.Data.GetProperty("netPriceExVat").GetDecimal()));
        Assert.Equal((2, JsonValueKind.Number), (nq1.Data.GetProperty("priceFormula").GetProperty("versionNo").GetInt32(),
            nq1.Data.GetProperty("priceFormula").GetProperty("snapshotId").ValueKind));

        // ------------------------------------------------------------------ the formula-priced deal is deposited, contracted and signed
        await TenantScenario.Ok(sales2.Post("/api/v1/sal/deposits", new { transactionId = tx2, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var r1 = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx2, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 300_000_000m, bankReference = "FT26PF1" }), Created);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r1.Id}/confirm"), Ok);
        var tplDoc = await Upload(legal, "Mau HDMB", "TEMPLATE");
        var tpl = await TenantScenario.Ok(legal.Post("/api/v1/ctr/templates", new { legalEntityId = t.LegalEntityId, templateCode = "HDMB-CH",
            templateName = "Hợp đồng mua bán căn hộ", contractKind = "SALE_APARTMENT", documentId = tplDoc, effectiveFrom = Today }), Created);
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{tpl.Id}/submit", new { rowVersion = Rv(tpl) }), Ok);
        await TenantScenario.Ok(ActAsync(legalHead, "CONTRACT_TEMPLATE", tpl.Id, "APPROVE"), Ok);
        var c = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/contracts", new { transactionId = tx2, templateId = tpl.Id,
            documentId = await Upload(clerk, "HDMB v1", "CONTRACT"), signerUserId = await UserId(director),
            expectedSignDate = BusinessToday.AddDays(2).ToString("yyyy-MM-dd") }), Created);
        var id = c.Id;
        Assert.Equal(3_586_250_000m, c.Data.GetProperty("contractValueExVat").GetDecimal());
        var auth1 = await UserWithRoleAsync(t, "sigadmin1", authRole);
        var auth2 = await UserWithRoleAsync(t, "sigadmin2", authRole);
        await auth1.StepUp(TenantScenario.NewPassword);
        await auth2.StepUp(TenantScenario.NewPassword);
        var sa = await TenantScenario.Ok(auth1.Post("/api/v1/core/signing-authorities", new { legalEntityId = t.LegalEntityId, userId = await UserId(director),
            documentScope = "SALE_CONTRACT", maxAmount = 10_000_000_000m, authorizationDocNo = "UQ-03/2026", documentId = await Upload(auth1, "Uy quyen", "LEGAL"),
            validFrom = Today }), Created);
        await TenantScenario.Ok(auth2.Post($"/api/v1/core/signing-authorities/{sa.Id}/approve"), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "CONTRACT");
        var inReview = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{id}/checks/run", new { rowVersion = Rv(c), submitForReview = true }), Ok);
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/contracts/{id}/legal-review", new { rowVersion = Rv(inReview), decision = "APPROVE",
            note = "Đã đối chiếu giấy tờ của khách." }), Ok);
        await TenantScenario.Ok(ActAsync(legalHead, "SALE_CONTRACT", id, "APPROVE"), Ok);
        var approvedC = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok);
        var recorded = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{id}/record-signed", new { rowVersion = Rv(approvedC), signedDate = Today,
            signedDocumentId = await Upload(clerk, "HDMB da ky", "CONTRACT") }), Ok);
        var signedC = await TenantScenario.Ok(verifier.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(recorded) }), Ok);
        Assert.Equal("SIGNED", Status(signedC));
        var oldTotal = signedC.Data.GetProperty("contractValueIncVat").GetDecimal() + signedC.Data.GetProperty("maintenanceFee").GetDecimal();
        var r2 = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx2, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 100_000_000m, bankReference = "FT26PF2" }), Created);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r2.Id}/confirm"), Ok);
        var journalsBefore = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.QuerySingleAsync<string>(
            "SELECT CONCAT(COUNT(*), ':', CHECKSUM_AGG(CHECKSUM(Id, Status))) FROM gl.JournalEntry;"));

        // ------------------------------------------------------------------ after signing: a new total below the money collected is refused (no refund flow)
        Assert.Equal("PMC_NEW_TOTAL_BELOW_COLLECTED", (await clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx2,
            toPlanId = tinyId })).ErrorCode);

        // ------------------------------------------------------------------ after signing: back to the standard method – the price goes up by amendment
        var pv2 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx2, toPlanId = stdId }), Ok);
        Assert.Equal(("AFTER_SIGNING", 400_000_000m, oldTotal), (pv2.Data.GetProperty("phase").GetString(), pv2.Data.GetProperty("paidAmount").GetDecimal(),
            pv2.Data.GetProperty("from").GetProperty("totalPrice").GetDecimal()));
        var to = pv2.Data.GetProperty("to");
        Assert.Equal(list, to.GetProperty("netPriceExVat").GetDecimal());
        var newIncVat = to.GetProperty("netPriceExVat").GetDecimal() + to.GetProperty("vatAmount").GetDecimal();
        var newTotal = to.GetProperty("totalPrice").GetDecimal();
        Assert.True(newTotal > oldTotal);
        Assert.Equal("SALES_QUOTATION_DEFAULT", pv2.Data.GetProperty("reprice").GetProperty("repricerCode").GetString());
        var req2 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx2, toPlanId = stdId,
            reason = "Khách quay lại phương thức tiêu chuẩn", consentChannel = "EMAIL" }), Created);
        await TenantScenario.Ok(ActAsync(pmcApprover, "PAYMENT_METHOD_CHANGE", req2.Id, "APPROVE"), Ok);
        var approved2 = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/payment-method-changes/{req2.Id}"), Ok);
        Assert.Equal("APPROVED", Status(approved2));
        // awaiting signature: the contract price and the schedule are unchanged
        Assert.Equal(3_586_250_000m, (await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok)).Data.GetProperty("contractValueExVat").GetDecimal());

        // the draft amendment printed for the customer shows the old and new price
        var dk = await DocGenKitAsync(t);
        var amendTpl = await ApprovedMergeTemplateAsync(dk, "PAYMENT_METHOD_AMENDMENT", "PLGIA",
            ["PHỤ LỤC {{change.number}}", "Giá cũ {{change.oldTotalPrice}} – giá mới {{change.newTotalPrice}} – chênh lệch {{change.priceDifference}}"]);
        var amendDoc = await GenerateDocAsync(dk, "PAYMENT_METHOD_AMENDMENT", req2.Id, amendTpl);
        Assert.Contains($"Giá cũ {Vnd(oldTotal)} – giá mới {Vnd(newTotal)} – chênh lệch {Vnd(newTotal - oldTotal)}", amendDoc.Text.Split('\n'));

        var signed2 = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/payment-method-changes/{req2.Id}/sign", new { signedDate = Today,
            rowVersion = Rv(approved2) }), Ok);
        Assert.Equal(("SIGNED", Today), (Status(signed2), signed2.Data.GetProperty("effectiveDate").GetString()));
        var amended = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok);
        Assert.Equal(("SIGNED", list, newIncVat), (Status(amended), amended.Data.GetProperty("contractValueExVat").GetDecimal(),
            amended.Data.GetProperty("contractValueIncVat").GetDecimal()));
        Assert.Equal(stdId, amended.Data.GetProperty("paymentMethod").GetProperty("id").GetInt64());
        var cur = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx2}"), Ok)).Data[0];
        var rows = cur.GetProperty("installments").EnumerateArray().ToList();
        Assert.Equal(400_000_000m, rows.Sum(x => x.GetProperty("amountPaid").GetDecimal()));   // paid money stays where it was
        Assert.Equal(newIncVat - 400_000_000m, rows.Sum(x => x.GetProperty("outstanding").GetDecimal()));   // only the new remainder is due
        Assert.Equal(journalsBefore, await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.QuerySingleAsync<string>(
            "SELECT CONCAT(COUNT(*), ':', CHECKSUM_AGG(CHECKSUM(Id, Status))) FROM gl.JournalEntry;")));   // no accounting entry

        // the issued formula-priced quotation is still the one accepted earlier, unchanged
        Assert.Equal(accepted2.Data.GetProperty("totalPrice").GetDecimal(),
            (await TenantScenario.Ok(sales2.Get($"/api/v1/sal/quotations/{q2.Id}"), Ok)).Data.GetProperty("totalPrice").GetDecimal());

        async Task<long> FormulaIdAsync(string code) =>
            (await TenantScenario.Ok(fml.Get($"/api/v1/core/formulas?search={code}"), Ok)).Data.EnumerateArray()
            .Single(x => x.GetProperty("code").GetString() == code).GetProperty("id").GetInt64();
    }
}
