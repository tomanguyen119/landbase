using System.Text.Json;
using LandBase.Modules.Agency.Commission;
using LandBase.Modules.Sales.Contracts;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-095 – the real-estate expert's recommendations (docs/design/12-REAL-ESTATE-EXPERT-REVIEW.md) for BQ-173, BQ-175, BQ-176, BQ-177:
/// the legal cap on late interest (system-level, by effective date) and the business's late-penalty settings; promotions that depend on the deposit
/// being paid are conditional offers, a reduction can be shown against an installment; commission volume counts every version of a policy code;
/// a unit swap moves the deferred commission to the new unit and a target bonus is spread over the units of its period by net price.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Late_interest_is_capped_by_the_legal_limit_and_deposit_or_maintenance_fund_need_the_business_setting()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, _, _, maker, approver, project, _, _, _, _, _) = await ArrangeAsync(1);
        var k = await PenaltyKitAsync(t);
        var limits = await TenantScenario.Ok(k.Officer.Get($"/api/v1/col/penalties/limits?projectId={project}"), Ok);
        Assert.Equal(20m, limits.Data.GetProperty("lateInterestMax").GetProperty("valuePct").GetDecimal());
        Assert.Contains("468", limits.Data.GetProperty("lateInterestMax").GetProperty("legalReference").GetString());
        var settings = limits.Data.GetProperty("settings");
        Assert.Equal(("INSTALLMENT_INC_VAT", false, false, "DOWN"), (settings.GetProperty("basis").GetString(),
            settings.GetProperty("allowDepositComponent").GetBoolean(), settings.GetProperty("allowMaintenanceFeeComponent").GetBoolean(),
            settings.GetProperty("rounding").GetString()));

        object Policy(string rateType, decimal? ratePct, string[] components, decimal? contractPenaltyPct = null) => new
        {
            projectId = project, policyName = $"Lãi chậm trả {rateType}", rateType, ratePct, graceDays = 0, graceSource = "POLICY", startRule = "AFTER_DUE",
            capBasis = "NONE", components, contractPenaltyPct, effectiveFrom = Today,
        };
        // 0.06 %/day = 21.9 %/year > 20 %/year: refused; exactly 20 %/year is allowed
        Assert.Equal("COL_LATE_INTEREST_ABOVE_LEGAL_CAP",
            (await k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_DAY", 0.06m, ["PRINCIPAL"]))).ErrorCode);
        Assert.Equal("COL_LATE_INTEREST_ABOVE_LEGAL_CAP",
            (await k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_YEAR_ACT365", 20.5m, ["PRINCIPAL"]))).ErrorCode);
        await TenantScenario.Ok(k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_YEAR_ACT365", 20m, ["PRINCIPAL"])), Created);
        // deposit / maintenance fund: off unless the business turns them on (maker-checker of business rules)
        Assert.Equal("COL_PENALTY_COMPONENT_NOT_ALLOWED",
            (await k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_DAY", 0.03m, ["DEPOSIT", "PRINCIPAL"]))).ErrorCode);
        Assert.Equal("COL_PENALTY_COMPONENT_NOT_ALLOWED",
            (await k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_DAY", 0.03m, ["MAINTENANCE_FEE"]))).ErrorCode);
        await AllowDepositPenaltyAsync(maker, approver, t);
        await TenantScenario.Ok(k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_DAY", 0.03m, ["DEPOSIT", "PRINCIPAL"])), Created);
        Assert.Equal("COL_PENALTY_COMPONENT_NOT_ALLOWED",
            (await k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_DAY", 0.03m, ["MAINTENANCE_FEE"]))).ErrorCode);
        // the contract penalty is separate from late interest: a policy may carry only the penalty (NONE), which then is required
        Assert.Equal("VALIDATION_ERROR", (await k.Officer.Post("/api/v1/col/penalties/policies", Policy("NONE", null, ["PRINCIPAL"]))).ErrorCode);
        var only = await TenantScenario.Ok(k.Officer.Post("/api/v1/col/penalties/policies", Policy("NONE", null, ["PRINCIPAL"], 8m)), Created);
        Assert.Equal(("NONE", 8m), (only.Data.GetProperty("rateType").GetString(), only.Data.GetProperty("contractPenaltyPct").GetDecimal()));
        var both = await TenantScenario.Ok(k.Officer.Post("/api/v1/col/penalties/policies", Policy("PCT_PER_DAY", 0.05m, ["PRINCIPAL"], 5m)), Created);
        await TenantScenario.Ok(k.Officer.Post($"/api/v1/col/penalties/policies/{both.Id}/submit"), Ok);
        await TenantScenario.Ok(ActAsync(k.Lead, "LATE_PENALTY_POLICY", both.Id, "APPROVE"), Ok);
    }

    [SkippableFact]
    public async Task Early_deposit_offer_is_conditional_until_the_deposit_is_paid_and_a_reduction_can_be_shown_against_an_installment()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, pm, director, sales, _, maker, approver, project, _, units, planId, custA, _) = await ArrangeAsync(1);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 3, allowMoney = false, queueEnabled = false });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 10, approverRole = "NONE" } } });
        object Pct(decimal pct, object? extra = null)
        {
            var d = new Dictionary<string, object?> { ["v"] = 1, ["effect"] = "PRICE_REDUCTION", ["type"] = "PCT_OF_BASE", ["base"] = "LIST_PRICE_EX_VAT", ["pct"] = pct };
            if (extra is not null)
                foreach (var p in JsonSerializer.SerializeToElement(extra).EnumerateObject()) d[p.Name] = p.Value;
            return d;
        }
        // the DSL: a condition note only on a conditional offer; an installment only for a price reduction
        Assert.Equal("VALIDATION_ERROR", (await pm.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "BAD", policyName = "Sai",
            policyType = "DISCOUNT", effectiveFrom = Today, priority = 1, stackable = true, condition = new { v = 1 },
            calculation = Pct(1, new { conditionNote = "Thiếu cờ" }) })).ErrorCode);
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "COC_SOM", policyName = "Đặt cọc sớm", policyType = "DISCOUNT",
            effectiveFrom = Today, priority = 10, stackable = true, stackGroup = "EARLY",
            condition = new { v = 1, fact = "date.deposit", op = "lte", value = BusinessToday.AddDays(7).ToString("yyyy-MM-dd") }, calculation = Pct(1) });
        await ApprovedPolicyAsync(pm, director, new { projectId = project, policyCode = "DUNG_HAN", policyName = "Thanh toán đúng hạn đợt 2",
            policyType = "DISCOUNT", effectiveFrom = Today, priority = 20, stackable = true, stackGroup = "PAY", condition = new { v = 1 },
            calculation = Pct(2, new { displaySeqNo = 2, conditional = true, conditionNote = "Mất ưu đãi nếu chậm thanh toán đợt 2" }) });

        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[0], customerId = custA }), Created);
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { paymentPlanTemplateId = planId,
            transactionId = h.Data.GetProperty("transactionId").GetInt64() }), Created);
        var early = Line(q, "COC_SOM");
        Assert.Equal(("APPLIED", true), (early.GetProperty("result").GetString(), early.GetProperty("isConditional").GetBoolean()));   // deposit not paid yet
        Assert.Contains("nộp đủ tiền cọc", early.GetProperty("conditionNote").GetString());
        Assert.Equal(JsonValueKind.Null, early.GetProperty("displaySeqNo").ValueKind);
        var onTime = Line(q, "DUNG_HAN");
        Assert.Equal((true, (short)2, "Mất ưu đãi nếu chậm thanh toán đợt 2"), (onTime.GetProperty("isConditional").GetBoolean(),
            onTime.GetProperty("displaySeqNo").GetInt16(), onTime.GetProperty("conditionNote").GetString()));
        // the installment is display only: both reductions still come off the total price
        Assert.Equal(early.GetProperty("amount").GetDecimal() + onTime.GetProperty("amount").GetDecimal(), q.Data.GetProperty("discountTotal").GetDecimal());
        Assert.True(onTime.GetProperty("amount").GetDecimal() > 0);
    }

    [SkippableFact]
    public async Task Commission_volume_counts_every_version_of_the_policy_code_and_the_bonus_is_paid_once()
    {
        Skip.IfNot(db.Available, Skip_);
        var c = await ArrangeCommissionAsync(1);
        var (t, adm, head) = (c.A.T, c.Adm, c.Head);
        var le = t.LegalEntityId;
        var rules = new
        {
            @base = "NET_PRICE_EX_VAT",
            components = new object[]
            {
                new { type = "PERCENT", pct = 1 },
                new { type = "TIERED", measure = "UNITS", mode = "WHOLE", tiers = new object[] { new { from = 0, pct = 0 }, new { from = 2, pct = 0.5 } } },
                new { type = "BONUS", measure = "UNITS", threshold = 2, amount = 10_000_000 },
            },
            period = new { countOn = "DEPOSIT_PAID", kind = "MONTH" },
            rounding = new { mode = "DOWN", unit = 1 },
        };
        var stages = new object[] { new { trigger = "DEPOSIT_PAID", pct = 100 } };
        var scope = new { partnerIds = new[] { c.PartnerA } };
        var v1 = await ApprovePolicyAsync(adm, head, Policy(le, "HH-SL", 10, scope, rules, stages, "NONE"));
        AgencyDeal Deal(long tx, DateOnly priceFixed) =>
            new(new AgencyDealFacts(tx, $"GD{tx}", le, c.A.Project, c.A.Tower, 910_000 + tx, c.PartnerA, "DEPOSITED", true, null, At(priceFixed),
                1_000_000_000m, 0, 1_000_000_000m, 0, 100_000_000m, 0, 1_100_000_000m, At(BusinessToday), null, null, null), "APT", []);
        var script = new List<AgencyDeal> { Deal(1, BusinessToday.AddDays(-2)) };
        Api.AgencyDeals[c.A.TenantId] = script;
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { partnerId = c.PartnerA }), Ok);

        // a new version takes effect today; the second deal of the month is priced by it
        var v2 = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/policies/{v1.Id}/versions"), Created);
        v2 = await TenantScenario.Ok(adm.Put($"/api/v1/agy/commission/policies/{v2.Id}", Merge(Policy(le, "HH-SL", 10, scope, rules, stages, "NONE",
            effectiveFrom: Today), Rv(v2))), Ok);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/policies/{v2.Id}/submit", new { rowVersion = Rv(v2) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_POLICY", v2.Id, "APPROVE"), Ok);
        lock (script) script.Add(Deal(2, BusinessToday));
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { partnerId = c.PartnerA }), Ok);

        var lines = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/lines?partnerId={c.PartnerA}&pageSize=100"), Ok)).Data.GetProperty("items")
            .EnumerateArray().Where(l => l.GetProperty("status").GetString() != "REVERSED").ToList();
        decimal Sum(long tx) => lines.Where(l => l.GetProperty("transactionId").ValueKind == JsonValueKind.Number && l.GetProperty("transactionId").GetInt64() == tx)
            .Sum(l => l.GetProperty("amount").GetDecimal());
        // 2 units of HH-SL this month (v1 + v2): 1.5 % on both – deal 1 gets a +0.5 % adjustment on its own version
        Assert.Equal((15_000_000m, 15_000_000m), (Sum(1), Sum(2)));
        Assert.Contains(lines, l => l.GetProperty("lineType").GetString() == "ADJUSTMENT" && l.GetProperty("amount").GetDecimal() == 5_000_000m
                                    && l.GetProperty("policyId").GetInt64() == v1.Id);
        // one target bonus for the period, on the newest version
        var bonus = Assert.Single(lines, l => l.GetProperty("lineType").GetString() == "BONUS");
        Assert.Equal((10_000_000m, v2.Id), (bonus.GetProperty("amount").GetDecimal(), bonus.GetProperty("policyId").GetInt64()));
        Api.AgencyDeals.TryRemove(c.A.TenantId, out _);
    }

    [SkippableFact]
    public async Task Commission_bonus_is_spread_by_net_price_and_a_unit_swap_moves_the_deferred_balance_to_the_new_unit()
    {
        Skip.IfNot(db.Available, Skip_);
        var c = await ArrangeCommissionAsync(1);
        var (t, adm, head) = (c.A.T, c.Adm, c.Head);
        var le = t.LegalEntityId;
        var a = c.PartnerA;
        var m0 = new DateOnly(BusinessToday.Year, BusinessToday.Month, 1).AddMonths(-1);
        var m0End = m0.AddMonths(1).AddDays(-1);
        await TenantScenario.Ok(PayeeAsync(adm, a, new { payeeType = "DOANH_NGHIEP" }), Ok);
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_VAT_EXPECTED_RATE", new { ratePct = 10, toleranceVnd = 0 });
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_COST_RECOGNITION", new { method = "DEFER_TO_REVENUE", recognitionEvent = "HANDOVER_COMPLETED" });
        var rules = new
        {
            @base = "NET_PRICE_EX_VAT",
            components = new object[] { new { type = "PERCENT", pct = 1 }, new { type = "BONUS", measure = "UNITS", threshold = 2, amount = 10_000_000 } },
            period = new { countOn = "DEPOSIT_PAID", kind = "MONTH" },
            rounding = new { mode = "DOWN", unit = 1 },
        };
        await ApprovePolicyAsync(adm, head, Policy(le, "HH-PB", 10, new { partnerIds = new[] { a } }, rules,
            new object[] { new { trigger = "DEPOSIT_PAID", pct = 100 } }, "NONE"));
        AgencyDeal Deal(long tx, string status, DateOnly deposit, decimal net, long? from = null, DateOnly? closed = null, DateOnly? handedOver = null) =>
            new(new AgencyDealFacts(tx, $"GD{tx}", le, c.A.Project, c.A.Tower, 920_000 + tx, a, status, closed is null, from, At(deposit.AddDays(-3)), net, 0,
                net, 0, net / 10, 0, net * 1.1m, At(deposit), null, handedOver is { } h ? At(h) : null, closed is { } cl ? At(cl) : null), "APT", []);
        var script = new List<AgencyDeal> { Deal(1, "DEPOSITED", m0, 1_000_000_000m), Deal(2, "DEPOSITED", m0, 3_000_000_000m) };
        Api.AgencyDeals[c.A.TenantId] = script;
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { partnerId = a }), Ok);

        // statement of last month: 10M + 30M + bonus 10M; approved, invoiced, paid
        var s = await StatementAsync(adm, a, le, m0, m0End);
        Assert.Equal(50_000_000m, s.Data.GetProperty("totalAmount").GetDecimal());
        s = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{s.Id}/submit", new { rowVersion = Rv(s) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", s.Id, "APPROVE"), Ok);
        s = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{s.Id}"), Ok);
        s = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{s.Id}/invoice", new { invoiceNo = "00000777", invoiceSeries = "1C26TAA",
            invoiceDate = Today, amountExVat = 50_000_000m, vatAmount = 5_000_000m, rowVersion = Rv(s) }), Ok);
        s = await TenantScenario.Ok(c.Pay.Post($"/api/v1/agy/commission/statements/{s.Id}/mark-paid", new { rowVersion = Rv(s), paymentReference = "UNC-PB",
            paidDate = Today, paymentMethod = "BANK_TRANSFER" }), Ok);

        // ADR-095 default: the bonus is not left unallocated – 2.5M on unit 1 (1 bn) and 7.5M on unit 2 (3 bn)
        async Task<Dictionary<string, decimal>> Deferred() =>
            (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/reports/deferred?legalEntityId={le}"), Ok)).Data.EnumerateArray()
            .ToDictionary(x => x.GetProperty("transactionNo").GetString() ?? "CHUNG", x => x.GetProperty("balance").GetDecimal());
        Assert.Equal(new Dictionary<string, decimal> { ["GD1"] = 12_500_000m, ["GD2"] = 37_500_000m }, await Deferred());

        // unit 1 is swapped for unit 3: the commission is not paid twice and the 12.5M deferred on unit 1 moves to unit 3 (no journal draft for it)
        lock (script)
        {
            script[0] = Deal(1, "SWAPPED_OUT", m0, 1_000_000_000m, closed: BusinessToday);
            script.Add(Deal(3, "DEPOSITED", BusinessToday, 1_000_000_000m, from: 1));
        }
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/accounting/sync", new { legalEntityId = le }), Ok);
        var moved = await Deferred();
        Assert.Equal((0m, 12_500_000m, 37_500_000m), (moved["GD1"], moved["GD3"], moved["GD2"]));
        // last month is paid: the swap does not recalculate its bonus (closed period)
        var adjustments = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/lines?partnerId={a}&lineType=ADJUSTMENT"), Ok)).Data.GetProperty("items")
            .EnumerateArray().ToList();
        Assert.Empty(adjustments);

        // handover of unit 3: the moved balance is recognised there
        lock (script) script[2] = Deal(3, "HANDED_OVER", BusinessToday, 1_000_000_000m, from: 1, handedOver: BusinessToday);
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/accounting/sync", new { legalEntityId = le }), Ok);
        var rec = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/reports/recognised?legalEntityId={le}&from={Today}&to={Today}"), Ok)).Data
            .EnumerateArray().Select(x => $"{x.GetProperty("transactionNo").GetString()}:{x.GetProperty("variant").GetString()}:{x.GetProperty("amount").GetDecimal():0}")
            .ToList();
        Assert.Equal(["GD3:HANDOVER:12500000"], rec);
        Assert.Equal(0m, (await Deferred())["GD3"]);
        Api.AgencyDeals.TryRemove(c.A.TenantId, out _);
    }
}
