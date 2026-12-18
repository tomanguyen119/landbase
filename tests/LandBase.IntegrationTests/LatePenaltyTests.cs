using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-082 part B: late-payment penalty (BQ-18 open). No approved policy ⇒ nothing is calculated; a policy version is approved through workflow by
/// someone other than its author; "Tính thử" is deterministic daily accrual on the overdue principal (a partial payment lowers the basis from its
/// received date); a notice is only stored when a person runs it, approved by a second person, issued, and waived only with a second person's
/// approval. Nothing touches the installment amounts or the ledger.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Late_penalty_needs_an_approved_policy_accrues_daily_on_the_overdue_principal_and_notices_follow_four_eyes_without_touching_money()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, sales, _, maker, approver, project, tower, units, planId, custA, _) = await ArrangeAsync(1);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        await AllowDepositPenaltyAsync(maker, approver, t);
        var accounting = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm");
        var accountant = await UserWithRoleAsync(t, "accountant", accounting);
        var officerRole = await RoleAsync(t, "PEN_OFFICER", "prj.project.view", "sal.transaction.view", "col.schedule.view", "col.penalty.view",
            "col.penalty.policy.manage", "col.penalty.notice.manage");
        var leadRole = await RoleAsync(t, "PEN_LEAD", "prj.project.view", "sal.transaction.view", "col.schedule.view", "col.penalty.view",
            "col.penalty.notice.manage", "col.penalty.policy.approve", "col.penalty.notice.approve", "col.penalty.waive.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "PENALTY", workflowName = "Duyệt chính sách phạt",
            documentType = "LATE_PENALTY_POLICY", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Trưởng thu hồi nợ", approvalMode = "ANY", approverType = "ROLE", approverRoleId = leadRole } } }), Created);
        var officer = await UserWithRoleAsync(t, "officer", officerRole);
        var lead1 = await UserWithRoleAsync(t, "lead1", leadRole);
        var lead2 = await UserWithRoleAsync(t, "lead2", leadRole);
        await lead1.StepUp(TenantScenario.NewPassword);
        await lead2.StepUp(TenantScenario.NewPassword);
        await accountant.StepUp(TenantScenario.NewPassword);

        // A booked deal whose 300m deposit fell due 40 days ago; 100m was received 30 days ago.
        var p = units[0];
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p, customerId = custA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p, paymentPlanTemplateId = planId, customerId = custA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        await sales.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var inst = (await TenantScenario.Ok(sales.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0].GetProperty("installments")[0];
        var instId = inst.GetProperty("id").GetInt64();
        var due = BusinessToday.AddDays(-40);
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE col.Installment SET DueDate = @d, GraceDays = 3 WHERE Id = @instId", new { instId, d = due.ToDateTime(TimeOnly.MinValue) }));
        var r = await TenantScenario.Ok(sales.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "CASH",
            receivedDate = BusinessToday.AddDays(-30).ToString("yyyy-MM-dd"), amount = 100_000_000m }), Created);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r.Id}/confirm"), Ok);

        async Task<(decimal Due, decimal Paid, int Installments, int Journals)> Money() => await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
            (await c.ExecuteScalarAsync<decimal>("SELECT AmountDue FROM col.Installment WHERE Id = @instId", new { instId }),
             await c.ExecuteScalarAsync<decimal>("SELECT AmountPaid FROM col.Installment WHERE Id = @instId", new { instId }),
             await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM col.Installment WHERE TransactionId = @tx", new { tx }),
             await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM gl.JournalEntry")));
        var before = await Money();
        Assert.Equal((300_000_000m, 100_000_000m), (before.Due, before.Paid));

        async Task<ApiUser.Result> Run(ApiUser who)
        {
            who.IdempotencyKey = Guid.NewGuid().ToString();
            try { return await who.Post("/api/v1/col/penalties/notices/run", new { transactionId = tx }); }
            finally { who.IdempotencyKey = null; }
        }
        static string Skip0(ApiUser.Result x) => x.Data.GetProperty("skipped")[0].GetProperty("reason").GetString()!;

        // ------------------------------------------------------------------ no approved policy ⇒ nothing
        var none = await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok);
        Assert.Equal("NO_POLICY", none.Data.GetProperty("lines")[0].GetProperty("outcome").GetString());
        Assert.Equal(0m, none.Data.GetProperty("totalNew").GetDecimal());
        var nothing = await TenantScenario.Ok(Run(officer), Ok);
        Assert.Equal(0, nothing.Data.GetProperty("created").GetArrayLength());
        Assert.Equal("NOTHING_TO_CHARGE", Skip0(nothing));

        // ------------------------------------------------------------------ policy: draft (validated), trial, four-eyes approval
        var policy = new { projectId = project, policyName = "Phạt chậm cọc", rateType = "PCT_PER_DAY", ratePct = 0.05m, graceDays = 0, graceSource = "POLICY",
            startRule = "AFTER_DUE", capBasis = "NONE", components = new[] { "DEPOSIT" }, contractTemplateCode = "HDMB_2026", clauseReference = "Điều 9.2",
            legalReference = "Chờ pháp chế xác nhận (BQ-18)", effectiveFrom = due.AddDays(-10).ToString("yyyy-MM-dd") };
        Assert.Equal("VALIDATION_ERROR", (await officer.Post("/api/v1/col/penalties/policies", policy with { ratePct = 0m })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await officer.Post("/api/v1/col/penalties/policies", policy with { rateType = "COMPOUND" })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/col/penalties/policies", policy)).ErrorCode);
        var draft = await TenantScenario.Ok(officer.Post("/api/v1/col/penalties/policies", policy), Created);
        Assert.Equal(("DRAFT", 1), (Status(draft), draft.Data.GetProperty("versionNo").GetInt32()));
        const decimal expected = 300_000_000m * 0.0005m * 9 + 200_000_000m * 0.0005m * 31;   // 9 days on 300m, then 31 days on 200m
        var trial = await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/preview?transactionId={tx}&policyId={draft.Id}"), Ok);
        var line = trial.Data.GetProperty("lines")[0];
        Assert.Equal(("CALCULATED", 40, expected), (line.GetProperty("outcome").GetString(), line.GetProperty("accrualDays").GetInt32(),
            line.GetProperty("cumulative").GetDecimal()));
        Assert.Equal(2, line.GetProperty("segments").GetArrayLength());
        Assert.Equal("NO_POLICY", (await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok)).Data
            .GetProperty("lines")[0].GetProperty("outcome").GetString());   // a draft is never applied
        var submitted = await TenantScenario.Ok(officer.Post($"/api/v1/col/penalties/policies/{draft.Id}/submit"), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(submitted));
        Assert.DoesNotContain((await TenantScenario.Ok(officer.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("documentType").GetString() == "LATE_PENALTY_POLICY");
        await TenantScenario.Ok(ActAsync(lead1, "LATE_PENALTY_POLICY", draft.Id, "APPROVE"), Ok);
        var approvedPolicy = await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/policies/{draft.Id}"), Ok);
        Assert.Equal("APPROVED", Status(approvedPolicy));
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>   // terms frozen below the application
            await Assert.ThrowsAnyAsync<Exception>(() => c.ExecuteAsync("UPDATE col.PenaltyPolicy SET RatePct = 1 WHERE Id = @Id", new { draft.Id })));

        // ------------------------------------------------------------------ preview with the approved policy = the trial; deterministic
        var pv = await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok);
        Assert.Equal((expected, expected), (pv.Data.GetProperty("totalCumulative").GetDecimal(), pv.Data.GetProperty("totalNew").GetDecimal()));
        Assert.Equal(expected, (await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok)).Data
            .GetProperty("totalNew").GetDecimal());
        var asOfBefore = await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/preview?transactionId={tx}&asOf={due.AddDays(5):yyyy-MM-dd}"), Ok);
        Assert.Equal(300_000_000m * 0.0005m * 5, asOfBefore.Data.GetProperty("totalNew").GetDecimal());

        // ------------------------------------------------------------------ notice: a person runs it, a second person approves, then issue
        Assert.Equal("FORBIDDEN", (await Run(sales)).ErrorCode);
        var run = await TenantScenario.Ok(Run(lead1), Ok);
        var notice = run.Data.GetProperty("created")[0];
        var noticeId = notice.GetProperty("id").GetInt64();
        Assert.Equal(("DRAFT", expected, 1), (notice.GetProperty("status").GetString(), notice.GetProperty("totalAmount").GetDecimal(),
            notice.GetProperty("lineCount").GetInt32()));
        Assert.StartsWith("TBP", notice.GetProperty("noticeNo").GetString());
        Assert.Equal("OPEN_NOTICE", Skip0(await TenantScenario.Ok(Run(officer), Ok)));
        Assert.Equal("FORBIDDEN", (await officer.Post($"/api/v1/col/penalties/notices/{noticeId}/approve")).ErrorCode);
        Assert.Equal("COL_PENALTY_SELF_APPROVAL", (await lead1.Post($"/api/v1/col/penalties/notices/{noticeId}/approve")).ErrorCode);
        Assert.Equal("INVALID_TRANSITION", (await officer.Post($"/api/v1/col/penalties/notices/{noticeId}/issue")).ErrorCode);
        Assert.Equal("APPROVED", (await TenantScenario.Ok(lead2.Post($"/api/v1/col/penalties/notices/{noticeId}/approve"), Ok)).Data
            .GetProperty("status").GetString());
        Assert.Equal("ISSUED", (await TenantScenario.Ok(officer.Post($"/api/v1/col/penalties/notices/{noticeId}/issue"), Ok)).Data
            .GetProperty("status").GetString());
        Assert.Equal("NOTHING_TO_CHARGE", Skip0(await TenantScenario.Ok(Run(officer), Ok)));   // nothing new for the same day

        // ------------------------------------------------------------------ the issued notice as a Word document (ADR-085, DocumentGenerationChainTests.cs)
        var docs = await DocGenKitAsync(t);
        await LatePenaltyNoticeDocumentAsync(docs, officer, noticeId, notice.GetProperty("noticeNo").GetString()!, expected);
        var after = (await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/preview?transactionId={tx}"), Ok)).Data.GetProperty("lines")[0];
        Assert.Equal((expected, 0m), (after.GetProperty("previouslyAssessed").GetDecimal(), after.GetProperty("newAmount").GetDecimal()));

        // ------------------------------------------------------------------ waiver: a reason, decided by someone else
        Assert.Equal("VALIDATION_ERROR", (await lead2.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-request", new { reason = "" })).ErrorCode);
        await TenantScenario.Ok(lead2.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-request", new { reason = "Khách đã thanh toán, chủ đầu tư hỗ trợ" }), Ok);
        Assert.Equal("COL_PENALTY_SELF_APPROVAL", (await lead2.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-approve")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await officer.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-approve")).ErrorCode);
        var rejected = await TenantScenario.Ok(lead1.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-reject", new { reason = "Chưa đủ hồ sơ hỗ trợ" }), Ok);
        Assert.Equal("ISSUED", rejected.Data.GetProperty("status").GetString());
        // ADR-095 (BQ-175): a partial waiver – an amount with a reason, approved by someone else; the notice stays issued for the rest
        Assert.Equal("VALIDATION_ERROR", (await officer.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-request",
            new { reason = "Hỗ trợ một phần", amount = expected + 1 })).ErrorCode);   // more than the notice
        var partReq = await TenantScenario.Ok(officer.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-request",
            new { reason = "Hỗ trợ một phần theo tờ trình", amount = 100_000m }), Ok);
        Assert.Equal(("WAIVE_PENDING", 100_000m), (partReq.Data.GetProperty("status").GetString(), partReq.Data.GetProperty("waiveRequestAmount").GetDecimal()));
        var part = await TenantScenario.Ok(lead1.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-approve"), Ok);
        Assert.Equal(("ISSUED", 100_000m, expected - 100_000m), (part.Data.GetProperty("status").GetString(), part.Data.GetProperty("waivedAmount").GetDecimal(),
            part.Data.GetProperty("outstandingAmount").GetDecimal()));
        await TenantScenario.Ok(officer.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-request", new { reason = "Đã bổ sung hồ sơ hỗ trợ" }), Ok);
        var waived = await TenantScenario.Ok(lead1.Post($"/api/v1/col/penalties/notices/{noticeId}/waive-approve"), Ok);
        Assert.Equal("WAIVED", waived.Data.GetProperty("status").GetString());
        Assert.Equal("NOTHING_TO_CHARGE", Skip0(await TenantScenario.Ok(Run(officer), Ok)));   // a waived amount is not charged again

        // ------------------------------------------------------------------ nothing moved: receivable, schedule, ledger
        Assert.Equal(before, await Money());
        Assert.Equal(0, await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c =>
            c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM col.Installment WHERE TransactionId = @tx AND Component = 'LATE_INTEREST'", new { tx })));
        var list = await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/notices?transactionId={tx}"), Ok);
        Assert.Single(list.Data.EnumerateArray());
    }
}
