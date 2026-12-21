using System.Text.Json;
using Dapper;
using LandBase.Platform.Formulas.Engine;

namespace LandBase.IntegrationTests;

/// <summary>
/// LD-060 / ADR-124: the Sales module at the Business Rule Engine, end to end through the HTTP API. Rule sets are approved through the normal
/// BUSINESS_RULE flow (draft → mandatory simulation → submit → approve). Company A (deposit minimum 50 million = BLOCK, WARN under 8 %, a discount
/// rule sending the quotation to QUOTATION_DISCOUNT), company B (every hold needs approval, a VIP hold above 10 tỷ goes to the sales-floor
/// director through a SAL_HOLD definition chosen by amount), company C (direct deposit outside office hours = REQUIRE_APPROVAL → refused with
/// SAL_DEPOSIT_APPROVAL_REQUIRED, no deposit approval exists – OI-24); no rule set = today's behaviour; an evaluation error fails closed at
/// all three points. Part of <see cref="SalesTests"/> to reuse its arrangers.
/// </summary>
public sealed partial class SalesTests
{
    private sealed record BreEval(long Id, string ExtensionPoint, long? VersionId, string Action, bool FailClosed, string? EntityType, long? EntityId,
        string InputsJson);

    private sealed record BreAudit(string EntityName, long? EntityId, string AfterJson);

    /// <summary>Draft → simulation (mandatory) → submit → approve of a rule set of an extension point, legal entity or project scope.</summary>
    private static async Task<long> ActivateRuleSetAsync(ApiUser maker, ApiUser approver, TenantScenario t, string point, string ruleSetJson,
        Dictionary<string, object?> sample, long? projectId = null)
    {
        using var value = JsonDocument.Parse(ruleSetJson);
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "BRE." + point, scopeLegalEntityId = t.LegalEntityId,
            scopeProjectId = projectId, value = value.RootElement, legalReference = "Quyết định nội bộ (test LD-060)", effectiveFrom = Today }), Created);
        Assert.Equal("RULE_NOT_SIMULATED", (await maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit")).ErrorCode);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/simulate", new { inputs = new[] { sample } }), Ok);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
        return v.Id;
    }

    private Task<List<BreEval>> BreEvaluationsAsync(long tenantId, long le) => db.AsTenantAdminAsync(tenantId, [le], async c => (await c.QueryAsync<BreEval>("""
        SELECT Id, ExtensionPoint, VersionId, Action, FailClosed, EntityType, EntityId, InputsJson FROM core.RuleEngineEvaluation
        WHERE TenantId = @tenantId AND Mode = 'LIVE' ORDER BY Id;
        """, new { tenantId })).ToList());

    private Task<List<BreAudit>> BreAuditAsync(long tenantId, long le) => db.AsTenantAdminAsync(tenantId, [le], async c => (await c.QueryAsync<BreAudit>(
        "SELECT EntityName, EntityId, AfterJson FROM core.AuditLog WHERE TenantId = @tenantId AND Action = 'RULE_ENGINE' ORDER BY Id;",
        new { tenantId })).ToList());

    private static JsonElement Json(string s)
    {
        using var d = JsonDocument.Parse(s);
        return d.RootElement.Clone();
    }

    private async Task<long> HoldWorkflowDefinitionAsync(TenantScenario t, string code, long roleId, decimal? minAmount, int priority) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = "SAL_HOLD",
            variant = (string?)null, minAmount, priority,
            steps = new[] { new { stepNo = 1, stepName = "Duyệt giữ chỗ", approvalMode = "ANY", approverType = "ROLE", approverRoleId = roleId } } }),
            Created)).Id;

    /// <summary>Quotation on the deal, issued (and approved by <paramref name="discountApprover"/> when it goes to approval), then accepted.</summary>
    private async Task AcceptedQuotationAsync(ApiUser sales, ApiUser? discountApprover, long propertyId, long customerId, long planId, long tx)
    {
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId, paymentPlanTemplateId = planId, customerId,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        if (discountApprover is not null)
        {
            Assert.Equal("PENDING_APPROVAL", Status(issued));
            await TenantScenario.Ok(ActAsync(discountApprover, "QUOTATION_DISCOUNT", q.Id, "APPROVE", "Đồng ý"), Ok);
            issued = await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q.Id}"), Ok);
        }
        Assert.Equal("ISSUED", Status(issued));
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
    }

    private static object DepositBody(long tx, decimal amount) => new { transactionId = tx, amount, dueDate = Day(3), signContractBy = Day(20) };

    private static object StandardDepositPolicy => new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7, daysToSignContract = 30,
        requireVerifiedIdentity = false };

    // ======================================================================================================================================

    [SkippableFact]
    public async Task RuleEngine_company_A_blocks_a_deposit_below_50_million_warns_and_sends_a_discount_to_approval()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, _, tower, units, planId, custA, _) = await ArrangeAsync(1);
        var p1 = units[0];   // 75.5 m² × 50 000 000 = 3 775 000 000 ex VAT
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicyLd001(null));
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", StandardDepositPolicy);   // no minAmount: the minimum comes from the engine

        // Company A: IF AMOUNT < 50 000 000 THEN BLOCK; under 8 % of the list price → WARN. Discount: every quotation of a unit above 3 tỷ in
        // project SAL needs the sales director (the core tier says NONE).
        await ActivateRuleSetAsync(maker, approver, t, "SAL.DEPOSIT.CREATE", """
            {"rules":[{"code":"MIN_DEPOSIT","name":"Cọc tối thiểu 50 triệu","priority":10,"when":"AMOUNT < 50000000",
                       "then":{"type":"BLOCK","code":"SAL_DEPOSIT_BELOW_MIN","message":"Tiền cọc tối thiểu 50.000.000 đ."}},
                      {"code":"LOW_PCT","when":"AMOUNT_PCT_OF_PRICE < 8","then":{"type":"WARN","message":"Cọc dưới 8 % giá niêm yết."}}]}
            """, new() { ["AMOUNT"] = 10_000_000m, ["PRICE"] = 3_775_000_000m, ["AMOUNT_PCT_OF_PRICE"] = 0.26m });
        await ActivateRuleSetAsync(maker, approver, t, "SAL.DISCOUNT.APPLY", """
            {"rules":[{"code":"BIG_UNIT","when":"AND(PRICE > 3000000000, PROJECT_CODE = \"SAL\")",
                       "then":{"type":"REQUIRE_APPROVAL","workflowCode":"SALES_DIRECTOR","message":"Căn trên 3 tỷ: GĐ kinh doanh duyệt báo giá."}}]}
            """, new() { ["DISCOUNT_PCT"] = 0m, ["PRICE"] = 3_775_000_000m, ["PROJECT_CODE"] = "SAL" });

        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        Assert.Equal("NOT_REQUIRED", Approval(h));   // no SAL.HOLD.CREATE rule set: as before
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        // discount: core tier NONE, the rule set sends the quotation to QUOTATION_DISCOUNT (variant SALES_DIRECTOR) – the director approves
        await AcceptedQuotationAsync(sales, director, p1, custA, planId, tx);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        await sales.StepUp(TenantScenario.NewPassword);

        // A rule set never relaxes the core: above the policy cap (10 % of 3 775 000 000) is still the core refusal, and the engine is not asked.
        var evalsBefore = (await BreEvaluationsAsync(tenantId, t.LegalEntityId)).Count;
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", (await sales.Post("/api/v1/sal/deposits", DepositBody(tx, 400_000_000m))).ErrorCode);
        Assert.Equal(evalsBefore, (await BreEvaluationsAsync(tenantId, t.LegalEntityId)).Count);

        // BLOCK: refused with the rule's code, nothing written (hold still ACTIVE, deal HOLD, no deposit); the evaluation is logged on the deal.
        var low = await sales.Post("/api/v1/sal/deposits", DepositBody(tx, 49_999_999m));
        Assert.Equal((System.Net.HttpStatusCode.UnprocessableEntity, "SAL_DEPOSIT_BELOW_MIN"), (low.Status, low.ErrorCode));
        var blocked = (await BreEvaluationsAsync(tenantId, t.LegalEntityId)).Last();
        Assert.Equal(("SAL.DEPOSIT.CREATE", "BLOCK", false, "sal.Transaction", (long?)tx), (blocked.ExtensionPoint, blocked.Action, blocked.FailClosed,
            blocked.EntityType, blocked.EntityId));
        Assert.NotNull(blocked.VersionId);
        var inputs = Json(blocked.InputsJson);
        Assert.Equal(3_775_000_000m, inputs.GetProperty("PRICE").GetDecimal());
        Assert.Equal("SAL", inputs.GetProperty("PROJECT_CODE").GetString());
        Assert.Equal("APT", inputs.GetProperty("PROPERTY_TYPE_CODE").GetString());
        Assert.Equal("HOLD", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));
        Assert.Equal("ACTIVE", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h.Id}"), Ok)));
        Assert.Equal(0, (await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits?transactionId={tx}"), Ok)).Data.GetProperty("total").GetInt64());

        // 300 000 000 = 7.95 %: allowed with a WARN, written on the deposit's audit log.
        var d = await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", DepositBody(tx, 300_000_000m)), Created);
        Assert.Equal("BOOKED", await SalesStatusAsync(pm, p1));
        var audits = await BreAuditAsync(tenantId, t.LegalEntityId);
        var warn = Json(audits.Single(a => a.EntityName == "sal.Deposit" && a.EntityId == d.Id).AfterJson);
        Assert.Equal(("WARN", "LOW_PCT", "Cọc dưới 8 % giá niêm yết."), (warn.GetProperty("action").GetString(), warn.GetProperty("decidingRule").GetString(),
            warn.GetProperty("message").GetString()));
        Assert.True(warn.GetProperty("evaluationId").GetInt64() > 0);
        var discount = Json(audits.Single(a => a.EntityName == "sal.Quotation").AfterJson);
        Assert.Equal(("REQUIRE_APPROVAL", "QUOTATION_DISCOUNT:SALES_DIRECTOR"), (discount.GetProperty("action").GetString(),
            discount.GetProperty("appliedAs").GetString()));
        Assert.DoesNotContain(audits, a => a.EntityName == "sal.Hold");   // nothing configured at SAL.HOLD.CREATE
    }

    [SkippableFact]
    public async Task RuleEngine_company_B_every_hold_needs_approval_and_a_VIP_hold_goes_to_the_sales_floor_director()
    {
        Skip.IfNot(db.Available, Skip_);
        // p1: 75.5 m² × 150 000 000 = 11 325 000 000 (VIP); p2: 3 775 000 000
        var (t, tenantId, pm, _, sales, sales2, maker, approver, _, _, units, _, custA, custB) = await ArrangeAsync(2, [150_000_000m, 50_000_000m]);
        var (vipUnit, unit) = (units[0], units[1]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicyLd001(null));   // requireApproval absent: only the rule set asks
        await ActivateRuleSetAsync(maker, approver, t, "SAL.HOLD.CREATE", """
            {"rules":[{"code":"HOLD_APPROVAL","name":"Giữ chỗ cần duyệt","when":"PRICE > 10000000000",
                       "then":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_HOLD_VIP","message":"Giữ chỗ VIP: GĐ sàn duyệt."},
                       "else":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_HOLD","message":"Trưởng nhóm duyệt giữ chỗ."}}]}
            """, new() { ["PRICE"] = 12_000_000_000m });

        // No SAL_HOLD workflow yet: refused with a code, nothing is held (never ALLOW).
        Assert.Equal("WF_NOT_CONFIGURED", (await sales.Post("/api/v1/sal/holds", new { propertyId = unit, customerId = custA })).ErrorCode);
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, unit));

        var leadRole = await RoleAsync(t, "TEAM_LEAD", "prj.project.view", "sal.transaction.view", "sal.hold.approve");
        var floorRole = await RoleAsync(t, "FLOOR_DIRECTOR", "prj.project.view", "sal.transaction.view", "sal.hold.approve");
        await HoldWorkflowDefinitionAsync(t, "HOLD_LEAD", leadRole, null, 0);
        await HoldWorkflowDefinitionAsync(t, "HOLD_VIP", floorRole, 10_000_000_000m, 10);   // amount = list price ex VAT of the unit
        var lead = await UserWithRoleAsync(t, "lead", leadRole);
        var floor = await UserWithRoleAsync(t, "floor", floorRole);
        await lead.StepUp(TenantScenario.NewPassword);
        await floor.StepUp(TenantScenario.NewPassword);

        var normal = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = unit, customerId = custA }), Created);
        var vip = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = vipUnit, customerId = custB }), Created);
        Assert.Equal(("ACTIVE", "PENDING", "ACTIVE", "PENDING"), (Status(normal), Approval(normal), Status(vip), Approval(vip)));
        Assert.Equal(("HOLD", "HOLD"), (await SalesStatusAsync(pm, unit), await SalesStatusAsync(pm, vipUnit)));   // locked at once
        var leadInbox = await InboxOfAsync(lead);
        var floorInbox = await InboxOfAsync(floor);
        Assert.True(HasTask(leadInbox, "SAL_HOLD", normal.Id) && !HasTask(leadInbox, "SAL_HOLD", vip.Id));
        Assert.True(HasTask(floorInbox, "SAL_HOLD", vip.Id) && !HasTask(floorInbox, "SAL_HOLD", normal.Id));
        Assert.Equal(11_325_000_000m, await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<decimal>(
            "SELECT Amount FROM wf.WorkflowInstance WHERE DocumentType = 'SAL_HOLD' AND DocumentId = @Id", new { vip.Id })));

        await TenantScenario.Ok(ActAsync(floor, "SAL_HOLD", vip.Id, "APPROVE", "Đồng ý giữ chỗ VIP"), Ok);
        Assert.Equal("APPROVED", Approval(await TenantScenario.Ok(sales2.Get($"/api/v1/sal/holds/{vip.Id}"), Ok)));
        await TenantScenario.Ok(ActAsync(lead, "SAL_HOLD", normal.Id, "REJECT", "Khách chưa đủ hồ sơ"), Ok);
        Assert.Equal(("RELEASED", "REJECTED"), (Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{normal.Id}"), Ok)),
            Approval(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{normal.Id}"), Ok))));
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, unit));

        var audits = await BreAuditAsync(tenantId, t.LegalEntityId);
        var vipAudit = Json(audits.Single(a => a.EntityName == "sal.Hold" && a.EntityId == vip.Id).AfterJson);
        Assert.Equal(("REQUIRE_APPROVAL", "SAL_HOLD_VIP", "SAL_HOLD"), (vipAudit.GetProperty("action").GetString(),
            vipAudit.GetProperty("workflowCode").GetString(), vipAudit.GetProperty("appliedAs").GetString()));
        var evals = (await BreEvaluationsAsync(tenantId, t.LegalEntityId)).Where(e => e.ExtensionPoint == "SAL.HOLD.CREATE").ToList();
        Assert.Contains(evals, e => e.Action == "REQUIRE_APPROVAL" && Json(e.InputsJson).GetProperty("PRICE").GetDecimal() == 11_325_000_000m
                                    && Json(e.InputsJson).GetProperty("CHANNEL").GetString() == "DIRECT");
    }

    [SkippableFact]
    public async Task RuleEngine_company_C_direct_deposit_outside_office_hours_is_refused_for_approval()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, _, sales, _, maker, approver, project, tower, units, planId, custA, _) = await ArrangeAsync(2);
        var (p1, p2) = (units[0], units[1]);
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", StandardDepositPolicy);
        await ApproveRuleAsync(maker, approver, t, "SAL_SALES_FLOW", new { skipHold = true });   // company C: no holds, direct deposit
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        await sales.StepUp(TenantScenario.NewPassword);
        object Offer(long quotationId) => new { quotationId, acceptanceChannel = "IN_PERSON", amount = 300_000_000m, dueDate = Day(3), signContractBy = Day(20) };

        // Company C as written in LD-060: IF NOT(ISBUSINESSHOURS(OCCURRED_AT)) THEN REQUIRE_APPROVAL("SAL_DEPOSIT"). The API runs on the real
        // clock: the expected outcome is computed from the time around the call (skipped only if the call straddles 08:00 / 17:30).
        await ActivateRuleSetAsync(maker, approver, t, "SAL.DEPOSIT.CREATE", """
            {"rules":[{"code":"OFF_HOURS","name":"Cọc ngoài giờ hành chính","when":"NOT(ISBUSINESSHOURS(OCCURRED_AT))",
                       "then":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_DEPOSIT","message":"Cọc ngoài giờ hành chính cần duyệt."}}]}
            """, new() { ["AMOUNT"] = 1m, ["OCCURRED_AT"] = "2027-01-09T10:00:00+07:00" });
        var q1 = await ReferenceQuotationAsync(sales, p1, custA, planId);
        var before = BusinessHours.IsWithin(DateTimeOffset.UtcNow);
        var r1 = await sales.Post("/api/v1/sal/deposits/direct", Offer(q1.Id));
        if (before == BusinessHours.IsWithin(DateTimeOffset.UtcNow))
        {
            if (before) Assert.Equal(Created, r1.Status);
            else AssertRefused(r1);
        }

        // The same rule with office hours that exclude "now" (project scope, more specific): deterministic REQUIRE_APPROVAL → refused, nothing
        // written – unit AVAILABLE, the reference quotation still ISSUED without a deal – and the evaluation linked to the quotation.
        var vnNow = BusinessHours.ToVietnam(DateTimeOffset.UtcNow);
        var (from, to) = vnNow.Hour >= 12 ? ("00:00", "01:00") : ("22:00", "23:00");
        await ActivateRuleSetAsync(maker, approver, t, "SAL.DEPOSIT.CREATE", $$$"""
            {"rules":[{"code":"OFF_HOURS","when":"NOT(ISBUSINESSHOURS(OCCURRED_AT, \"{{{from}}}\", \"{{{to}}}\"))",
                       "then":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_DEPOSIT","message":"Cọc ngoài giờ hành chính cần duyệt."}}]}
            """, new() { ["AMOUNT"] = 1m }, project);
        var q2 = await ReferenceQuotationAsync(sales, p2, custA, planId);
        AssertRefused(await sales.Post("/api/v1/sal/deposits/direct", Offer(q2.Id)));
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p2));
        var q2After = await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q2.Id}"), Ok);
        Assert.Equal(("ISSUED", JsonValueKind.Null), (Status(q2After), q2After.Data.GetProperty("transactionId").ValueKind));
        Assert.Equal(0, (await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions?propertyId={p2}"), Ok)).Data.GetProperty("total").GetInt64());
        var last = (await BreEvaluationsAsync(tenantId, t.LegalEntityId)).Last(e => e.ExtensionPoint == "SAL.DEPOSIT.CREATE");
        Assert.Equal(("REQUIRE_APPROVAL", false, "sal.Quotation", (long?)q2.Id), (last.Action, last.FailClosed, last.EntityType, last.EntityId));
        Assert.Equal(300_000_000m, Json(last.InputsJson).GetProperty("AMOUNT").GetDecimal());

        static void AssertRefused(ApiUser.Result r) =>
            Assert.Equal((System.Net.HttpStatusCode.UnprocessableEntity, "SAL_DEPOSIT_APPROVAL_REQUIRED"), (r.Status, r.ErrorCode));
    }

    [SkippableFact]
    public async Task RuleEngine_without_a_rule_set_changes_nothing_and_an_evaluation_error_fails_closed_at_every_point()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, _, tower, units, planId, custA, _) = await ArrangeAsync(2);
        var (p1, p2) = (units[0], units[1]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicyLd001(null));
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", StandardDepositPolicy);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        await sales.StepUp(TenantScenario.NewPassword);

        // ------------------------------------------------------------------ no rule set: hold, issue, deposit exactly as before
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        Assert.Equal(("ACTIVE", "NOT_REQUIRED"), (Status(h1), Approval(h1)));
        var tx1 = h1.Data.GetProperty("transactionId").GetInt64();
        await AcceptedQuotationAsync(sales, null, p1, custA, planId, tx1);
        await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", DepositBody(tx1, 300_000_000m)), Created);
        Assert.Equal("BOOKED", await SalesStatusAsync(pm, p1));
        var evals = await BreEvaluationsAsync(tenantId, t.LegalEntityId);
        Assert.Equal(["SAL.HOLD.CREATE", "SAL.DISCOUNT.APPLY", "SAL.DEPOSIT.CREATE"], evals.Select(e => e.ExtensionPoint).ToArray());
        Assert.All(evals, e => Assert.Equal(("ALLOW", (long?)null, false), (e.Action, e.VersionId, e.FailClosed)));
        Assert.Empty(await BreAuditAsync(tenantId, t.LegalEntityId));

        // ------------------------------------------------------------------ an evaluation error (division by zero) fails closed – never ALLOW
        const string hold = """{"rules":[{"code":"RATIO","when":"PRICE / (PRICE - PRICE) > 1","then":{"type":"ALLOW"}}]}""";
        const string deposit = """{"rules":[{"code":"RATIO","when":"AMOUNT / (PRICE - PRICE) > 1","then":{"type":"ALLOW"}}]}""";
        const string discount = """{"rules":[{"code":"RATIO","when":"DISCOUNT_PCT / (PRICE - PRICE) > 1","then":{"type":"ALLOW"}}]}""";
        await ActivateRuleSetAsync(maker, approver, t, "SAL.HOLD.CREATE", hold, new() { ["PRICE"] = 1m });
        await ActivateRuleSetAsync(maker, approver, t, "SAL.DEPOSIT.CREATE", deposit, new() { ["AMOUNT"] = 1m, ["PRICE"] = 1m });
        await ActivateRuleSetAsync(maker, approver, t, "SAL.DISCOUNT.APPLY", discount, new() { ["DISCOUNT_PCT"] = 0m, ["PRICE"] = 1m });

        // hold → the existing hold approval: without a SAL_HOLD workflow nothing is held, with one the hold waits (PENDING)
        Assert.Equal("WF_NOT_CONFIGURED", (await sales.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA })).ErrorCode);
        Assert.Equal("AVAILABLE", await SalesStatusAsync(pm, p2));
        var leadRole = await RoleAsync(t, "TEAM_LEAD", "prj.project.view", "sal.transaction.view", "sal.hold.approve");
        await HoldWorkflowDefinitionAsync(t, "HOLD_LEAD", leadRole, null, 0);
        var lead = await UserWithRoleAsync(t, "lead", leadRole);
        await lead.StepUp(TenantScenario.NewPassword);
        var h2 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA }), Created);
        Assert.Equal("PENDING", Approval(h2));
        await TenantScenario.Ok(ActAsync(lead, "SAL_HOLD", h2.Id, "APPROVE", "Đồng ý"), Ok);
        var tx2 = h2.Data.GetProperty("transactionId").GetInt64();

        // discount → the existing QUOTATION_DISCOUNT at the lowest level (SALES_MANAGER) although the core tier says NONE
        var directorRoleId = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<long>(
            "SELECT Id FROM core.Role WHERE TenantId = @tenantId AND RoleCode = 'SALES_DIRECTOR'", new { tenantId }));
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "QDISC_MGR", workflowName = "QDISC_MGR",
            documentType = "QUOTATION_DISCOUNT", variant = "SALES_MANAGER", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = directorRoleId } } }),
            Created);
        await AcceptedQuotationAsync(sales, director, p2, custA, planId, tx2);

        // deposit → no deposit approval exists: refused with SAL_DEPOSIT_APPROVAL_REQUIRED, nothing written
        var refused = await sales.Post("/api/v1/sal/deposits", DepositBody(tx2, 300_000_000m));
        Assert.Equal("SAL_DEPOSIT_APPROVAL_REQUIRED", refused.ErrorCode);
        Assert.Equal("HOLD", await SalesStatusAsync(pm, p2));
        Assert.Equal("ACTIVE", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h2.Id}"), Ok)));

        var failed = (await BreEvaluationsAsync(tenantId, t.LegalEntityId)).Skip(3).ToList();
        Assert.NotEmpty(failed);
        Assert.All(failed, e => Assert.Equal(("REQUIRE_APPROVAL", true), (e.Action, e.FailClosed)));
        Assert.Equal(["SAL.DEPOSIT.CREATE", "SAL.DISCOUNT.APPLY", "SAL.HOLD.CREATE"], failed.Select(e => e.ExtensionPoint).Distinct().Order().ToArray());
        var audits = await BreAuditAsync(tenantId, t.LegalEntityId);
        Assert.True(Json(audits.Single(a => a.EntityName == "sal.Hold" && a.EntityId == h2.Id).AfterJson).GetProperty("failClosed").GetBoolean());
        Assert.Equal("QUOTATION_DISCOUNT:SALES_MANAGER", Json(audits.Single(a => a.EntityName == "sal.Quotation").AfterJson).GetProperty("appliedAs").GetString());
    }
}
