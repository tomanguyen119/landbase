using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-090 – payment method change after the quotation was accepted (BQ-182), with BQ-183…186:
///  • per tenant: whether a payment method must carry a penalty policy (PROP_PAYMENT_METHOD_SETTINGS, default not required) and the due-term
///    phrases (catalogue PROP_DUE_TERM_TEMPLATE);
///  • before signing: recomputed by the quotation calculator, approved by someone else (workflow PAYMENT_METHOD_CHANGE), the accepted quotation
///    is replaced and the DRAFT contract gets a new version;
///  • a retired penalty policy does not block drafting or signing (BQ-183) and the signed copy keeps applying (BQ-184);
///  • after signing with money partly collected: an amendment – paid money stays, the remainder is re-scheduled, the old rows are SUPERSEDED (not
///    deleted), the new schedule carries the new method's penalty policy, the contract keeps an amendment version.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Payment_method_change_before_signing_replaces_the_quotation_and_after_signing_amends_only_the_unpaid_remainder()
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
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_OFFSET", new { offsetInto = "PRINCIPAL_IN_SEQUENCE" });
        await ApproveRuleAsync(maker, approver, t, "COL_ALLOCATION_ORDER", new { order = "DUE_DATE_THEN_SEQ", components = new[] { "PRINCIPAL" },
            allowPrepayment = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        var penalty = await PenaltyKitAsync(t);
        var since = BusinessToday.AddDays(-30).ToString("yyyy-MM-dd");
        await AllowDepositPenaltyAsync(maker, approver, t);
        var stdPolicy = await PenaltyPolicyAsync(penalty, null, 0.02m, since, components: "DEPOSIT,PRINCIPAL");
        var fastPolicy = await PenaltyPolicyAsync(penalty, project, 0.03m, since, components: "DEPOSIT,PRINCIPAL");
        var stdId = await ApprovedMethodVersionAsync(pm, director, planId, stdPolicy);

        // ------------------------------------------------------------------ BQ-186: a penalty policy is not required until the business says so
        var settings = await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/settings?projectId={project}"), Ok);
        Assert.False(settings.Data.GetProperty("requirePenaltyPolicy").GetBoolean());
        object Line(short seq, string name, string trigger, string basis, decimal? pct = null, int? days = null) =>
            new { seqNo = seq, lineName = name, triggerType = trigger, basisType = basis, pct, daysOffset = days };
        var fastLines = new[]
        {
            Line(1, "Ký HĐMB", "ON_SIGNING", "PCT_OF_PRICE_EX_VAT", 30), Line(2, "Sau 30 ngày", "DAYS_AFTER_SIGNING", "PCT_OF_PRICE_EX_VAT", 20, 30),
            Line(3, "Bàn giao", "ON_HANDOVER", "REMAINDER"), Line(4, "Nhận sổ", "ON_CERTIFICATE", "PCT_OF_PRICE_EX_VAT", 5),
        };
        var early = await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "NOPEN1",
            planName = "Không phạt 1", planType = "CUSTOM", effectiveFrom = Today, lines = fastLines }), Created);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{early.Id}/submit", new { rowVersion = Rv(early) }), Ok);   // not required yet
        await ApproveRuleAsync(maker, approver, t, "PROP_PAYMENT_METHOD_SETTINGS", new { requirePenaltyPolicy = true });
        Assert.True((await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/settings?projectId={project}"), Ok)).Data
            .GetProperty("requirePenaltyPolicy").GetBoolean());
        Assert.Equal("PROP_PAYMENT_PLAN_PENALTY_REQUIRED", (await ActAsync(director, "PAYMENT_PLAN_TEMPLATE", early.Id, "APPROVE")).ErrorCode);
        var late = await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "NOPEN2",
            planName = "Không phạt 2", planType = "CUSTOM", effectiveFrom = Today, lines = fastLines }), Created);
        Assert.Equal("PROP_PAYMENT_PLAN_PENALTY_REQUIRED",
            (await pm.Post($"/api/v1/prop/payment-plan-templates/{late.Id}/submit", new { rowVersion = Rv(late) })).ErrorCode);

        // ------------------------------------------------------------------ BQ-185: the business's own due-term phrase, placeholders filled in
        var phrases = await TenantScenario.Ok(t.Admin.Get("/api/v1/core/catalogues/PROP_DUE_TERM_TEMPLATE/items"), Ok);
        Assert.Equal(6, phrases.Data.GetArrayLength());
        var days = phrases.Data.EnumerateArray().Single(x => x.GetProperty("code").GetString() == "DAYS_AFTER_SIGNING");
        Assert.Equal("Trong vòng {days} ngày kể từ ngày ký Hợp đồng", days.GetProperty("label").GetString());
        await TenantScenario.Ok(t.Admin.Put($"/api/v1/core/catalogues/items/{days.GetProperty("id").GetInt64()}", new
        {
            label = "Chậm nhất {days} ngày sau khi ký HĐMB", sortOrder = days.GetProperty("sortOrder").GetInt32(), rowVersion = days.GetProperty("rowVersion").GetString(),
        }), Ok);
        Assert.Equal("Chậm nhất 45 ngày sau khi ký HĐMB", (await TenantScenario.Ok(pm.Get(
            $"/api/v1/prop/payment-plan-templates/due-term-suggestion?projectId={project}&triggerType=DAYS_AFTER_SIGNING&daysOffset=45"), Ok)).Data
            .GetProperty("text").GetString());
        Assert.Equal("Ngay khi ký Hợp đồng", (await TenantScenario.Ok(pm.Get(
            $"/api/v1/prop/payment-plan-templates/due-term-suggestion?projectId={project}&triggerType=ON_SIGNING"), Ok)).Data.GetProperty("text").GetString());
        var fast = await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "FAST", planName = "Nhanh",
            planType = "FAST", effectiveFrom = Today, lines = fastLines, penaltyPolicyId = fastPolicy }), Created);
        Assert.Equal("Chậm nhất 30 ngày sau khi ký HĐMB", fast.Data.GetProperty("lines")[1].GetProperty("dueTermText").GetString());
        Assert.False((await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/settings?projectId={project}"), Ok)).Data
            .GetProperty("dueTermTemplates").EnumerateArray().Single(x => x.GetProperty("triggerType").GetString() == "DAYS_AFTER_SIGNING")
            .GetProperty("isDefault").GetBoolean());
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{fast.Id}/submit", new { rowVersion = Rv(fast) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "PAYMENT_PLAN_TEMPLATE", fast.Id, "APPROVE"), Ok);

        // ------------------------------------------------------------------ roles: contract staff, requester, approver (four eyes)
        var accountingRole = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm");
        var legalRole = await RoleAsync(t, "LEGAL", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.template.manage", "ctr.contract.view", "ctr.contract.check", "ctr.contract.legalreview");
        var legalHeadRole = await RoleAsync(t, "LEGAL_HEAD", "prj.project.view", "ctr.template.view", "ctr.template.approve", "ctr.contract.view",
            "ctr.contract.approve");
        var clerkRole = await RoleAsync(t, "CONTRACT_ADMIN", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.contract.view", "ctr.contract.create", "ctr.contract.check", "ctr.contract.sign.record", "col.schedule.view",
            "ctr.paymentmethod.change.request", "ctr.paymentmethod.change.approve");
        var verifierRole = await RoleAsync(t, "CONTRACT_VERIFIER", "prj.project.view", "sal.transaction.view", "ctr.contract.view",
            "ctr.contract.sign.record", "ctr.contract.sign.verify", "col.schedule.view");
        var pmcApproverRole = await RoleAsync(t, "PMC_APPROVER", "prj.project.view", "sal.transaction.view", "ctr.contract.view",
            "ctr.paymentmethod.change.approve");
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
        var cashier = await UserWithRoleAsync(t, "cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "accountant", accountingRole);
        var legal = await UserWithRoleAsync(t, "legal", legalRole);
        var legalHead = await UserWithRoleAsync(t, "legalhead", legalHeadRole);
        var clerk = await UserWithRoleAsync(t, "clerk", clerkRole);   // requests the change; also holds approve – never for its own request
        var verifier = await UserWithRoleAsync(t, "verifier", verifierRole);
        var pmcApprover = await UserWithRoleAsync(t, "pmcapprover", pmcApproverRole);
        await pmcApprover.StepUp(TenantScenario.NewPassword);
        await clerk.StepUp(TenantScenario.NewPassword);
        async Task<long> UserId(ApiUser u) => (await u.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        async Task<long> Upload(ApiUser u, string title, string category) =>
            (await TenantScenario.Ok(u.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
                new Dictionary<string, string> { ["title"] = title, ["category"] = category, ["confidentiality"] = "INTERNAL" }), Created)).Id;

        // ------------------------------------------------------------------ a deposited deal on the standard method, a DRAFT contract
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = stdId, customerId = custA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        var accepted = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }),
            Ok);
        await sales.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var receipt = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 300_000_000m, bankReference = "FT26PMC1" }), Created);
        await accountant.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{receipt.Id}/confirm"), Ok);
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));

        var tplDoc = await Upload(legal, "Mau HDMB", "TEMPLATE");
        var tpl = await TenantScenario.Ok(legal.Post("/api/v1/ctr/templates", new { legalEntityId = t.LegalEntityId, templateCode = "HDMB-CH",
            templateName = "Hợp đồng mua bán căn hộ", contractKind = "SALE_APARTMENT", documentId = tplDoc, effectiveFrom = Today }), Created);
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{tpl.Id}/submit", new { rowVersion = Rv(tpl) }), Ok);
        await legalHead.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(ActAsync(legalHead, "CONTRACT_TEMPLATE", tpl.Id, "APPROVE"), Ok);
        var contractDoc = await Upload(clerk, "HDMB v1", "CONTRACT");
        var c = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/contracts", new { transactionId = tx, templateId = tpl.Id, documentId = contractDoc,
            signerUserId = await UserId(director), expectedSignDate = BusinessToday.AddDays(2).ToString("yyyy-MM-dd") }), Created);
        var id = c.Id;
        Assert.Equal((stdId, 1), (c.Data.GetProperty("paymentPlanTemplateId").GetInt64(), c.Data.GetProperty("currentVersionNo").GetInt32()));

        // ------------------------------------------------------------------ before signing: permission, preview, four eyes, approval
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx, toPlanId = fast.Id })).ErrorCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx, toPlanId = fast.Id,
            reason = "Khách muốn thanh toán nhanh", consentChannel = "IN_PERSON" })).Status);
        Assert.Equal("VALIDATION_ERROR", (await clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx, toPlanId = stdId })).ErrorCode);
        var preview = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx, toPlanId = fast.Id }), Ok);
        Assert.Equal(("BEFORE_SIGNING", id, "STANDARD"), (preview.Data.GetProperty("phase").GetString(), preview.Data.GetProperty("contractId").GetInt64(),
            preview.Data.GetProperty("approvalVariant").GetString()));
        Assert.Equal((stdId, fast.Id), (preview.Data.GetProperty("from").GetProperty("planId").GetInt64(), preview.Data.GetProperty("to").GetProperty("planId").GetInt64()));
        Assert.Equal(accepted.Data.GetProperty("totalPrice").GetDecimal(), preview.Data.GetProperty("from").GetProperty("totalPrice").GetDecimal());
        Assert.Equal(accepted.Data.GetProperty("totalPrice").GetDecimal(), preview.Data.GetProperty("to").GetProperty("totalPrice").GetDecimal());   // same basis
        Assert.Equal(4, preview.Data.GetProperty("to").GetProperty("installments").GetArrayLength());
        // the pricing seam: the default repricer (quotation calculator), no configured formula, price lines before / after
        var rp = preview.Data.GetProperty("reprice");
        Assert.Equal(("SALES_QUOTATION_DEFAULT", JsonValueKind.Null), (rp.GetProperty("repricerCode").GetString(), rp.GetProperty("formulaCode").ValueKind));
        var totalLine = rp.GetProperty("priceLines").EnumerateArray().Single(x => x.GetProperty("code").GetString() == "TOTAL_PRICE");
        Assert.Equal((accepted.Data.GetProperty("totalPrice").GetDecimal(), accepted.Data.GetProperty("totalPrice").GetDecimal()),
            (totalLine.GetProperty("before").GetDecimal(), totalLine.GetProperty("after").GetDecimal()));
        Assert.False(string.IsNullOrWhiteSpace(rp.GetProperty("explanation").GetString()));
        Assert.Equal("VALIDATION_ERROR", (await clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx, toPlanId = fast.Id,
            reason = "Khách muốn thanh toán nhanh", consentChannel = "FAX" })).ErrorCode);
        var req = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx, toPlanId = fast.Id,
            reason = "Khách muốn thanh toán nhanh", consentChannel = "IN_PERSON" }), Created);
        Assert.Equal("PENDING_APPROVAL", Status(req));
        Assert.StartsWith("DPT", req.Data.GetProperty("changeNo").GetString());
        Assert.Equal(("SALES_QUOTATION_DEFAULT", JsonValueKind.Null, JsonValueKind.Null), (req.Data.GetProperty("repricerCode").GetString(),
            req.Data.GetProperty("formulaCode").ValueKind, req.Data.GetProperty("formulaVersionNo").ValueKind));
        var storedReprice = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.QuerySingleAsync<string>(
            "SELECT RepriceJson FROM ctr.PaymentMethodChange WHERE Id = @Id;", new { req.Id }));
        Assert.Contains("\"priceLines\"", storedReprice);
        Assert.Contains("\"schedule\"", storedReprice);
        // no accounting impact (business decision): neither path posts or changes a journal entry
        var journalsBefore = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.QuerySingleAsync<string>(
            "SELECT CONCAT(COUNT(*), ':', CHECKSUM_AGG(CHECKSUM(Id, Status))) FROM gl.JournalEntry;"));
        Assert.Equal("PMC_PENDING_EXISTS", (await clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx, toPlanId = fast.Id,
            reason = "Lần hai", consentChannel = "IN_PERSON" })).ErrorCode);
        // the requester holds the approve permission too, but never gets the task of its own request
        Assert.DoesNotContain((await TenantScenario.Ok(clerk.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("documentType").GetString() == "PAYMENT_METHOD_CHANGE");
        await TenantScenario.Ok(ActAsync(pmcApprover, "PAYMENT_METHOD_CHANGE", req.Id, "APPROVE", "Đồng ý"), Ok);
        var done = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/payment-method-changes/{req.Id}"), Ok);
        Assert.Equal(("APPROVED", 2), (Status(done), done.Data.GetProperty("contractVersionNo").GetInt32()));
        var newQ = done.Data.GetProperty("newQuotationId").GetInt64();
        Assert.Equal("SUPERSEDED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q.Id}"), Ok)));
        var nq = await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{newQ}"), Ok);
        Assert.Equal(("ACCEPTED", fast.Id, "IN_PERSON"), (Status(nq), nq.Data.GetProperty("paymentPlanTemplateId").GetInt64(),
            nq.Data.GetProperty("acceptedChannel").GetString()));
        Assert.Equal(newQ, (await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)).Data.GetProperty("acceptedQuotationId").GetInt64());
        var c2 = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok);
        Assert.Equal(("DRAFT", 2, fast.Id, newQ), (Status(c2), c2.Data.GetProperty("currentVersionNo").GetInt32(),
            c2.Data.GetProperty("paymentPlanTemplateId").GetInt64(), c2.Data.GetProperty("quotationId").GetInt64()));
        Assert.Equal(fast.Id, c2.Data.GetProperty("versions")[0].GetProperty("snapshot").GetProperty("paymentPlanTemplateId").GetInt64());
        Assert.Equal(1, (await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/payment-method-changes?transactionId={tx}"), Ok)).Data.GetArrayLength());

        // ------------------------------------------------------------------ BQ-183: the method's penalty policy is retired – drafting and signing go on
        await TenantScenario.Ok(penalty.Lead.Post($"/api/v1/col/penalties/policies/{fastPolicy}/retire"), Ok);
        var auth1 = await UserWithRoleAsync(t, "sigadmin1", authRole);
        var auth2 = await UserWithRoleAsync(t, "sigadmin2", authRole);
        await auth1.StepUp(TenantScenario.NewPassword);
        await auth2.StepUp(TenantScenario.NewPassword);
        var sa = await TenantScenario.Ok(auth1.Post("/api/v1/core/signing-authorities", new { legalEntityId = t.LegalEntityId, userId = await UserId(director),
            documentScope = "SALE_CONTRACT", maxAmount = 10_000_000_000m, authorizationDocNo = "UQ-02/2026", documentId = await Upload(auth1, "Uy quyen", "LEGAL"),
            validFrom = Today }), Created);
        await TenantScenario.Ok(auth2.Post($"/api/v1/core/signing-authorities/{sa.Id}/approve"), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "CONTRACT");
        var inReview = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{id}/checks/run", new { rowVersion = Rv(c2), submitForReview = true }), Ok);
        Assert.Equal("LEGAL_REVIEW", Status(inReview));
        // the contract is out of DRAFT: no change until it is sent back
        Assert.Equal("PMC_CONTRACT_NOT_DRAFT", (await clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx, toPlanId = stdId })).ErrorCode);
        var reviewed = await TenantScenario.Ok(legal.Post($"/api/v1/ctr/contracts/{id}/legal-review", new { rowVersion = Rv(inReview), decision = "APPROVE",
            note = "Đã đối chiếu giấy tờ của khách." }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(reviewed));
        await TenantScenario.Ok(ActAsync(legalHead, "SALE_CONTRACT", id, "APPROVE"), Ok);
        var approved = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok);
        var scan = await Upload(clerk, "HDMB da ky", "CONTRACT");
        var recorded = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{id}/record-signed", new { rowVersion = Rv(approved), signedDate = Today,
            signedDocumentId = scan }), Ok);
        await verifier.StepUp(TenantScenario.NewPassword);
        var signedC = await TenantScenario.Ok(verifier.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(recorded) }), Ok);
        Assert.Equal("SIGNED", Status(signedC));
        var incVat = signedC.Data.GetProperty("contractValueIncVat").GetDecimal();
        var sched1 = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0];
        Assert.Equal((fastPolicy, "Nhanh"), (sched1.GetProperty("penaltyPolicyId").GetInt64(), sched1.GetProperty("paymentMethodName").GetString()));

        // money on the signing installment: part of it collected
        var receipt2 = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 100_000_000m, bankReference = "FT26PMC2" }), Created);
        Assert.Equal(100_000_000m, (await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{receipt2.Id}/confirm"), Ok)).Data
            .GetProperty("allocatedAmount").GetDecimal());
        var lines1 = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0].GetProperty("installments")
            .EnumerateArray().ToList();
        var signing = lines1.Single(x => x.GetProperty("triggerType").GetString() == "ON_SIGNING");
        Assert.Equal(("PARTIALLY_PAID", 100_000_000m), (signing.GetProperty("status").GetString(), signing.GetProperty("amountPaid").GetDecimal()));

        // ------------------------------------------------------------------ BQ-184: the policy retired after (here: before) signing still applies to the signed copy
        var onHandoverId = lines1.Single(x => x.GetProperty("triggerType").GetString() == "ON_HANDOVER").GetProperty("id").GetInt64();
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.ExecuteAsync("UPDATE col.Installment SET DueDate = @d WHERE Id = @onHandoverId",
            new { onHandoverId, d = BusinessToday.AddDays(-20).ToDateTime(TimeOnly.MinValue) }));
        var retiredPreview = (await TenantScenario.Ok(penalty.Lead.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok)).Data
            .GetProperty("lines").EnumerateArray().Single(x => x.GetProperty("installmentId").GetInt64() == onHandoverId);
        Assert.Equal(("CALCULATED", fastPolicy), (retiredPreview.GetProperty("outcome").GetString(), retiredPreview.GetProperty("policyId").GetInt64()));
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.ExecuteAsync("UPDATE col.Installment SET DueDate = NULL WHERE Id = @onHandoverId",
            new { onHandoverId }));

        // ------------------------------------------------------------------ after signing: an amendment of the unpaid remainder
        var after = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes/preview", new { transactionId = tx, toPlanId = stdId }), Ok);
        Assert.Equal(("AFTER_SIGNING", "AMENDMENT", 400_000_000m), (after.Data.GetProperty("phase").GetString(),
            after.Data.GetProperty("approvalVariant").GetString(), after.Data.GetProperty("paidAmount").GetDecimal()));
        var amendDoc = await Upload(clerk, "Phu luc doi phuong thuc", "CONTRACT");
        var req2 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx, toPlanId = stdId,
            reason = "Khách xin quay lại thanh toán theo tiến độ chuẩn", consentChannel = "EMAIL", documentId = amendDoc }), Created);
        Assert.Equal(("AFTER_SIGNING", id), (req2.Data.GetProperty("phase").GetString(), req2.Data.GetProperty("contractId").GetInt64()));
        // withdrawn, then asked again (a pending request is withdrawn with a reason)
        var w = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/payment-method-changes/{req2.Id}/withdraw", new { rowVersion = Rv(req2), reason = "Nhập nhầm tệp" }), Ok);
        Assert.Equal("WITHDRAWN", Status(w));
        var req3 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx, toPlanId = stdId,
            reason = "Khách xin quay lại thanh toán theo tiến độ chuẩn", consentChannel = "EMAIL", documentId = amendDoc }), Created);
        await TenantScenario.Ok(ActAsync(pmcApprover, "PAYMENT_METHOD_CHANGE", req3.Id, "APPROVE"), Ok);
        var approved3 = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/payment-method-changes/{req3.Id}"), Ok);
        // ADR-092 (BQ-192): approved = awaiting signature; nothing applies yet – the old schedule stays in force
        Assert.Equal(("APPROVED", JsonValueKind.Null, JsonValueKind.Null), (Status(approved3), approved3.Data.GetProperty("effectiveDate").ValueKind,
            approved3.Data.GetProperty("newScheduleId").ValueKind));
        Assert.Equal(sched1.GetProperty("id").GetInt64(), (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0]
            .GetProperty("id").GetInt64());
        Assert.Equal("PMC_AWAITING_SIGNATURE", (await clerk.Post("/api/v1/ctr/payment-method-changes", new { transactionId = tx, toPlanId = stdId,
            reason = "Lần nữa", consentChannel = "EMAIL" })).ErrorCode);

        // the amendment prints from an approved PAYMENT_METHOD_AMENDMENT template: once approved, the draft for the customer to sign shows the new
        // schedule; once signed, the amended schedule in force
        var dk = await DocGenKitAsync(t);
        var amendTpl = await ApprovedMergeTemplateAsync(dk, "PAYMENT_METHOD_AMENDMENT", "PLDPT",
            ["PHỤ LỤC {{change.number}} – HĐ {{contract.number}}", "Từ {{change.fromMethod}} sang {{change.toMethod}}, hiệu lực {{change.effectiveDate}}",
             "Đã thanh toán: {{change.paidAmount}}"], [["{{#installments}}{{seqNo}}", "{{amountDue}}{{/installments}}"]]);
        Assert.Equal("PMC_DOCUMENT_NOT_READY", (await dk.Clerk.Post("/api/v1/ctr/documents/generate",
            new { documentType = "PAYMENT_METHOD_AMENDMENT", recordId = req.Id })).ErrorCode);   // before signing: no amendment to print
        var draftAmend = await GenerateDocAsync(dk, "PAYMENT_METHOD_AMENDMENT", req3.Id, amendTpl);
        Assert.Contains(draftAmend.Text.Split('\n'), l => l.StartsWith("Từ ", StringComparison.Ordinal) && l.TrimEnd().EndsWith("hiệu lực", StringComparison.Ordinal));   // no date before signing
        Assert.NotEmpty(draftAmend.Rows);

        // the signing date written on the amendment: not in the future, not before the contract's signing date
        Assert.Equal("FORBIDDEN", (await pmcApprover.Post($"/api/v1/ctr/payment-method-changes/{req3.Id}/sign",
            new { signedDate = Today, rowVersion = Rv(approved3) })).ErrorCode);
        Assert.Equal("PMC_SIGNED_DATE_IN_FUTURE", (await clerk.Post($"/api/v1/ctr/payment-method-changes/{req3.Id}/sign",
            new { signedDate = BusinessToday.AddDays(1).ToString("yyyy-MM-dd"), rowVersion = Rv(approved3) })).ErrorCode);
        Assert.Equal("PMC_SIGNED_BEFORE_CONTRACT", (await clerk.Post($"/api/v1/ctr/payment-method-changes/{req3.Id}/sign",
            new { signedDate = BusinessToday.AddDays(-1).ToString("yyyy-MM-dd"), rowVersion = Rv(approved3) })).ErrorCode);
        var done3 = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/payment-method-changes/{req3.Id}/sign",
            new { signedDate = Today, rowVersion = Rv(approved3) }), Ok);
        Assert.Equal(("SIGNED", Today, Today), (Status(done3), done3.Data.GetProperty("effectiveDate").GetString(),
            done3.Data.GetProperty("signedDate").GetString()));
        Assert.Equal("INVALID_TRANSITION", (await clerk.Post($"/api/v1/ctr/payment-method-changes/{req3.Id}/sign",
            new { signedDate = Today, rowVersion = Rv(done3) })).ErrorCode);

        var amendText = await GenerateDocAsync(dk, "PAYMENT_METHOD_AMENDMENT", req3.Id, amendTpl);
        var amendLines = amendText.Text.Split('\n');
        Assert.Contains(amendLines, l => l.StartsWith($"PHỤ LỤC {done3.Data.GetProperty("changeNo").GetString()} – HĐ ", StringComparison.Ordinal));
        Assert.Contains($"Đã thanh toán: {Vnd(400_000_000m)}", amendLines);
        Assert.Contains(amendLines, l => l.StartsWith("Từ ", StringComparison.Ordinal) && l.EndsWith($"hiệu lực {BusinessToday:dd/MM/yyyy}", StringComparison.Ordinal));
        Assert.NotEmpty(amendText.Rows);

        var schedules = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data.EnumerateArray().ToList();
        var cur = schedules[0];
        var old = schedules[1];
        Assert.Equal(done3.Data.GetProperty("newScheduleId").GetInt64(), cur.GetProperty("id").GetInt64());
        Assert.Equal(("CONTRACT", true, "ACTIVE", old.GetProperty("id").GetInt64(), Today), (cur.GetProperty("scheduleKind").GetString(),
            cur.GetProperty("isCurrent").GetBoolean(), cur.GetProperty("status").GetString(), cur.GetProperty("amendedFromScheduleId").GetInt64(),
            cur.GetProperty("amendmentEffectiveDate").GetString()));
        Assert.Equal(("SUPERSEDED", false), (old.GetProperty("status").GetString(), old.GetProperty("isCurrent").GetBoolean()));
        Assert.Equal((stdPolicy, "Tiêu chuẩn"), (cur.GetProperty("penaltyPolicyId").GetInt64(), cur.GetProperty("paymentMethodName").GetString()));
        // the old open rows stay in the old schedule, SUPERSEDED on the effective date – nothing deleted
        var oldRows = old.GetProperty("installments").EnumerateArray().ToList();
        Assert.Equal(lines1.Count - 2, oldRows.Count);   // the deposit and the partly paid row moved
        Assert.All(oldRows, x => Assert.Equal(("SUPERSEDED", Today, 0m), (x.GetProperty("status").GetString(), x.GetProperty("supersededOn").GetString(),
            x.GetProperty("amountPaid").GetDecimal())));
        // the money stays where it was: the deposit and the partly paid installment moved with their allocations
        var rows = cur.GetProperty("installments").EnumerateArray().ToList();
        var movedDeposit = rows.Single(x => x.GetProperty("component").GetString() == "DEPOSIT");
        Assert.Equal(("PAID", 300_000_000m), (movedDeposit.GetProperty("status").GetString(), movedDeposit.GetProperty("amountPaid").GetDecimal()));
        var movedSigning = rows.Single(x => x.GetProperty("id").GetInt64() == signing.GetProperty("id").GetInt64());
        Assert.Equal(("SUPERSEDED", 100_000_000m, 0m), (movedSigning.GetProperty("status").GetString(), movedSigning.GetProperty("amountPaid").GetDecimal(),
            movedSigning.GetProperty("outstanding").GetDecimal()));
        var fresh = rows.Where(x => x.GetProperty("status").GetString() != "SUPERSEDED" && x.GetProperty("component").GetString() != "DEPOSIT").ToList();
        Assert.All(fresh, x => Assert.True(x.GetProperty("seqNo").GetInt32() > signing.GetProperty("seqNo").GetInt32()));
        Assert.Equal(incVat - 400_000_000m, fresh.Sum(x => x.GetProperty("amountDue").GetDecimal()));   // only the unpaid remainder is re-scheduled
        Assert.All(fresh, x => Assert.True(x.GetProperty("dueDate").ValueKind == JsonValueKind.Null
                                           || string.CompareOrdinal(x.GetProperty("dueDate").GetString(), Today) >= 0));
        Assert.Equal(incVat - 400_000_000m, rows.Sum(x => x.GetProperty("outstanding").GetDecimal()));

        // the contract keeps its signed version and records the amendment as its own version; the method in force is the new one
        var amended = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok);
        Assert.Equal(("SIGNED", 2, fast.Id), (Status(amended), amended.Data.GetProperty("currentVersionNo").GetInt32(),
            amended.Data.GetProperty("paymentPlanTemplateId").GetInt64()));
        var v3 = amended.Data.GetProperty("versions")[0];
        Assert.Equal((3, "PAYMENT_METHOD_AMENDMENT", req3.Id, amendDoc), (v3.GetProperty("versionNo").GetInt32(), v3.GetProperty("versionKind").GetString(),
            v3.GetProperty("paymentMethodChangeId").GetInt64(), v3.GetProperty("documentId").GetInt64()));
        Assert.Equal((stdId, stdPolicy, 400_000_000m), (v3.GetProperty("snapshot").GetProperty("paymentPlanTemplateId").GetInt64(),
            v3.GetProperty("snapshot").GetProperty("penaltyPolicyId").GetInt64(), v3.GetProperty("snapshot").GetProperty("depositsPaid").GetDecimal()));
        Assert.Equal(stdId, amended.Data.GetProperty("paymentMethod").GetProperty("id").GetInt64());

        // penalties: accrued before the effective date keep the old policy, the new installments use the new one
        var lateNew = fresh.First(x => x.GetProperty("triggerType").GetString() == "ON_HANDOVER").GetProperty("id").GetInt64();
        var movedId = movedSigning.GetProperty("id").GetInt64();
        var lateNewDue = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.QuerySingleAsync<DateTime?>(
            "SELECT DueDate FROM col.Installment WHERE Id = @lateNew", new { lateNew }));
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.ExecuteAsync("UPDATE col.Installment SET DueDate = @d WHERE Id = @lateNew",
            new { lateNew, d = BusinessToday.AddDays(-20).ToDateTime(TimeOnly.MinValue) }));
        var penaltyLines = (await TenantScenario.Ok(penalty.Lead.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok)).Data.GetProperty("lines")
            .EnumerateArray().ToList();
        Assert.Equal(stdPolicy, penaltyLines.Single(x => x.GetProperty("installmentId").GetInt64() == lateNew).GetProperty("policyId").GetInt64());
        Assert.DoesNotContain(penaltyLines, x => x.GetProperty("installmentId").GetInt64() == movedId && x.GetProperty("policyId").ValueKind == JsonValueKind.Number
                                                && x.GetProperty("policyId").GetInt64() == stdPolicy);
        // put the date back: the overdue job of other tests counts every tenant of the shared test database
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.ExecuteAsync("UPDATE col.Installment SET DueDate = @lateNewDue WHERE Id = @lateNew",
            new { lateNew, lateNewDue }));

        // the database keeps the old rows final and the contract values frozen after signing
        await using var rt = new Microsoft.Data.SqlClient.SqlConnection(db.RuntimeConnectionString);
        await rt.OpenAsync();
        await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId, le = t.LegalEntityId.ToString() });
        var oldRowId = oldRows[0].GetProperty("id").GetInt64();
        var e1 = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => rt.ExecuteAsync(
            "UPDATE col.Installment SET Status = 'DUE' WHERE Id = @oldRowId;", new { oldRowId }));
        Assert.Contains("COL_INSTALLMENT_TRANSITION", e1.Message);
        var e2 = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => rt.ExecuteAsync(
            "UPDATE ctr.Contract SET PaymentPlanTemplateId = @stdId WHERE Id = @id;", new { stdId, id }));
        Assert.Equal(230, e2.Number);   // the value columns stay denied to the runtime login (V112); only the DRAFT procedure moves them
        var signedVersion = await rt.QuerySingleAsync<int>("SELECT CurrentVersionNo FROM ctr.Contract WHERE Id = @id;", new { id });
        Assert.Equal(0, await rt.QuerySingleAsync<int>("""
            EXEC ctr.usp_ApplyPaymentMethodChangeValues @ContractId = @id, @CurrentVersionNo = @signedVersion, @NewVersionNo = @next, @QuotationId = 1,
                @PlanId = @stdId, @ExVat = 1, @Land = 0, @Vat = 0, @Fee = 0, @IncVat = 1, @ExpectedSignDate = NULL, @UserId = 1;
            """, new { id, signedVersion, next = signedVersion + 1, stdId }));   // a signed contract: nothing moves
        var e3 = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => rt.ExecuteAsync(
            "UPDATE ctr.PaymentMethodChange SET ContractVersionNo = 99 WHERE Id = @Id;", new { req3.Id }));   // a signed amendment is final
        Assert.Contains("CTR_PAYMENT_METHOD_CHANGE_TRANSITION", e3.Message);
        Assert.Equal(journalsBefore, await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], cn => cn.QuerySingleAsync<string>(
            "SELECT CONCAT(COUNT(*), ':', CHECKSUM_AGG(CHECKSUM(Id, Status))) FROM gl.JournalEntry;")));
    }
}
