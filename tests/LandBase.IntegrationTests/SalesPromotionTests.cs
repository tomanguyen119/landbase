using System.Text.Json;
using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-083 end-to-end on the existing policy engine: a "first buyer" promotion with a quota of one unit – two sales people issue at the same moment,
/// exactly one gets it (the other 409 SAL_PROMOTION_QUOTA_EXHAUSTED and a recalculation explains why); releasing the hold gives the unit back;
/// cancelling a quotation releases, acceptance pins, the deposit confirms. The simulator is read-only and explains each policy (drafts tried before
/// activation); a total above PROP_PROMOTION_STACKING's maximum needs the configured approval level through QUOTATION_DISCOUNT.
/// </summary>
public sealed partial class SalesTests
{
    private async Task<long> ApprovedPolicyAsync(ApiUser pm, ApiUser director, object body)
    {
        var p = await TenantScenario.Ok(pm.Post("/api/v1/prop/sales-policies", body), Created);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/sales-policies/{p.Id}/submit", new { rowVersion = Rv(p) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "SALES_POLICY", p.Id, "APPROVE"), Ok);
        return p.Id;
    }

    private static JsonElement Line(ApiUser.Result quotationOrPricing, string code, string property = "policyLines") =>
        quotationOrPricing.Data.GetProperty(property).EnumerateArray().Single(l => l.GetProperty("policyCode").GetString() == code);

    private Task<List<(string PolicyCode, long QuotationId, string Status)>> ReservationsAsync(long tenantId, long le) =>
        db.AsTenantAdminAsync(tenantId, [le], async c => (await c.QueryAsync<(string, long, string)>(
            "SELECT PolicyCode, QuotationId, Status FROM sal.PromotionReservation ORDER BY Id")).ToList());

    [SkippableFact]
    public async Task Promotion_quota_is_taken_by_one_concurrent_issue_released_on_cancel_and_confirmed_by_the_deposit()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(2);
        var (p1, p2) = (units[0], units[1]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 3, allowMoney = false, queueEnabled = false });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[]
        {
            new { maxPct = 6, approverRole = "NONE" }, new { maxPct = 20, approverRole = "SALES_DIRECTOR" },
        } });
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "FIRST1", policyName = "Khách đầu tiên", policyType = "DISCOUNT",
            effectiveFrom = Today, priority = 10, stackable = true, stackGroup = "EARLY", condition = new { v = 1 },
            calculation = new { v = 1, effect = "PRICE_REDUCTION", type = "PCT_OF_BASE", @base = "LIST_PRICE_EX_VAT", pct = 2, quota = new { maxUnits = 1 } } });
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "GIFT", policyName = "Tặng nội thất", policyType = "GIFT",
            effectiveFrom = Today, priority = 20, stackable = true, condition = new { v = 1 },
            calculation = new { v = 1, effect = "NON_PRICE_BENEFIT", type = "FIXED_AMOUNT", amount = 50_000_000m,
                benefit = new { kind = "GIFT", description = "Gói nội thất" } } });

        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var h2 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }), Created);
        var (tx1, tx2) = (h1.Data.GetProperty("transactionId").GetInt64(), h2.Data.GetProperty("transactionId").GetInt64());
        var q1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { paymentPlanTemplateId = planId, transactionId = tx1 }), Created);
        var q2 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/quotations", new { paymentPlanTemplateId = planId, transactionId = tx2 }), Created);
        foreach (var q in new[] { q1, q2 })
        {
            Assert.Equal("APPLIED", Line(q, "FIRST1").GetProperty("result").GetString());
            Assert.Equal(75_500_000m, q.Data.GetProperty("discountTotal").GetDecimal());                 // 2 % of 3 775 000 000, before VAT
            var gift = Line(q, "GIFT");
            Assert.Equal(("GIFT", 50_000_000m), (gift.GetProperty("benefitKind").GetString(), gift.GetProperty("amount").GetDecimal()));
            Assert.Contains("không trừ vào giá", gift.GetProperty("detail").GetString());
        }

        // Both issue at the same moment: the quota of one unit goes to exactly one of them.
        var race = await Task.WhenAll(sales.Post($"/api/v1/sal/quotations/{q1.Id}/issue", new { rowVersion = Rv(q1) }),
            sales2.Post($"/api/v1/sal/quotations/{q2.Id}/issue", new { rowVersion = Rv(q2) }));
        var won = Assert.Single(race, r => r.Status == Ok);
        var lost = Assert.Single(race, r => r.Status != Ok);
        // Two legitimate orderings: the issues overlap (the loser's reservation finds the quota taken → SAL_PROMOTION_QUOTA_EXHAUSTED), or the
        // winner commits before the loser even recomputes (the loser's numbers changed → SAL_QUOTATION_STALE_PRICE, draft recalculated). Either
        // way the loser is refused with 409 and the quota is taken once – asserted below through the usage and the reservations.
        Assert.Equal(Conflict, lost.Status);
        Assert.Contains(lost.ErrorCode, new[] { "SAL_PROMOTION_QUOTA_EXHAUSTED", "SAL_QUOTATION_STALE_PRICE" });
        Assert.Equal("ISSUED", Status(won));
        var winnerIsFirst = race[0].Status == Ok;
        var (winner, loser) = winnerIsFirst ? (sales, sales2) : (sales2, sales);
        var (winHold, loseQ, loseTx) = winnerIsFirst ? (h1, q2, tx2) : (h2, q1, tx1);

        // The loser's recalculation explains why the promotion is gone.
        var recalc = await TenantScenario.Ok(loser.Post("/api/v1/sal/quotations/calculate", new { paymentPlanTemplateId = planId, transactionId = loseTx }), Ok);
        var exhausted = recalc.Data.GetProperty("pricing").GetProperty("policies").EnumerateArray()
            .Single(l => l.GetProperty("policyCode").GetString() == "FIRST1");
        Assert.Equal("QUOTA_EXHAUSTED", exhausted.GetProperty("result").GetString());
        Assert.Contains("1/1", exhausted.GetProperty("detail").GetString());

        var usage = await TenantScenario.Ok(pm.Get($"/api/v1/sal/promotions/usage?projectId={project}"), Ok);
        var first = usage.Data.EnumerateArray().Single(u => u.GetProperty("policyCode").GetString() == "FIRST1");
        Assert.Equal((1, 0), (first.GetProperty("reservedUnits").GetInt32(), first.GetProperty("remainingUnits").GetInt32()));
        Assert.Equal("FORBIDDEN", (await sales.Get($"/api/v1/sal/promotions/usage?projectId={project}")).ErrorCode);   // no prop.salespolicy.view

        // The winner's hold is released: the closed deal gives the unit back; the loser's draft now issues (if it was recalculated without the
        // promotion in the stale ordering, the first issue recalculates it back with the freed quota and the second one issues).
        await TenantScenario.Ok(winner.Post($"/api/v1/sal/holds/{winHold.Id}/release", new { rowVersion = Rv(winHold), reason = "Khách đổi ý" }), Ok);
        var loseDraft = await TenantScenario.Ok(loser.Get($"/api/v1/sal/quotations/{loseQ.Id}"), Ok);
        var firstIssue = await loser.Post($"/api/v1/sal/quotations/{loseQ.Id}/issue", new { rowVersion = Rv(loseDraft) });
        if (lost.ErrorCode == "SAL_QUOTATION_STALE_PRICE" && firstIssue.ErrorCode == "SAL_QUOTATION_STALE_PRICE")
        {
            loseDraft = await TenantScenario.Ok(loser.Get($"/api/v1/sal/quotations/{loseQ.Id}"), Ok);
            Assert.Equal("APPLIED", Line(loseDraft, "FIRST1").GetProperty("result").GetString());
            firstIssue = await loser.Post($"/api/v1/sal/quotations/{loseQ.Id}/issue", new { rowVersion = Rv(loseDraft) });
        }
        var issued = await TenantScenario.Ok(Task.FromResult(firstIssue), Ok);
        Assert.Equal("ISSUED", Status(issued));

        // Cancelling the quotation releases; a new quotation takes the unit again, acceptance pins it, the deposit confirms it.
        await TenantScenario.Ok(loser.Post($"/api/v1/sal/quotations/{loseQ.Id}/cancel", new { rowVersion = Rv(issued), reason = "Đổi phương án" }), Ok);
        var q3 = await TenantScenario.Ok(loser.Post("/api/v1/sal/quotations", new { paymentPlanTemplateId = planId, transactionId = loseTx }), Created);
        Assert.Equal("APPLIED", Line(q3, "FIRST1").GetProperty("result").GetString());
        var q3Issued = await TenantScenario.Ok(loser.Post($"/api/v1/sal/quotations/{q3.Id}/issue", new { rowVersion = Rv(q3) }), Ok);
        await TenantScenario.Ok(loser.Post($"/api/v1/sal/quotations/{q3.Id}/accept", new { rowVersion = Rv(q3Issued), acceptanceChannel = "IN_PERSON" }), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await loser.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(loser.Post("/api/v1/sal/deposits", new { transactionId = loseTx, amount = 100_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);

        var rows = await ReservationsAsync(tenantId, t.LegalEntityId);
        Assert.All(rows.Where(r => r.QuotationId != q3.Id), r => Assert.Equal("RELEASED", r.Status));
        Assert.Equal(["CONFIRMED", "CONFIRMED"], rows.Where(r => r.QuotationId == q3.Id).Select(r => r.Status));
        var after = (await TenantScenario.Ok(pm.Get($"/api/v1/sal/promotions/usage?projectId={project}"), Ok)).Data.EnumerateArray()
            .Single(u => u.GetProperty("policyCode").GetString() == "FIRST1");
        Assert.Equal((0, 1, 0), (after.GetProperty("reservedUnits").GetInt32(), after.GetProperty("confirmedUnits").GetInt32(),
            after.GetProperty("remainingUnits").GetInt32()));

        // The database keeps the ledger honest below the application: no delete, no way back from RELEASED.
        var ex = await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c =>
            c.ExecuteAsync("UPDATE sal.PromotionReservation SET Status = 'RESERVED' WHERE Status = 'RELEASED'")));
        Assert.Contains("SAL_PROMOTION_RESERVATION_TRANSITION", ex.Message);
    }

    [SkippableFact]
    public async Task Promotion_simulator_is_read_only_tries_drafts_and_a_total_above_the_maximum_needs_approval()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, project, _, units, planId, custA, _) = await ArrangeAsync(2);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 3, allowMoney = false, queueEnabled = false });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[]
        {
            new { maxPct = 6, approverRole = "NONE" }, new { maxPct = 20, approverRole = "SALES_DIRECTOR" },
        } });
        await ApproveRuleAsync(maker, approver, t, "PROP_PROMOTION_STACKING", new { maxTotalDiscountPct = 3, onExceed = "REQUIRE_APPROVAL",
            exceedApproverRole = "SALES_DIRECTOR", combinations = new[] { new[] { "EARLY", "PAYMENT" } } });
        object Pct(decimal pct) => new { v = 1, effect = "PRICE_REDUCTION", type = "PCT_OF_BASE", @base = "LIST_PRICE_EX_VAT", pct };
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "EARLY", policyName = "Mở bán sớm", policyType = "DISCOUNT",
            effectiveFrom = Today, priority = 10, stackable = true, stackGroup = "EARLY", condition = new { v = 1 }, calculation = Pct(2) });
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "FAST", policyName = "Thanh toán nhanh", policyType = "PAYMENT_METHOD",
            effectiveFrom = Today, priority = 20, stackable = true, stackGroup = "PAYMENT",
            condition = new { v = 1, fact = "plan.pctDueWithinDays", days = 90, op = "gte", value = 60 }, calculation = Pct(2) });
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "VIP", policyName = "Khách VIP", policyType = "LOYALTY",
            effectiveFrom = Today, priority = 30, stackable = true, stackGroup = "LOYALTY", condition = new { v = 1 }, calculation = Pct(1) });
        var draft = await TenantScenario.Ok(pm.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "BULK",
            policyName = "Mua sỉ", policyType = "DISCOUNT", effectiveFrom = Today, priority = 5, stackable = false,
            condition = new { v = 1, fact = "deal.unitCount", op = "gte", value = 2 }, calculation = Pct(4) }), Created);

        // Simulator: read-only, needs prop.salespolicy.view, explains every policy; the draft is tried only when asked.
        var body = new { propertyIds = units, paymentPlanTemplateId = planId, customerId = custA, channel = "DIRECT" };
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/sal/promotions/simulate", body)).ErrorCode);
        var counts = () => db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM sal.Quotation) + (SELECT COUNT(*) FROM sal.PromotionReservation)"));
        var before = await counts();
        var sim = await TenantScenario.Ok(pm.Post("/api/v1/sal/promotions/simulate", body), Ok);
        var unit = sim.Data.GetProperty("units")[0].GetProperty("pricing");
        var lines = unit.GetProperty("policies").EnumerateArray().ToDictionary(l => l.GetProperty("policyCode").GetString()!, l => l);
        Assert.Equal("APPLIED", lines["EARLY"].GetProperty("result").GetString());
        Assert.Equal("APPLIED", lines["FAST"].GetProperty("result").GetString());          // 70 % of the standard plan falls due within 90 days
        Assert.Equal("SKIPPED_COMBINATION", lines["VIP"].GetProperty("result").GetString());
        Assert.Contains("LOYALTY", lines["VIP"].GetProperty("detail").GetString());
        Assert.False(lines.ContainsKey("BULK"));
        Assert.True(unit.GetProperty("exceedsMaxTotal").GetBoolean());                      // 4 % > 3 %
        Assert.Equal("SALES_DIRECTOR", sim.Data.GetProperty("units")[0].GetProperty("discountApproval").GetProperty("approverRole").GetString());
        Assert.Equal(2 * 3_775_000_000m, sim.Data.GetProperty("listPriceExVat").GetDecimal());

        var withDraft = await TenantScenario.Ok(pm.Post("/api/v1/sal/promotions/simulate", new { propertyIds = units, paymentPlanTemplateId = planId,
            customerId = custA, channel = "DIRECT", draftPolicyIds = new[] { draft.Id } }), Ok);
        var dl = withDraft.Data.GetProperty("units")[0].GetProperty("pricing").GetProperty("policies").EnumerateArray().ToList();
        Assert.Equal("APPLIED", dl.Single(l => l.GetProperty("policyCode").GetString() == "BULK").GetProperty("result").GetString());   // 2 units ⇒ bulk
        Assert.Equal("SKIPPED_STACK", dl.Single(l => l.GetProperty("policyCode").GetString() == "EARLY").GetProperty("result").GetString());
        var single = await TenantScenario.Ok(pm.Post("/api/v1/sal/promotions/simulate", new { propertyIds = new[] { units[0] }, paymentPlanTemplateId = planId,
            customerId = custA, channel = "DIRECT", draftPolicyIds = new[] { draft.Id } }), Ok);
        Assert.Equal("CONDITION_FALSE", single.Data.GetProperty("units")[0].GetProperty("pricing").GetProperty("policies").EnumerateArray()
            .Single(l => l.GetProperty("policyCode").GetString() == "BULK").GetProperty("result").GetString());
        Assert.Equal(before, await counts());                                                // nothing was written
        Assert.Equal("VALIDATION_ERROR", (await pm.Post("/api/v1/sal/promotions/simulate", body with { channel = "AGENCY" })).ErrorCode);

        // A real quotation above the configured maximum goes to the director through QUOTATION_DISCOUNT (tier alone would be NONE).
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[0], customerId = custA }), Created);
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { paymentPlanTemplateId = planId,
            transactionId = h.Data.GetProperty("transactionId").GetInt64() }), Created);
        Assert.Equal(151_000_000m, q.Data.GetProperty("discountTotal").GetDecimal());
        Assert.Contains("SKIPPED_COMBINATION", q.Data.GetProperty("policyLines").EnumerateArray().Select(l => l.GetProperty("result").GetString()));
        Assert.All(q.Data.GetProperty("policyLines").EnumerateArray(), l => Assert.False(string.IsNullOrEmpty(l.GetProperty("detail").GetString())));
        var pending = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        Assert.Equal(("PENDING_APPROVAL", "SALES_DIRECTOR"), (Status(pending), pending.Data.GetProperty("approverRole").GetString()));
        await TenantScenario.Ok(ActAsync(director, "QUOTATION_DISCOUNT", q.Id, "REJECT", "Vượt mức tối đa"), Ok);
        var rows = await ReservationsAsync(tenantId, t.LegalEntityId);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("RELEASED", r.Status));                          // rejected ⇒ quota given back
    }
}
