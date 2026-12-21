using Dapper;
using LandBase.Modules.Sales;
using LandBase.Platform.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// LD-001 gap G-B (company B of LD-060): SAL_HOLD_POLICY.requireApproval. Off (absent in older versions, or false) the hold behaves exactly as
/// before; on, the hold is placed and the unit locked at once – a second seller cannot take it – but it waits for workflow SAL_HOLD
/// (sal.hold.approve): approved → APPROVED and the deposit is allowed; rejected → hold RELEASED, unit AVAILABLE; released by the seller → the
/// request is withdrawn. Expiry runs from creation. Part of <see cref="SalesTests"/> to reuse its arrangers.
/// </summary>
public sealed partial class SalesTests
{
    private static object HoldPolicyLd001(bool? requireApproval) => requireApproval is { } r
        ? new { durationHours = 24, maxActivePerSale = 5, allowMoney = false, queueEnabled = false, extensionHours = 12, maxExtensions = 1, requireApproval = r }
        : new { durationHours = 24, maxActivePerSale = 5, allowMoney = false, queueEnabled = false, extensionHours = 12, maxExtensions = 1 };

    private async Task<string> SalesStatusAsync(ApiUser pm, long propertyId) =>
        (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{propertyId}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString()!;

    private Task<int> HoldWorkflowCountAsync(long tenantId, long legalEntityId, long holdId) =>
        db.AsTenantAdminAsync(tenantId, [legalEntityId], c => c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM wf.WorkflowInstance WHERE DocumentType = 'SAL_HOLD' AND DocumentId = @holdId", new { holdId }));

    private static string Approval(ApiUser.Result hold) => hold.Data.GetProperty("approvalStatus").GetString()!;

    [SkippableFact]
    public async Task HoldApproval_off_when_absent_or_false_keeps_todays_behaviour()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, _, sales, _, maker, approver, project, _, units, _, custA, _) = await ArrangeAsync(1);
        var p1 = units[0];

        // An older version without the field: no approval, no workflow instance, release as before.
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicyLd001(null));
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        Assert.Equal(("ACTIVE", "NOT_REQUIRED"), (Status(h1), Approval(h1)));
        Assert.Equal(0, await HoldWorkflowCountAsync(tenantId, t.LegalEntityId, h1.Id));
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/holds/{h1.Id}/release", new { rowVersion = Rv(h1), reason = "Khách đổi ý" }), Ok);
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p1));

        // requireApproval = false (project scope, overrides the legal entity): the same.
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "SAL_HOLD_POLICY", scopeLegalEntityId = t.LegalEntityId,
            scopeProjectId = project, value = HoldPolicyLd001(false), legalReference = "Quyết định nội bộ (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
        var h2 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        Assert.Equal(("ACTIVE", "NOT_REQUIRED"), (Status(h2), Approval(h2)));
        Assert.Equal("HOLD", await SalesStatusAsync(pm, p1));
        Assert.Equal(24, HeldHours(h2), 3);
        Assert.Equal(0, await HoldWorkflowCountAsync(tenantId, t.LegalEntityId, h2.Id));
    }

    [SkippableFact]
    public async Task HoldApproval_required_locks_the_unit_at_once_and_approval_decides()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, _, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(2);
        var (p1, p2) = (units[0], units[1]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicyLd001(true));

        // No SAL_HOLD workflow configured: refused with a code, nothing is held.
        Assert.Equal("WF_NOT_CONFIGURED", (await sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA })).ErrorCode);
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p1));

        var holdApproverRole = await RoleAsync(t, "HOLD_APPROVER", "prj.project.view", "sal.transaction.view", "sal.hold.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "HOLD", workflowName = "Duyệt giữ chỗ", documentType = "SAL_HOLD",
            variant = (string?)null, priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Trưởng nhóm", approvalMode = "ANY", approverType = "ROLE", approverRoleId = holdApproverRole } } }), Created);
        var lead = await UserWithRoleAsync(t, "holdlead", holdApproverRole);
        await lead.StepUp(TenantScenario.NewPassword);

        // ------------------------------------------------------------------ pending: the unit is locked at once, a second seller is refused
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        Assert.Equal(("ACTIVE", "PENDING"), (Status(h1), Approval(h1)));
        Assert.Equal("HOLD", await SalesStatusAsync(pm, p1));
        Assert.Equal(24, HeldHours(h1), 3);   // expiry from creation
        var second = await sales2.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custB });
        Assert.Equal((Conflict, "SAL_PROPERTY_NOT_AVAILABLE"), (second.Status, second.ErrorCode));
        Assert.Equal(1, await HoldWorkflowCountAsync(tenantId, t.LegalEntityId, h1.Id));
        Assert.True(HasTask(await InboxOfAsync(lead), "SAL_HOLD", h1.Id));
        Assert.False(HasTask(await InboxOfAsync(sales), "SAL_HOLD", h1.Id));   // the seller never approves own hold

        // ------------------------------------------------------------------ deposit blocked while pending (coded), allowed once approved
        var tx = h1.Data.GetProperty("transactionId").GetInt64();
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = planId, customerId = custA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        await sales.StepUp(TenantScenario.NewPassword);
        var depositBody = new { transactionId = tx, amount = 300_000_000m, dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"),
            signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") };
        Assert.Equal("SAL_HOLD_APPROVAL_PENDING", (await sales.Post("/api/v1/sal/deposits", depositBody)).ErrorCode);

        await TenantScenario.Ok(ActAsync(lead, "SAL_HOLD", h1.Id, "APPROVE", "Đồng ý giữ chỗ"), Ok);
        var h1Approved = await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h1.Id}"), Ok);
        Assert.Equal(("ACTIVE", "APPROVED"), (Status(h1Approved), Approval(h1Approved)));
        Assert.Equal(h1.Data.GetProperty("expiresAt").GetDateTime(), h1Approved.Data.GetProperty("expiresAt").GetDateTime());   // not moved
        await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", depositBody), Created);
        Assert.Equal("CONVERTED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h1.Id}"), Ok)));
        Assert.Equal("BOOKED", await SalesStatusAsync(pm, p1));

        // ------------------------------------------------------------------ rejected: hold RELEASED, transaction closed, unit AVAILABLE
        var h2 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }), Created);
        Assert.Equal("PENDING", Approval(h2));
        Assert.Equal("VALIDATION_ERROR", (await ActAsync(lead, "SAL_HOLD", h2.Id, "REJECT")).ErrorCode);   // a rejection needs a reason
        await TenantScenario.Ok(ActAsync(lead, "SAL_HOLD", h2.Id, "REJECT", "Khách chưa đủ điều kiện"), Ok);
        var h2Rejected = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/holds/{h2.Id}"), Ok);
        Assert.Equal(("RELEASED", "REJECTED"), (Status(h2Rejected), Approval(h2Rejected)));
        Assert.Contains("Khách chưa đủ điều kiện", h2Rejected.Data.GetProperty("releaseReason").GetString());
        var tx2 = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/transactions/{h2.Data.GetProperty("transactionId").GetInt64()}"), Ok);
        Assert.Equal("RELEASED", Status(tx2));
        Assert.False(tx2.Data.GetProperty("isActive").GetBoolean());
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p2));

        // ------------------------------------------------------------------ released by the seller while pending: the request is withdrawn
        var h3 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }), Created);
        Assert.True(HasTask(await InboxOfAsync(lead), "SAL_HOLD", h3.Id));
        var h3Released = await TenantScenario.Ok(sales2.Post($"/api/v1/sal/holds/{h3.Id}/release", new { rowVersion = Rv(h3), reason = "Khách đổi ý" }), Ok);
        Assert.Equal(("RELEASED", "WITHDRAWN"), (Status(h3Released), Approval(h3Released)));
        Assert.False(HasTask(await InboxOfAsync(lead), "SAL_HOLD", h3.Id));
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p2));

        // ------------------------------------------------------------------ expired while pending: the job withdraws the request, no task left
        var h4 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }), Created);
        Assert.True(HasTask(await InboxOfAsync(lead), "SAL_HOLD", h4.Id));
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE sal.Hold SET HeldAt = DATEADD(HOUR, -30, SYSUTCDATETIME()), ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE Id = @Id", new { h4.Id }));
        await using (var worker = Worker())
            Assert.Contains("expired=1", await worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync(HoldExpiryJob.JobId));
        var h4Expired = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/holds/{h4.Id}"), Ok);
        Assert.Equal(("EXPIRED", "WITHDRAWN"), (Status(h4Expired), Approval(h4Expired)));
        Assert.False(HasTask(await InboxOfAsync(lead), "SAL_HOLD", h4.Id));
        Assert.Equal("CANCELLED", await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<string>(
            "SELECT Status FROM wf.WorkflowInstance WHERE DocumentType = 'SAL_HOLD' AND DocumentId = @Id", new { h4.Id })));
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p2));
    }
}
