using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;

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
    public async Task Sale_contract_is_drafted_checked_reviewed_approved_signed_and_replaces_the_deposit_schedule()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, _, tower, units, planId, custA, _) = await ArrangeAsync(1);
        var p1 = units[0];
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

        // ------------------------------------------------------------------ a deposited deal: hold, quotation, deposit paid through two-person receipts
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = planId, customerId = custA,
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
        var signedC = await TenantScenario.Ok(verifier.Post($"/api/v1/ctr/contracts/{id}/verify-signed", new { rowVersion = Rv(recorded) }), Ok);
        Assert.Equal("SIGNED", Status(signedC));
        Assert.Equal(Today, signedC.Data.GetProperty("effectiveDate").GetString());
        Assert.Equal("WET", signedC.Data.GetProperty("signatureMethod").GetString());
        Assert.Equal("INVALID_TRANSITION", (await clerk.Post($"/api/v1/ctr/contracts/{id}/cancel", new { rowVersion = Rv(signedC),
            reason = "Không còn hủy được" })).ErrorCode);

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

        // ------------------------------------------------------------------ guards below the application
        var scheduleId = current.GetProperty("id").GetInt64();
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync("EXEC sys.sp_set_session_context N'TenantId', @tenantId; EXEC sys.sp_set_session_context N'LegalEntityIds', @le;",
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
        }

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync("EXEC sys.sp_set_session_context N'IsSystem', 1");
        var events = (await sys.QueryAsync<string>("SELECT EventType FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType LIKE 'Contract.%'",
            new { tenantId })).ToList();
        Assert.Equal(["Contract.Approved", "Contract.Signed"], events.Order().ToList());
        var changes = (await sys.QueryAsync<string>("""
            SELECT JSON_VALUE(PayloadJson, '$.toStatus') FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'Transaction.StatusChanged'
            """, new { tenantId })).ToList();
        Assert.Contains("CONTRACT_SIGNED", changes);
        Assert.Equal(2, changes.Count(x => x == "CONTRACT_DRAFTING"));
    }
}
