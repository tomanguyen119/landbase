using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 13 end-to-end (M11 slice 1, ADR-020): a contract template approved by legal; signing authorities by maker–checker; a sale contract
/// drafted from a deposited deal (values from the accepted quotation), ten checks (FAIL while the gate is not at CONTRACT and the signer has no
/// authority), legal review by someone else (warnings need a note), approval through workflow SALE_CONTRACT, the signed copy recorded by one
/// person and verified by another with step-up – the deal, the property and the deposit move, and the contract schedule replaces the deposit
/// schedule with the paid deposit carried over. Database guards hold below the application.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Sale_contract_is_drafted_checked_reviewed_approved_signed_and_replaces_the_deposit_schedule_then_the_unit_is_handed_over()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, project, tower, units, planId, custA, _) = await ArrangeAsync(1);
        var p1 = units[0];
        // a non-price gift (the price is unchanged) – printed in the generated contract's promotions block (ADR-083 / ADR-085)
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "GIFT", policyName = "Tặng nội thất", policyType = "GIFT",
            effectiveFrom = Today, priority = 20, stackable = true, condition = new { v = 1 },
            calculation = new { v = 1, effect = "NON_PRICE_BENEFIT", type = "FIXED_AMOUNT", amount = 50_000_000m,
                benefit = new { kind = "GIFT", description = "Gói nội thất" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");

        var accountingRole = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm");
        var legalRole = await RoleAsync(t, "LEGAL", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.template.manage", "ctr.contract.view", "ctr.contract.check", "ctr.contract.legalreview");
        var legalHeadRole = await RoleAsync(t, "LEGAL_HEAD", "prj.project.view", "ctr.template.view", "ctr.template.approve", "ctr.contract.view",
            "ctr.contract.approve");
        var clerkRole = await RoleAsync(t, "CONTRACT_ADMIN", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.contract.view", "ctr.contract.create", "ctr.contract.check", "ctr.contract.sign.record", "col.schedule.view");
        var verifierRole = await RoleAsync(t, "CONTRACT_VERIFIER", "prj.project.view", "sal.transaction.view", "ctr.contract.view",
            "ctr.contract.sign.record", "ctr.contract.sign.verify", "col.schedule.view");
        foreach (var (code, wfType, role) in new[] { ("TPL", "CONTRACT_TEMPLATE", legalHeadRole), ("HDMB", "SALE_CONTRACT", legalHeadRole) })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType,
                variant = "STANDARD", priority = 0,
                steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }), Created);
        var cashier = await UserWithRoleAsync(t, "cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "accountant", accountingRole);
        var legal = await UserWithRoleAsync(t, "legal", legalRole);
        var legalHead = await UserWithRoleAsync(t, "legalhead", legalHeadRole);
        var clerk = await UserWithRoleAsync(t, "clerk", clerkRole);
        var verifier = await UserWithRoleAsync(t, "verifier", verifierRole);
        async Task<long> UserId(ApiUser u) => (await u.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        async Task<long> Upload(ApiUser u, string title, string category) =>
            (await TenantScenario.Ok(u.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
                new Dictionary<string, string> { ["title"] = title, ["category"] = category, ["confidentiality"] = "INTERNAL" }), Created)).Id;

        // ------------------------------------------------------------------ ADR-089: the payment method references the legal entity's penalty policy;
        // a project policy exists too (the general resolution would prefer it) – the signed contract keeps the method's one
        var penalty = await PenaltyKitAsync(t);
        var since = BusinessToday.AddDays(-30).ToString("yyyy-MM-dd");
        await AllowDepositPenaltyAsync(maker, approver, t);
        var generalPolicy = await PenaltyPolicyAsync(penalty, project, 0.05m, since, components: "DEPOSIT,PRINCIPAL");
        var methodPolicy = await PenaltyPolicyAsync(penalty, null, 0.02m, since, components: "DEPOSIT,PRINCIPAL");
        var methodId = await ApprovedMethodVersionAsync(pm, director, planId, methodPolicy);

        // ------------------------------------------------------------------ a deposited deal: hold, quotation, deposit paid through two-person receipts
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = methodId, customerId = custA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        var accepted = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }),
            Ok);
        var totalPrice = accepted.Data.GetProperty("totalPrice").GetDecimal();
        await sales.StepUp(TenantScenario.NewPassword);
        var dep = await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var receipt = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 300_000_000m, bankReference = "FT26CTR1" }), Created);
        await accountant.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{receipt.Id}/confirm"), Ok);
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));
        // the deposit schedule carries no method policy: the general resolution (project before legal entity) applies
        Assert.Equal(generalPolicy, (await TenantScenario.Ok(penalty.Lead.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok)).Data
            .GetProperty("lines")[0].GetProperty("policyId").GetInt64());

        // ------------------------------------------------------------------ template: written by legal, approved by the head of legal
        var tplDoc = await Upload(legal, "Mau HDMB can ho", "TEMPLATE");
        var tpl = await TenantScenario.Ok(legal.Post("/api/v1/ctr/templates", new { legalEntityId = t.LegalEntityId, templateCode = "HDMB-CH",
            templateName = "Hợp đồng mua bán căn hộ", contractKind = "SALE_APARTMENT", documentId = tplDoc, effectiveFrom = Today }), Created);
        Assert.Equal(("DRAFT", 1), (Status(tpl), tpl.Data.GetProperty("versionNo").GetInt32()));
        var contractDoc = await Upload(clerk, "HDMB A-1201 v1", "CONTRACT");
        var draftBody = new { transactionId = tx, templateId = tpl.Id, documentId = contractDoc, signerUserId = await UserId(director),
            expectedSignDate = BusinessToday.AddDays(2).ToString("yyyy-MM-dd") };
        Assert.Equal("CTR_TEMPLATE_NOT_USABLE", (await clerk.Post("/api/v1/ctr/contracts", draftBody)).ErrorCode);   // not approved yet
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{tpl.Id}/submit", new { rowVersion = Rv(tpl) }), Ok);
        await legalHead.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(ActAsync(legalHead, "CONTRACT_TEMPLATE", tpl.Id, "APPROVE"), Ok);
        Assert.Equal("APPROVED", Status(await TenantScenario.Ok(legal.Get($"/api/v1/ctr/templates/{tpl.Id}"), Ok)));

        // ------------------------------------------------------------------ no deposit offset rule ⇒ no contract (BQ-65, nothing assumed)
        Assert.Equal("RULE_NOT_CONFIGURED", (await clerk.Post("/api/v1/ctr/contracts", draftBody)).ErrorCode);
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_OFFSET", new { offsetInto = "PRINCIPAL_IN_SEQUENCE" });
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/ctr/contracts", draftBody)).ErrorCode);

        // ------------------------------------------------------------------ a first draft is cancelled: the deal goes back to DEPOSITED
        var first = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/contracts", draftBody), Created);
        Assert.Equal("CONTRACT_DRAFTING", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));
        Assert.Equal("CTR_DEAL_NOT_READY", (await clerk.Post("/api/v1/ctr/contracts", draftBody)).ErrorCode);   // one contract per deal
        Assert.Equal("CANCELLED", Status(await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{first.Id}/cancel",
            new { rowVersion = Rv(first), reason = "Soạn lại theo mẫu mới" }), Ok)));
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));

        // ------------------------------------------------------------------ the contract: values from the quotation, version 1 hashed
        var c = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/contracts", draftBody), Created);
        var id = c.Id;
        Assert.StartsWith("HD", c.Data.GetProperty("contractNo").GetString());
        Assert.Equal("DRAFT", Status(c));
        // custom-field filter on the contract list (ADR-084): only the contract holding the value, within the caller's scope
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/custom-fields/definitions", new { entityType = "CONTRACT", processingPurpose = "Kiểm thử", fieldCode = "NGAN_HANG_BL",
            label = "Ngân hàng bảo lãnh", dataType = "TEXT" }), Created);
        await TenantScenario.Ok(clerk.Put($"/api/v1/core/custom-fields/values/CONTRACT/{id}", new { values = new { NGAN_HANG_BL = "Vietcombank" } }), Ok);
        Assert.Equal([id], (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts?cf.NGAN_HANG_BL=vietcom"), Ok)).Data.GetProperty("items")
            .EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToArray());
        Assert.Equal(2, (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts"), Ok)).Data.GetProperty("items").GetArrayLength());
        // ADR-105: the contract pickers search by contract number.
        Assert.Equal([id], (await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts?q={c.Data.GetProperty("contractNo").GetString()}"), Ok)).Data
            .GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToArray());
        Assert.Equal(0, (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts?q=KHONG-CO"), Ok)).Data.GetProperty("items").GetArrayLength());
        // ADR-096: "empty" filter = contracts without a value; an internal-tracking field (lockAfterSign = false) stays editable after signing
        var emptyBl = (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts?cf.NGAN_HANG_BL.empty=true"), Ok)).Data.GetProperty("items")
            .EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToArray();
        Assert.Single(emptyBl);
        Assert.DoesNotContain(id, emptyBl);
        Assert.Equal("VALIDATION_ERROR", (await clerk.Get("/api/v1/ctr/contracts?cf.NGAN_HANG_BL=x&cf.NGAN_HANG_BL.empty=true")).ErrorCode);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/custom-fields/definitions", new { entityType = "CONTRACT", processingPurpose = "Theo dõi nội bộ",
            fieldCode = "GHI_CHU_NB", label = "Ghi chú nội bộ", dataType = "TEXT", lockAfterSign = false }), Created);
        Assert.Equal(accepted.Data.GetProperty("netPriceExVat").GetDecimal(), c.Data.GetProperty("contractValueExVat").GetDecimal());
        Assert.Equal(accepted.Data.GetProperty("vatAmount").GetDecimal(), c.Data.GetProperty("vatAmount").GetDecimal());
        var v1 = c.Data.GetProperty("versions")[0];
        Assert.Equal(64, v1.GetProperty("contentSha256").GetString()!.Length);
        var snap = v1.GetProperty("snapshot");
        Assert.Equal(300_000_000m, snap.GetProperty("depositsPaid").GetDecimal());
        var planned = snap.GetProperty("schedule").EnumerateArray().ToList();
        var incVat = c.Data.GetProperty("contractValueIncVat").GetDecimal();   // the plan has no maintenance-fee line (collected at handover)
        Assert.Equal(totalPrice - accepted.Data.GetProperty("maintenanceFee").GetDecimal(), incVat);
        Assert.Equal(incVat, planned.Sum(x => x.GetProperty("amountDue").GetDecimal()) + 300_000_000m);   // the deposit is deducted, nothing lost
        Assert.True(planned[0].GetProperty("amountDue").GetDecimal() < planned[0].GetProperty("principalExVat").GetDecimal()
                                                                   + planned[0].GetProperty("vat").GetDecimal());

        // ------------------------------------------------------------------ checks: gate at DEPOSIT and no signing authority ⇒ FAIL, stays DRAFT
        var failed = await clerk.Post($"/api/v1/ctr/contracts/{id}/checks/run", new { rowVersion = Rv(c), submitForReview = true });
        Assert.Equal("CTR_CHECK_FAILED", failed.ErrorCode);
        var afterFail = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok);
        Assert.Equal("DRAFT", Status(afterFail));
        var results = afterFail.Data.GetProperty("latestChecks").EnumerateArray()
            .ToDictionary(x => x.GetProperty("checkCode").GetString()!, x => x.GetProperty("result").GetString()!);
        Assert.Equal(10, results.Count);
        Assert.Equal("FAIL", results["SALES_GATE_CONTRACT"]);
        Assert.Equal("FAIL", results["SIGNING_AUTHORITY"]);
        Assert.Equal("WARN", results["PARTY_MATCH"]);   // identity documents entered, not verified yet
        Assert.All(new[] { "PROPERTY_AVAILABLE", "PRICE_MATCH_QUOTATION", "POLICY_VALID", "SCHEDULE_MATCH", "PAYMENT_CAPS", "FOREIGN_ELIGIBILITY",
            "TEMPLATE_CURRENT" }, k => Assert.Equal("PASS", results[k]));

        // ------------------------------------------------------------------ signing authority: maker–checker, nobody authorises themselves
        var authRole = await RoleAsync(t, "SIGNING_ADMIN", "core.signingauthority.view", "core.signingauthority.manage", "doc.document.view",
            "doc.document.upload");
        var auth1 = await UserWithRoleAsync(t, "sigadmin1", authRole);
        var auth2 = await UserWithRoleAsync(t, "sigadmin2", authRole);
        await auth1.StepUp(TenantScenario.NewPassword);
        await auth2.StepUp(TenantScenario.NewPassword);
        var authDoc = await Upload(auth1, "Giay uy quyen ky HDMB", "LEGAL");
        var authority = new { legalEntityId = t.LegalEntityId, userId = await UserId(director), documentScope = "SALE_CONTRACT", maxAmount = 10_000_000_000m,
            authorizationDocNo = "UQ-01/2026", documentId = authDoc, validFrom = Today };
        Assert.Equal("SOD_VIOLATION", (await auth1.Post("/api/v1/core/signing-authorities", authority with { userId = await UserId(auth1) })).ErrorCode);
        var sa = await TenantScenario.Ok(auth1.Post("/api/v1/core/signing-authorities", authority), Created);
        Assert.Equal("PENDING_APPROVAL", Status(sa));
        Assert.Equal("SOD_VIOLATION", (await auth1.Post($"/api/v1/core/signing-authorities/{sa.Id}/approve")).ErrorCode);
        Assert.Equal("ACTIVE", Status(await TenantScenario.Ok(auth2.Post($"/api/v1/core/signing-authorities/{sa.Id}/approve"), Ok)));
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "CONTRACT");

        var inReview = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{id}/checks/run", new { rowVersion = Rv(afterFail), submitForReview = true }),
            Ok);
        Assert.Equal("LEGAL_REVIEW", Status(inReview));
        Assert.Equal("INVALID_TRANSITION", (await clerk.Post($"/api/v1/ctr/contracts/{id}/versions", new { rowVersion = Rv(inReview),
            changeNote = "Sửa phụ lục" })).ErrorCode);   // content is frozen once out of DRAFT

        // ------------------------------------------------------------------ legal review: warnings need a note; approval goes to the workflow
        Assert.Equal("FORBIDDEN", (await clerk.Post($"/api/v1/ctr/contracts/{id}/legal-review", new { rowVersion = Rv(inReview), decision = "APPROVE",
            note = "ok" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await legal.Post($"/api/v1/ctr/contracts/{id}/legal-review", new { rowVersion = Rv(inReview),
            decision = "APPROVE" })).ErrorCode);
        var reviewed = await TenantScenario.Ok(legal.Post($"/api/v1/ctr/contracts/{id}/legal-review", new { rowVersion = Rv(inReview), decision = "APPROVE",
            note = "Đã đối chiếu bản gốc CCCD của khách tại quầy." }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(reviewed));
        Assert.Equal(await UserId(legal), reviewed.Data.GetProperty("legalReviewedBy").GetInt64());
        await TenantScenario.Ok(ActAsync(legalHead, "SALE_CONTRACT", id, "APPROVE", "Đồng ý ký"), Ok);
        var approved = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{id}"), Ok);
        Assert.Equal("APPROVED", Status(approved));
        Assert.Equal(1, approved.Data.GetProperty("approvedVersionNo").GetInt32());

        // ------------------------------------------------------------------ signed copy: recorded by one person, verified by another (step-up)
        var scan = await Upload(clerk, "HDMB A-1201 da ky", "CONTRACT");
        Assert.Equal("VALIDATION_ERROR", (await clerk.Post($"/api/v1/ctr/contracts/{id}/record-signed", new { rowVersion = Rv(approved),
            signedDate = BusinessToday.AddDays(1).ToString("yyyy-MM-dd"), signedDocumentId = scan })).ErrorCode);
        var byVerifier = await TenantScenario.Ok(verifier.Post($"/api/v1/ctr/contracts/{id}/record-signed", new { rowVersion = Rv(approved), signedDate = Today,
            signedDocumentId = scan }), Ok);
        Assert.Equal("STEP_UP_REQUIRED", (await verifier.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(byVerifier) })).ErrorCode);
        await verifier.StepUp(TenantScenario.NewPassword);
        Assert.Equal("SOD_VIOLATION", (await verifier.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(byVerifier) })).ErrorCode);
        var recorded = await TenantScenario.Ok(clerk.Post($"/api/v1/ctr/contracts/{id}/record-signed", new { rowVersion = Rv(byVerifier), signedDate = Today,
            signedDocumentId = scan }), Ok);
        Assert.Equal("FORBIDDEN", (await clerk.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(recorded) })).ErrorCode);
        // ADR-122 (LD-014): an active legal hold on the deal refuses recording / verifying the signed contract until it is lifted four-eyes
        var liftHold = await LegalHoldTests.PlaceOnChainAsync(db.Api, t, p1, tx);
        Assert.Equal("LEGAL_HOLD_ACTIVE", (await verifier.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(recorded) })).ErrorCode);
        Assert.Equal("LEGAL_HOLD_ACTIVE", (await clerk.Post($"/api/v1/ctr/contracts/{id}/record-signed", new { rowVersion = Rv(recorded), signedDate = Today,
            signedDocumentId = scan })).ErrorCode);
        await liftHold();
        var signedC = await TenantScenario.Ok(verifier.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(recorded) }), Ok);
        Assert.Equal("SIGNED", Status(signedC));
        Assert.Equal(Today, signedC.Data.GetProperty("effectiveDate").GetString());
        Assert.Equal("WET", signedC.Data.GetProperty("signatureMethod").GetString());
        Assert.Equal("INVALID_TRANSITION", (await clerk.Post($"/api/v1/ctr/contracts/{id}/cancel", new { rowVersion = Rv(signedC),
            reason = "Không còn hủy được" })).ErrorCode);
        // ADR-096 (BQ-172): a custom field merged into the contract is locked once signed (amendment instead); internal tracking is not.
        Assert.Equal("CF_LOCKED_AFTER_SIGN", (await clerk.Put($"/api/v1/core/custom-fields/values/CONTRACT/{id}",
            new { values = new { NGAN_HANG_BL = "BIDV" } })).ErrorCode);
        await TenantScenario.Ok(clerk.Put($"/api/v1/core/custom-fields/values/CONTRACT/{id}", new { values = new { GHI_CHU_NB = "Khách hẹn nhận nhà quý 3" } }), Ok);

        // ------------------------------------------------------------------ the deal, the property, the deposit and the schedules moved together
        var deal = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok);
        Assert.Equal("CONTRACT_SIGNED", Status(deal));
        Assert.Equal("CONTRACT_SIGNED", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p1}"), Ok)).Data.GetProperty("statuses")
            .GetProperty("sales").GetString());
        Assert.Equal("APPLIED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{dep.Id}"), Ok)));
        var schedules = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data.EnumerateArray().ToList();
        Assert.Equal(2, schedules.Count);
        var current = schedules[0];
        Assert.Equal(("CONTRACT", 2, true, "ACTIVE"), (current.GetProperty("scheduleKind").GetString(), current.GetProperty("versionNo").GetInt32(),
            current.GetProperty("isCurrent").GetBoolean(), current.GetProperty("status").GetString()));
        Assert.Equal(incVat, current.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(300_000_000m, current.GetProperty("totalPaid").GetDecimal());
        var lines = current.GetProperty("installments").EnumerateArray().ToList();
        var carried = lines.Single(x => x.GetProperty("component").GetString() == "DEPOSIT");
        Assert.Equal((0, "PAID", 300_000_000m), (carried.GetProperty("seqNo").GetInt32(), carried.GetProperty("status").GetString(),
            carried.GetProperty("amountPaid").GetDecimal()));
        Assert.Equal(planned.Count(x => x.GetProperty("amountDue").GetDecimal() > 0), lines.Count - 1);
        Assert.Contains(lines, x => x.GetProperty("triggerType").GetString() == "ON_SIGNING" && x.GetProperty("dueDate").GetString() == Today
                                    && x.GetProperty("status").GetString() == "DUE");
        var old = schedules[1];
        Assert.Equal(("DEPOSIT", "SUPERSEDED", false), (old.GetProperty("scheduleKind").GetString(), old.GetProperty("status").GetString(),
            old.GetProperty("isCurrent").GetBoolean()));
        Assert.Empty(old.GetProperty("installments").EnumerateArray());
        var list = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts?transactionId={tx}"), Ok);
        Assert.Equal(2, list.Data.GetProperty("items").GetArrayLength());

        // ------------------------------------------------------------------ ADR-127: payment progress, summary, settled filter, sort (contract list page)
        var progress = (await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/progress?ids={id}"), Ok)).Data.EnumerateArray().Single();
        var liveDue = lines.Where(x => x.GetProperty("status").GetString() is not ("CANCELLED" or "SUPERSEDED")).Sum(x => x.GetProperty("amountDue").GetDecimal());
        Assert.Equal((id, true, 300_000_000m, liveDue, false), (progress.GetProperty("contractId").GetInt64(), progress.GetProperty("hasSchedule").GetBoolean(),
            progress.GetProperty("paid").GetDecimal(), progress.GetProperty("due").GetDecimal(), progress.GetProperty("settled").GetBoolean()));
        Assert.Equal(liveDue - 300_000_000m, progress.GetProperty("outstanding").GetDecimal());
        var ctrSummary = (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts/summary"), Ok)).Data;
        var ctrByStatus = ctrSummary.GetProperty("byStatus");
        Assert.Equal(ctrSummary.GetProperty("total").GetInt32(), ctrByStatus.EnumerateObject().Sum(x => x.Value.GetInt32()));
        Assert.True(ctrByStatus.GetProperty("SIGNED").GetInt32() >= 1);
        Assert.Equal(0, ctrSummary.GetProperty("settled").GetInt32()); // only the deposit is paid
        Assert.True(ctrSummary.GetProperty("signedValueIncVat").GetDecimal() >= incVat);
        Assert.Equal(0, (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts?settled=true"), Ok)).Data.GetProperty("total").GetInt32());
        // several statuses at once (KPI tile groups): SIGNED + CANCELLED = both contracts of this deal; an unknown one is rejected
        Assert.Equal(2, (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts?status=SIGNED,CANCELLED"), Ok)).Data.GetProperty("total").GetInt32());
        Assert.Equal("VALIDATION_ERROR", (await clerk.Get("/api/v1/ctr/contracts?status=SIGNED,NOPE")).ErrorCode);
        var byValue = (await TenantScenario.Ok(clerk.Get("/api/v1/ctr/contracts?sort=-value&pageSize=200"), Ok)).Data.GetProperty("items").EnumerateArray()
            .Select(x => x.GetProperty("contractValueIncVat").GetDecimal()).ToList();
        Assert.Equal(byValue.OrderByDescending(x => x).ToList(), byValue);
        Assert.Equal("VALIDATION_ERROR", (await clerk.Get("/api/v1/ctr/contracts?sort=status;drop")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await clerk.Get($"/api/v1/ctr/contracts/progress?ids={string.Join(',', Enumerable.Range(1, 201))}")).ErrorCode);

        // ------------------------------------------------------------------ ADR-089: method, wording and penalty policy copied at signing
        Assert.Equal(("Tiêu chuẩn", methodPolicy, 1), (current.GetProperty("paymentMethodName").GetString(), current.GetProperty("penaltyPolicyId").GetInt64(),
            current.GetProperty("penaltyPolicyVersionNo").GetInt32()));
        Assert.Equal((methodId, methodPolicy), (signedC.Data.GetProperty("paymentMethod").GetProperty("id").GetInt64(),
            signedC.Data.GetProperty("paymentMethod").GetProperty("penalty").GetProperty("policyId").GetInt64()));
        var onHandover = lines.Single(x => x.GetProperty("triggerType").GetString() == "ON_HANDOVER");
        Assert.Equal((OnHandoverTerm, JsonValueKind.Null), (onHandover.GetProperty("dueTermText").GetString(), onHandover.GetProperty("dueDate").ValueKind));
        Assert.Equal(OnCertificateTerm, lines.Single(x => x.GetProperty("triggerType").GetString() == "ON_CERTIFICATE").GetProperty("dueTermText").GetString());
        // the calculator uses the policy of the signed method, not the project policy the general resolution would pick
        var onHandoverId = onHandover.GetProperty("id").GetInt64();
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync("UPDATE col.Installment SET DueDate = @d WHERE Id = @onHandoverId",
            new { onHandoverId, d = BusinessToday.AddDays(-20).ToDateTime(TimeOnly.MinValue) }));
        var signedPreview = (await TenantScenario.Ok(penalty.Lead.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok)).Data
            .GetProperty("lines").EnumerateArray().Single(x => x.GetProperty("installmentId").GetInt64() == onHandoverId);
        Assert.Equal(("CALCULATED", methodPolicy), (signedPreview.GetProperty("outcome").GetString(), signedPreview.GetProperty("policyId").GetInt64()));
        Assert.Equal(15, signedPreview.GetProperty("accrualDays").GetInt32());   // 5 grace days, then AFTER_GRACE
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync("UPDATE col.Installment SET DueDate = NULL WHERE Id = @onHandoverId",
            new { onHandoverId }));

        // a later version of the method with other wording changes nothing of the signed contract
        var methodV3 = await ApprovedMethodVersionAsync(pm, director, methodId, methodPolicy, 3, "Khi Bên Bán gửi thông báo bàn giao lần thứ nhất");
        Assert.NotEqual(methodId, methodV3);
        Assert.Equal(OnHandoverTerm, (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0]
            .GetProperty("installments").EnumerateArray().Single(x => x.GetProperty("triggerType").GetString() == "ON_HANDOVER")
            .GetProperty("dueTermText").GetString());

        // ------------------------------------------------------------------ HĐMB generated from the signed contract (ADR-085, DocumentGenerationChainTests.cs)
        var docs = await DocGenKitAsync(t);
        await SaleContractDocumentAsync(docs, sales, pm, id, tx, p1, custA, accepted.Data);

        // ------------------------------------------------------------------ collection on the contract schedule (ADR-021)
        var collectorRole = await RoleAsync(t, "COLLECTOR", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "col.receipt.allocate", "col.allocation.reverse");
        var collector = await UserWithRoleAsync(t, "collector", collectorRole);
        var controller = await UserWithRoleAsync(t, "controller", collectorRole);
        var due = lines.Single(x => x.GetProperty("triggerType").GetString() == "ON_SIGNING");
        var dueId = due.GetProperty("id").GetInt64();
        var dueAmount = due.GetProperty("amountDue").GetDecimal();
        Assert.True(dueAmount > 150_000_000m);
        async Task<JsonElement> Installment(long instId) => (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data
            .EnumerateArray().First().GetProperty("installments").EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == instId);
        async Task<(string, decimal)> DueState() { var i = await Installment(dueId); return (i.GetProperty("status").GetString()!, i.GetProperty("amountPaid").GetDecimal()); }

        // no approved COL_ALLOCATION_ORDER: the confirmed money waits on the receipt (BQ-63)
        var r1 = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 100_000_000m, bankReference = "FT26COL1" }), Created);
        var c1 = await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r1.Id}/confirm"), Ok);
        Assert.Equal(0m, c1.Data.GetProperty("allocatedAmount").GetDecimal());
        Assert.Contains("COL_ALLOCATION_ORDER", c1.Data.GetProperty("allocationNote").GetString());
        var waiting = await TenantScenario.Ok(collector.Get($"/api/v1/pay/receipts?transactionId={tx}&unallocatedOnly=true"), Ok);
        Assert.Equal([r1.Id], waiting.Data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToList());

        // the approved rule allocates the next receipt to what is due, oldest first; nothing goes to installments not yet due
        await ApproveRuleAsync(maker, approver, t, "COL_ALLOCATION_ORDER", new { order = "DUE_DATE_THEN_SEQ", components = new[] { "PRINCIPAL" },
            allowPrepayment = false });
        var r2 = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "CASH", receivedDate = Today,
            amount = 50_000_000m }), Created);
        var c2 = await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r2.Id}/confirm"), Ok);
        Assert.Equal(50_000_000m, c2.Data.GetProperty("allocatedAmount").GetDecimal());
        var ruleLine = c2.Data.GetProperty("allocations").EnumerateArray().Single();
        Assert.Equal((dueId, "RULE"), (ruleLine.GetProperty("installmentId").GetInt64(), ruleLine.GetProperty("method").GetString()));
        Assert.Equal(("PARTIALLY_PAID", 50_000_000m), await DueState());

        // by hand: the waiting money of receipt 1, within what is left on the receipt and on the installment, open installments only
        var depositInst = carried.GetProperty("id").GetInt64();
        Assert.Equal("FORBIDDEN", (await cashier.Post($"/api/v1/pay/receipts/{r1.Id}/allocations",
            new { lines = new[] { new { installmentId = dueId, amount = 1m } } })).ErrorCode);
        Assert.Equal("COL_ALLOCATION_EXCEEDS", (await collector.Post($"/api/v1/pay/receipts/{r1.Id}/allocations",
            new { lines = new[] { new { installmentId = dueId, amount = 100_000_001m } } })).ErrorCode);
        Assert.Equal("COL_ALLOCATION_INVALID", (await collector.Post($"/api/v1/pay/receipts/{r1.Id}/allocations",
            new { lines = new[] { new { installmentId = depositInst, amount = 1m } } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await collector.Post($"/api/v1/pay/receipts/{r1.Id}/allocations",
            new { lines = new[] { new { installmentId = dueId, amount = 0.5m } } })).ErrorCode);
        var a1 = await TenantScenario.Ok(collector.Post($"/api/v1/pay/receipts/{r1.Id}/allocations",
            new { lines = new[] { new { installmentId = dueId, amount = 100_000_000m } }, note = "Khách xác nhận nộp cho đợt ký HĐ" }), Ok);
        Assert.Equal(0m, a1.Data.GetProperty("unallocated").GetDecimal());
        var manualLine = a1.Data.GetProperty("allocations").EnumerateArray().Single();
        Assert.Equal("MANUAL", manualLine.GetProperty("method").GetString());
        Assert.Equal(("PARTIALLY_PAID", 150_000_000m), await DueState());

        // receivables by installment
        var aging = await TenantScenario.Ok(collector.Get("/api/v1/col/installments"), Ok);
        var row = aging.Data.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == dueId);
        Assert.Equal(dueAmount - 150_000_000m, row.GetProperty("outstanding").GetDecimal());
        Assert.False(string.IsNullOrEmpty(row.GetProperty("transactionNo").GetString()));
        Assert.Equal(0m, aging.Data.GetProperty("totals").GetProperty("overdueOutstanding").GetDecimal());
        Assert.DoesNotContain(aging.Data.GetProperty("items").EnumerateArray(), x => x.GetProperty("component").GetString() == "DEPOSIT");

        // reversal: step-up, a second person, a reason; never twice, never a deposit installment
        var manualId = manualLine.GetProperty("id").GetInt64();
        Assert.Equal("STEP_UP_REQUIRED", (await controller.Post($"/api/v1/pay/allocations/{manualId}/reverse", new { reason = "Khớp nhầm giao dịch" })).ErrorCode);
        await collector.StepUp(TenantScenario.NewPassword);
        Assert.Equal("SOD_VIOLATION", (await collector.Post($"/api/v1/pay/allocations/{manualId}/reverse", new { reason = "Khớp nhầm giao dịch" })).ErrorCode);
        await controller.StepUp(TenantScenario.NewPassword);
        Assert.Equal("VALIDATION_ERROR", (await controller.Post($"/api/v1/pay/allocations/{manualId}/reverse", new { reason = "x" })).ErrorCode);
        var rev = await TenantScenario.Ok(controller.Post($"/api/v1/pay/allocations/{manualId}/reverse", new { reason = "Khớp nhầm giao dịch" }), Ok);
        Assert.Equal(100_000_000m, rev.Data.GetProperty("unallocated").GetDecimal());
        var revLines = rev.Data.GetProperty("allocations").EnumerateArray().ToList();
        Assert.True(revLines.Single(x => x.GetProperty("id").GetInt64() == manualId).GetProperty("reversed").GetBoolean());
        var negative = revLines.Single(x => x.GetProperty("reversalOfId").ValueKind == JsonValueKind.Number);
        Assert.Equal((-100_000_000m, "REVERSAL", manualId), (negative.GetProperty("amount").GetDecimal(), negative.GetProperty("method").GetString(),
            negative.GetProperty("reversalOfId").GetInt64()));
        Assert.Equal(("PARTIALLY_PAID", 50_000_000m), await DueState());
        Assert.Equal("INVALID_TRANSITION", (await controller.Post($"/api/v1/pay/allocations/{manualId}/reverse", new { reason = "Đảo lần hai" })).ErrorCode);
        var depositAllocation = (await TenantScenario.Ok(collector.Get($"/api/v1/pay/receipts/{receipt.Id}"), Ok)).Data.GetProperty("allocations")
            .EnumerateArray().Single().GetProperty("id").GetInt64();
        Assert.Equal("COL_REVERSAL_DEPOSIT", (await controller.Post($"/api/v1/pay/allocations/{depositAllocation}/reverse",
            new { reason = "Đảo tiền cọc" })).ErrorCode);
        // a rule line is reversed by someone other than the confirmer; the installment reopens to DUE
        await TenantScenario.Ok(controller.Post($"/api/v1/pay/allocations/{ruleLine.GetProperty("id").GetInt64()}/reverse",
            new { reason = "Phiếu tiền mặt ghi nhầm giao dịch" }), Ok);
        Assert.Equal(("DUE", 0m), await DueState());

        // ------------------------------------------------------------------ guards below the application
        var scheduleId = current.GetProperty("id").GetInt64();
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            async Task Throws(int number, string sql, object? p = null) =>
                Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p))).Number);
            await Throws(230, "UPDATE ctr.Contract SET ContractValueExVat = 1 WHERE Id = @id", new { id });
            await Throws(229, "DELETE FROM ctr.Contract WHERE Id = @id", new { id });
            await Throws(229, "UPDATE ctr.ContractVersion SET ChangeNote = N'sửa' WHERE ContractId = @id", new { id });
            await Throws(229, "UPDATE ctr.ContractCheck SET Result = 'PASS' WHERE ContractId = @id", new { id });
            await Throws(51096, "UPDATE ctr.Contract SET Status = 'DRAFT' WHERE Id = @id", new { id });
            await Throws(51097, "UPDATE ctr.Contract SET SignedDate = '2026-01-01' WHERE Id = @id", new { id });
            await Throws(51098, "UPDATE ctr.ContractTemplate SET Status = 'DRAFT' WHERE Id = @Id", new { tpl.Id });
            await Throws(51099, "UPDATE core.SigningAuthority SET Status = 'PENDING_APPROVAL' WHERE Id = @Id", new { sa.Id });
            await Throws(230, "UPDATE core.SigningAuthority SET MaxAmount = 1 WHERE Id = @Id", new { sa.Id });
            await Throws(51100, """
                INSERT INTO col.Installment (TenantId, LegalEntityId, ScheduleId, TransactionId, ProjectId, SeqNo, InstallmentName, Component, TriggerType,
                    AmountDue, AmountPaid, Status)
                SELECT TenantId, LegalEntityId, Id, TransactionId, ProjectId, 99, N'Tiền tự ghi', 'OTHER', 'MANUAL', 10, 10, 'NOT_DUE'
                FROM col.PaymentSchedule WHERE Id = @scheduleId
                """, new { scheduleId });
            await Throws(51101, "EXEC col.usp_MoveDepositInstallments @FromScheduleId = @scheduleId, @ToScheduleId = @scheduleId, @UserId = 1, @Reason = N'x'",
                new { scheduleId });
            var collectorId = await UserId(collector);
            var r1Line = (await rt.QueryAsync<long>("SELECT Id FROM col.InstallmentAllocation WHERE ReceiptVoucherId = @Id AND Method = 'MANUAL'", new { r1.Id }))
                .Single();
            await Throws(51102, "EXEC col.usp_ReverseAllocation @AllocationId = @r1Line, @UserId = 1, @At = '2026-12-17', @Today = '2026-12-17', @Reason = N'Đảo lại'",
                new { r1Line });   // already reversed
            await Throws(51093, """
                EXEC col.usp_AllocateReceipt @ReceiptId = @Id, @InstallmentId = @depositInst, @Amount = 1, @UserId = @collectorId, @At = '2026-12-17',
                    @Today = '2026-12-17'
                """, new { r1.Id, depositInst, collectorId });   // a paid installment takes no more
            await Throws(229, "UPDATE col.InstallmentAllocation SET Amount = 1 WHERE ReceiptVoucherId = @Id", new { r1.Id });
        }

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var events = (await sys.QueryAsync<string>("SELECT EventType FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType LIKE 'Contract.%'",
            new { tenantId })).ToList();
        Assert.Equal(["Contract.Approved", "Contract.Signed"], events.Order().ToList());
        var colEvents = (await sys.QueryAsync<string>("""
            SELECT EventType FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType IN ('Receipt.Allocated', 'Allocation.Reversed')
            """, new { tenantId })).ToList();
        Assert.Equal(["Allocation.Reversed", "Allocation.Reversed", "Receipt.Allocated"], colEvents.Order().ToList());
        var changes = (await sys.QueryAsync<string>($"""
            SELECT {SqlCompat.JsonValue("PayloadJson", "$.toStatus")} FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'Transaction.StatusChanged'
            """, new { tenantId })).ToList();
        Assert.Contains("CONTRACT_SIGNED", changes);
        Assert.Equal(2, changes.Count(x => x == "CONTRACT_DRAFTING"));

        // ------------------------------------------------------------------ handover of the contracted unit (Sprint 15, HandoverTests.cs)
        var arrange = new HandoverArrange(t, tenantId, pm, director, maker, approver, cashier, accountant, collector, controller, auth1, auth2, p1,
            tx, id, dueId, dueAmount, r1.Id, r2.Id, docs);
        await HandoverFlowAsync(arrange);

        // ------------------------------------------------------------------ construction milestone dates a MILESTONE installment (Sprint 27, ConstructionTests.cs)
        await MilestoneFlowAsync(arrange);

        // ------------------------------------------------------------------ AI drafts: ticket reply, payment reminder (ADR-072, AiDraftTests.cs)
        await AiDraftFlowAsync(arrange);

        // ------------------------------------------------------------------ automation rules on the chain's events (ADR-081, SalesAutomationTests.cs)
        await AutomationEventFlowAsync(arrange);

        // ------------------------------------------------------------------ Idempotency-Key on a money document (ADR-053)
        var receiptBody = new { transactionId = tx, receiptChannel = "BANK_TRANSFER", receivedDate = Today, amount = 1_000_000m, bankReference = "FT26IDEM" };
        cashier.IdempotencyKey = "receipt-" + Guid.NewGuid().ToString("N");
        Assert.Equal("VALIDATION_ERROR", (await cashier.Post("/api/v1/pay/receipts", receiptBody with { amount = -1m })).ErrorCode);   // a failure releases the key
        var once = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", receiptBody), Created);
        var again = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", receiptBody), Created);   // replayed, not created twice
        Assert.Equal(once.Id, again.Id);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", (await cashier.Post("/api/v1/pay/receipts", receiptBody with { amount = 2_000_000m })).ErrorCode);
        cashier.IdempotencyKey = "short-key";
        Assert.Equal("VALIDATION_ERROR", (await cashier.Post("/api/v1/pay/receipts", receiptBody)).ErrorCode);
        cashier.IdempotencyKey = null;

        // Enforced (the production default, ADR-060): a numbered-document POST without a key is 428 and creates nothing; other POSTs are unaffected.
        using (var strictApi = Api.WithWebHostBuilder(b => b.UseSetting("Idempotency:Enforce", "true")))
        {
            var strict = new ApiUser(strictApi.CreateClient()) { AccessToken = cashier.AccessToken, LegalEntityHeader = cashier.LegalEntityHeader };
            var missing = await strict.Post("/api/v1/pay/receipts", receiptBody with { bankReference = "FT26STRICT" });
            Assert.Equal((System.Net.HttpStatusCode)428, missing.Status);
            Assert.Equal("IDEMPOTENCY_KEY_REQUIRED", missing.ErrorCode);
            Assert.Equal("IDEMPOTENCY_KEY_REQUIRED", (await strict.Post("/api/v1/crm/customers", new { fullName = "x" })).ErrorCode);   // every business POST (ADR-063)
            Assert.NotEqual("IDEMPOTENCY_KEY_REQUIRED", (await strict.Post("/api/v1/auth/logout")).ErrorCode);   // account routes are exempt
            strict.IdempotencyKey = "strict-" + Guid.NewGuid().ToString("N");
            await TenantScenario.Ok(strict.Post("/api/v1/pay/receipts", receiptBody with { bankReference = "FT26STRICT" }), Created);
            Assert.Equal(1, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pay.ReceiptVoucher WHERE TenantId = @tenantId AND BankReference = 'FT26STRICT'", new { tenantId }));
        }
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pay.ReceiptVoucher WHERE TenantId = @tenantId AND BankReference = 'FT26IDEM'", new { tenantId }));
        Assert.Equal(2, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.IdempotencyRecord WHERE TenantId = @tenantId AND StatusCode = 201", new { tenantId }));

        // ------------------------------------------------------------------ payment-due reminders by SMS (ADR-065): a person sends, once per installment
        var reminderRole = await RoleAsync(t, "REMINDER", "prj.project.view", "col.reminder.send");
        var reminder = await UserWithRoleAsync(t, "reminder", reminderRole);
        Assert.Equal("FORBIDDEN", (await cashier.Get("/api/v1/col/reminders")).ErrorCode);
        var dueList = await TenantScenario.Ok(reminder.Get("/api/v1/col/reminders?daysAhead=60"), Ok);
        Assert.True(dueList.Data.GetArrayLength() > 0, dueList.ToString());
        Assert.Equal("VALIDATION_ERROR", (await reminder.Post("/api/v1/col/reminders/send", new { channel = "SMS", daysAhead = 60 })).ErrorCode);
        var smsText = "Kinh gui {customer}: dot {installment} cua giao dich {transaction} so tien {amount} dong den han {dueDate}.";
        var remind1 = await TenantScenario.Ok(reminder.Post("/api/v1/col/reminders/send", new { channel = "SMS", daysAhead = 60, smsText }), Ok);
        var sentNow = remind1.Data.GetProperty("sent").GetInt32();
        Assert.True(sentNow > 0, remind1.ToString());
        Assert.Contains(Api.Providers.Calls, c => c.Url.Contains("esms.vn") && c.Body.Contains("cua giao dich"));
        var remind2 = await TenantScenario.Ok(reminder.Post("/api/v1/col/reminders/send", new { channel = "SMS", daysAhead = 60, smsText }), Ok);
        Assert.Equal(0, remind2.Data.GetProperty("sent").GetInt32());   // never reminded twice
        Assert.Equal(sentNow, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM col.Installment WHERE TenantId = @tenantId AND ReminderSentAt IS NOT NULL", new { tenantId }));

        // ------------------------------------------------------------------ the same reminder as a scheduled automation (ADR-066)
        var autoRole = await RoleAsync(t, "AUTO_MSG", "core.messaging.manage");
        var auto = await UserWithRoleAsync(t, "automsg", autoRole);
        var firstDue = DateOnly.Parse(dueList.Data[0].GetProperty("dueDate").GetString()!);
        var vnToday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var daysBefore = Math.Max(0, firstDue.DayNumber - vnToday.DayNumber);
        await TenantScenario.Ok(auto.Put("/api/v1/core/automations/PAYMENT_DUE", new { isEnabled = true, channel = "SMS", daysBefore, sendHour = 7,
            smsText = "Tu dong: {customer_name} dot {installment_name} so tien {amount} den han {due_date}" }), Ok);
        if (firstDue >= vnToday && DateTime.UtcNow.AddHours(7).Hour >= 7)
        {
            // The daily scheduler runs in the API host (no landbase_system role): it must put the tenant's legal entities in the data context,
            // otherwise RLS hides col.Installment and nothing is ever sent (regression test).
            await using (var scope = Api.Services.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<LandBase.Platform.Abstractions.ScopedDataContextAccessor>()
                    .Set(LandBase.Platform.Abstractions.DataContext.System(null, "test-payment-due"));
                await scope.ServiceProvider.GetRequiredService<LandBase.Platform.Notifications.MessageAutomationJob>().RunAsync(default);
            }
            Assert.Contains(Api.Providers.Calls, c => c.Url.Contains("esms.vn") && c.Body.Contains("Tu dong:"));
            Assert.True(await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.MessageAutomationSent WHERE TenantId = @tenantId AND Code = 'PAYMENT_DUE' AND Status = 'SENT'",
                new { tenantId }) >= 1);
            var autoRun2 = await TenantScenario.Ok(auto.Post("/api/v1/core/automations/PAYMENT_DUE/run"), Ok);
            Assert.Equal(0, autoRun2.Data.GetProperty("sent").GetInt32());      // one message per installment and due date
        }
        Assert.Equal("AUTOMATION_DISABLED", (await auto.Post("/api/v1/core/automations/HANDOVER_APPOINTMENT/run")).ErrorCode);   // off by default
    }
}
