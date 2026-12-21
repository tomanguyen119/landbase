using System.Text.Json;
using Dapper;
using LandBase.Platform.Workflow;
using LandBase.Modules.Collection;
using LandBase.Modules.Project;
using LandBase.Modules.Property;
using LandBase.Modules.Sales;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Integration;
using LandBase.Platform.Jobs;
using LandBase.Platform.Rules;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// Deposit decisions LD-002 / LD-060 (gaps G-A, G-C) and LD-003: SAL_DEPOSIT_POLICY.minAmount; a direct deposit offer without a hold when
/// SAL_SALES_FLOW.skipHold (zero-duration CONVERTED hold, history HOLD → BOOKED, the sales gate still enforced); the job sal-deposit-expiry that
/// expires an unpaid offer past its due date + grace but never one with money or a receipt waiting for confirmation.
/// </summary>
public sealed partial class SalesTests
{
    private static string Day(int offset) => BusinessToday.AddDays(offset).ToString("yyyy-MM-dd");

    // SalesStatusAsync: shared helper in HoldApprovalTests.cs (same partial class).

    private async Task<ApiUser.Result> ReferenceQuotationAsync(ApiUser who, long propertyId, long customerId, long planId)
    {
        var q = await TenantScenario.Ok(who.Post("/api/v1/sal/quotations", new { propertyId, paymentPlanTemplateId = planId, customerId }), Created);
        return await TenantScenario.Ok(who.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
    }

    [SkippableFact]
    public async Task Deposit_minimum_and_direct_offer_without_a_hold_keep_the_gate_and_the_history()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, _, sales, _, maker, approver, project, tower, units, planId, custA, _) = await ArrangeAsync(3);
        var (p1, p2) = (units[0], units[1]);
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        // Company A of LD-060: at least 50 million, at most 10 % (the cap stays).
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false, minAmount = 50_000_000 });
        await sales.StepUp(TenantScenario.NewPassword);

        var q1 = await ReferenceQuotationAsync(sales, p1, custA, planId);
        Assert.Equal(JsonValueKind.Null, q1.Data.GetProperty("transactionId").ValueKind);
        object Offer(long quotationId, decimal amount) => new { quotationId, acceptanceChannel = "IN_PERSON", amount, dueDate = Day(3), signContractBy = Day(20) };

        // ------------------------------------------------------------------ skipHold not set (no row = false), then false: a hold is required
        Assert.Equal("SAL_HOLD_REQUIRED", (await sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id, 300_000_000m))).ErrorCode);
        await ApproveRuleAsync(maker, approver, t, "SAL_SALES_FLOW", new { skipHold = false });
        Assert.Equal("SAL_HOLD_REQUIRED", (await sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id, 300_000_000m))).ErrorCode);
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p1));

        // ------------------------------------------------------------------ skipHold = true for this project (more specific than the legal entity)
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "SAL_SALES_FLOW", scopeLegalEntityId = t.LegalEntityId,
            scopeProjectId = project, value = new { skipHold = true }, legalReference = "Quyết định nội bộ (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);

        // G-A: below the minimum (and still the cap above it); the gate only at HOLD refuses the booking and nothing is half-written.
        var low = await sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id, 49_999_999m));
        Assert.Equal("SAL_DEPOSIT_BELOW_MIN", low.ErrorCode);
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", (await sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id, 400_000_000m))).ErrorCode);
        Assert.Equal("SAL_SALES_GATE_CLOSED", (await sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id, 300_000_000m))).ErrorCode);
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p1));
        var q1After = await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q1.Id}"), Ok);
        Assert.Equal(("ISSUED", JsonValueKind.Null), (Status(q1After), q1After.Data.GetProperty("transactionId").ValueKind));
        Assert.Equal(0, (await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions?propertyId={p1}"), Ok)).Data.GetProperty("total").GetInt64());

        // ------------------------------------------------------------------ gate at DEPOSIT: one database transaction books the deal
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        var d = await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id, 300_000_000m)), Created);
        Assert.Equal("PENDING_PAYMENT", Status(d));
        Assert.Equal(q1.Id, d.Data.GetProperty("quotationId").GetInt64());
        var txId = d.Data.GetProperty("transactionId").GetInt64();
        var tx = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txId}"), Ok);
        Assert.Equal("BOOKED", Status(tx));
        Assert.Equal(q1.Id, tx.Data.GetProperty("acceptedQuotationId").GetInt64());
        Assert.Equal("BOOKED", await SalesStatusAsync(pm, p1));
        var hold = Assert.Single(tx.Data.GetProperty("holds").EnumerateArray());
        var h = await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{hold.GetProperty("id").GetInt64()}"), Ok);
        Assert.Equal("CONVERTED", Status(h));
        Assert.Equal(h.Data.GetProperty("heldAt").GetDateTime(), h.Data.GetProperty("expiresAt").GetDateTime());   // zero duration
        var q1Accepted = await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q1.Id}"), Ok);
        Assert.Equal(("ACCEPTED", txId), (Status(q1Accepted), q1Accepted.Data.GetProperty("transactionId").GetInt64()));
        var timeline = (await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txId}/timeline"), Ok)).Data.EnumerateArray()
            .Select(x => (x.GetProperty("fromStatus").GetString(), x.GetProperty("toStatus").GetString())).ToList();
        Assert.Equal([(null, "HOLD"), ("HOLD", "BOOKED")], timeline);
        Assert.Equal("DEPOSIT", (await TenantScenario.Ok(sales.Get($"/api/v1/col/schedules?transactionId={txId}"), Ok)).Data[0]
            .GetProperty("scheduleKind").GetString());
        // The deal is an ordinary booked deal now: the standard endpoint refuses a second deposit, the quotation cannot be used twice.
        Assert.Equal("INVALID_TRANSITION", (await sales.Post("/api/v1/sal/deposits", new { transactionId = txId, amount = 300_000_000m,
            dueDate = Day(3), signContractBy = Day(20) })).ErrorCode);
        Assert.Equal("SAL_QUOTATION_HAS_TRANSACTION", (await sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id, 300_000_000m))).ErrorCode);

        // A unit already in a deal cannot be offered directly; the standard hold flow still works next to the direct one.
        var q2 = await ReferenceQuotationAsync(sales, p2, custA, planId);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false });
        await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA }), Created);
        Assert.Equal("SAL_PROPERTY_NOT_AVAILABLE", (await sales.Post("/api/v1/sal/deposits/direct", Offer(q2.Id, 300_000_000m))).ErrorCode);

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.BusinessRuleEvaluation WHERE EntityType = 'sal.Deposit' AND EntityId = @Id", new { d.Id }));
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.BusinessRuleEvaluation e JOIN sal.Hold h ON h.Id = e.EntityId
            WHERE e.EntityType = 'sal.Hold' AND h.TransactionId = @txId AND e.RuleCode = 'SAL_SALES_FLOW'
            """, new { txId }));
    }

    [SkippableFact]
    public async Task Unpaid_deposit_offers_expire_after_the_due_date_but_never_with_money_or_a_receipt_waiting()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, _, sales, sales2, maker, approver, _, tower, units, planId, custA, custB) = await ArrangeAsync(4);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false,
            queueEnabled = false });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        // autoExpireUnpaid absent = true; paymentGraceHours 0
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false, paymentGraceHours = 0 });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        var accountingRole = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "sal.deposit.view", "col.schedule.view",
            "pay.receipt.view", "pay.receipt.create", "pay.receipt.confirm");
        var cashier = await UserWithRoleAsync(t, "cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "accountant", accountingRole);
        await accountant.StepUp(TenantScenario.NewPassword);
        await sales.StepUp(TenantScenario.NewPassword);
        await sales2.StepUp(TenantScenario.NewPassword);

        async Task<(long Tx, long Deposit)> Booked(ApiUser who, long propertyId, long customerId)
        {
            var hd = await TenantScenario.Ok(who.Post("/api/v1/sal/holds", new { propertyId, customerId }), Created);
            var tx = hd.Data.GetProperty("transactionId").GetInt64();
            var q = await TenantScenario.Ok(who.Post("/api/v1/sal/quotations", new { propertyId, paymentPlanTemplateId = planId, customerId, transactionId = tx }),
                Created);
            var issued = await TenantScenario.Ok(who.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
            await TenantScenario.Ok(who.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
            var dep = await TenantScenario.Ok(who.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m, dueDate = Today,
                signContractBy = Day(20) }), Created);
            return (tx, dep.Id);
        }
        var (txNone, depNone) = await Booked(sales, units[0], custA);          // nothing received
        var (txPending, depPending) = await Booked(sales, units[1], custA);    // a receipt recorded, not yet confirmed
        var (txPart, depPart) = await Booked(sales2, units[2], custB);         // partly received
        var (txPaid, depPaid) = await Booked(sales2, units[3], custB);         // fully paid
        await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = txPending, receiptChannel = "CASH", receivedDate = Today,
            amount = 300_000_000m }), Created);
        async Task Receive(long tx, decimal amount)
        {
            var r = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "CASH", receivedDate = Today, amount }),
                Created);
            await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r.Id}/confirm"), Ok);
        }
        await Receive(txPart, 100_000_000m);
        await Receive(txPaid, 300_000_000m);
        Assert.Equal("PAID", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{depPaid}"), Ok)));

        async Task<string> RunJob()
        {
            await using var worker = Worker(withRules: true);
            return await worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync(DepositExpiryJob.JobId);
        }
        // Due today: not past the due date yet – nothing expires.
        Assert.Contains("expired=0", await RunJob());
        Assert.Equal("BOOKED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txNone}"), Ok)));

        // As if every deposit was due yesterday.
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE sal.Deposit SET DueDate = @d WHERE Id IN @ids", new { d = BusinessToday.AddDays(-1).ToDateTime(TimeOnly.MinValue),
                ids = new[] { depNone, depPending, depPart, depPaid } }));
        var summary = await RunJob();
        // candidates: nothing received and the pending receipt (a deposit with money – partly or fully paid – is not even selected)
        Assert.Equal("due=2 expired=1 kept=1 failed=0", summary);

        // nothing received → expired: deposit CANCELLED, transaction EXPIRED (inactive, reason), unit back on sale, deposit schedule closed
        Assert.Equal("CANCELLED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{depNone}"), Ok)));
        var expired = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txNone}"), Ok);
        Assert.Equal("EXPIRED", Status(expired));
        Assert.False(expired.Data.GetProperty("isActive").GetBoolean());
        var last = (await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txNone}/timeline"), Ok)).Data.EnumerateArray().Last();
        Assert.Equal(("BOOKED", "EXPIRED", UnpaidDepositExpirer.Reason),
            (last.GetProperty("fromStatus").GetString(), last.GetProperty("toStatus").GetString(), last.GetProperty("reason").GetString()));
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, units[0]));
        Assert.Equal(0, (await TenantScenario.Ok(sales.Get($"/api/v1/col/schedules?transactionId={txNone}"), Ok)).Data.EnumerateArray()
            .Count(s => s.GetProperty("status").GetString() == "ACTIVE"));

        // a receipt waiting for the cashier, money partly received, money fully received: untouched
        Assert.Equal("PENDING_PAYMENT", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{depPending}"), Ok)));
        Assert.Equal("BOOKED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txPending}"), Ok)));
        Assert.Equal("PENDING_PAYMENT", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{depPart}"), Ok)));
        Assert.Equal("BOOKED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txPart}"), Ok)));
        Assert.Equal("BOOKED", await SalesStatusAsync(pm, units[2]));
        Assert.Equal("PAID", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{depPaid}"), Ok)));
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txPaid}"), Ok)));

        // idempotent; the freed unit can be sold again
        Assert.Contains("expired=0", await RunJob());
        await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = units[0], customerId = custB }), Created);
    }

    private ServiceProvider Worker(bool withRules)
    {
        if (!withRules) return Worker();
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddLandBaseData(db.Options(db.SystemConnectionString));
        s.AddSingleton<IClock, SystemClock>();
        s.AddLandBaseOutbox();
        s.AddScoped<IPermissionChecker, DenyAll>();
        s.AddProjectDirectory();
        s.AddPropertyJobs();
        s.AddSalesJobs();
        s.AddLandBaseWorkflowWithdrawal();   // as the Worker host registers it (expired pending holds, LD-001)
        s.AddCollectionJobs();
        s.AddScoped<IBusinessRules, BusinessRuleService>();   // as the Worker host registers it
        s.AddSingleton<ScheduledJobRunner>();
        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
}
