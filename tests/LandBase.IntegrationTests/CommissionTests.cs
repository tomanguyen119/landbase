using System.Text.Json;
using Dapper;
using LandBase.Platform.Workflow;
using LandBase.Modules.Agency;
using LandBase.Modules.Agency.Commission;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Modules.Collection;
using LandBase.Modules.Project;
using LandBase.Modules.Property;
using LandBase.Modules.Sales;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Integration;
using LandBase.Platform.Jobs;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// Agency commission (ADR-076, BQ-33) through the API: policies drafted with every rule form, simulated, approved four-eyes, immutable once active,
/// ambiguity refused; lines earned per stage on the right events, recalculation idempotent, clawback on cancellation; statements adjusted,
/// disputed / confirmed by the agency, approved four-eyes, marked paid; the agency sees only its own data; nothing reaches the ledger.
/// The rule-form engine runs on scripted deals (exact numbers); a second test runs it on a real agency deal (hold → quotation → deposit paid).
/// </summary>
public sealed partial class SalesTests
{
    private sealed record CommissionArrange(Arranged A, ApiUser Adm, ApiUser Head, long PartnerA, long PartnerB, long HeadRole, ApiUser Pay);

    private async Task<CommissionArrange> ArrangeCommissionAsync(int units)
    {
        var a = await ArrangeAsync(units);
        var t = a.T;
        var adminRole = await RoleAsync(t, "COMMISSION_ADMIN", "prj.project.view", "prop.property.view", "doc.document.view", "doc.document.upload",
            "agy.partner.view", "agy.partner.manage", "agy.contract.view", "agy.contract.manage", "agy.allocation.manage", "agy.commission.view",
            "agy.commission.policy.manage", "agy.commission.statement.manage", "sal.transaction.view", "sal.quotation.view");
        var headRole = await RoleAsync(t, "COMMISSION_HEAD", "prj.project.view", "agy.partner.view", "agy.partner.activate", "agy.contract.view",
            "agy.contract.approve", "agy.commission.view", "agy.commission.policy.approve", "agy.commission.statement.approve",
            "agy.commission.statement.markpaid");   // ADR-095: holds the payment permission too, refused by separation of duties as the approver
        foreach (var (code, type) in new[] { ("AGYCTR", "AGENCY_CONTRACT"), ("AGYPOL", "AGENCY_COMMISSION_POLICY"), ("AGYSTM", "AGENCY_COMMISSION_STATEMENT") })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = type,
                variant = type == "AGENCY_CONTRACT" ? "STANDARD" : null, priority = 0,
                steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        var adm = await UserWithRoleAsync(t, "cmadmin", adminRole);
        var head = await UserWithRoleAsync(t, "cmhead", headRole);
        // ADR-095 (BQ-173): payment accounting records the payment – a role of its own, not the statement's author / approver
        var payRole = await RoleAsync(t, "COMMISSION_PAYER", "prj.project.view", "agy.partner.view", "agy.commission.view", "agy.commission.statement.markpaid");
        var pay = await UserWithRoleAsync(t, "cmpay", payRole);
        await adm.StepUp(TenantScenario.NewPassword);
        await head.StepUp(TenantScenario.NewPassword);
        async Task<long> Partner(string code, string tax)
        {
            var p = await TenantScenario.Ok(adm.Post("/api/v1/agy/partners", new { partnerCode = code, partnerName = $"Đại lý {code}", taxCode = tax }), Created);
            await TenantScenario.Ok(head.Post($"/api/v1/agy/partners/{p.Id}/activate", new { rowVersion = Rv(p) }), Ok);
            return p.Id;
        }
        return new CommissionArrange(a, adm, head, await Partner("F1-A", "0311111111"), await Partner("F1-B", "0322222222"), headRole, pay);
    }

    private static object Policy(long le, string code, int priority, object scope, object rules, object stages, string clawback = "REVERSE_ALL",
        string? effectiveFrom = null) =>
        new { legalEntityId = le, policyCode = code, policyName = $"Chính sách {code}", effectiveFrom = effectiveFrom ?? BusinessToday.AddMonths(-3).ToString("yyyy-MM-dd"),
            priority, scope, rules, stages, clawbackMode = clawback };

    private static async Task<ApiUser.Result> ApprovePolicyAsync(ApiUser adm, ApiUser head, object body)
    {
        var p = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/policies", body), Created);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/policies/{p.Id}/submit", new { rowVersion = Rv(p) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_POLICY", p.Id, "APPROVE", "Đúng chính sách đã ban hành"), Ok);
        return await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/policies/{p.Id}"), Ok);
    }

    private static DateTime At(DateOnly d) => d.ToDateTime(new TimeOnly(3, 0), DateTimeKind.Utc);   // 10:00 in Vietnam on that business date

    [SkippableFact]
    public async Task Commission_rule_forms_stages_clawback_statements_and_agency_portal()
    {
        Skip.IfNot(db.Available, Skip_);
        var c = await ArrangeCommissionAsync(1);
        var (t, adm, head) = (c.A.T, c.Adm, c.Head);
        var le = t.LegalEntityId;
        var today = BusinessToday;
        var m0 = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);   // last month
        var m0End = m0.AddMonths(1).AddDays(-1);

        // ------------------------------------------------------------------ simulator: each rule form, before any approval
        var stages = new object[] { new { trigger = "DEPOSIT_PAID", pct = 30 }, new { trigger = "PAID_PCT", paidPct = 50, pct = 40 },
            new { trigger = "HANDOVER_COMPLETED", pct = 30 } };
        var simRules = new
        {
            @base = "NET_PRICE_EX_VAT",
            components = new object[]
            {
                new { type = "PERCENT", pct = 1 }, new { type = "FIXED", amount = 2_000_000, byPropertyType = new Dictionary<string, decimal> { ["SHOP"] = 10_000_000 } },
                new { type = "TIERED", measure = "UNITS", mode = "MARGINAL", tiers = new object[] { new { from = 0, pct = 0 }, new { from = 2, pct = 0.5 } } },
                new { type = "BONUS", measure = "UNITS", threshold = 2, amount = 5_000_000 },
            },
            overrides = new object[] { new { projectId = c.A.Project, propertyType = "SHOP", pct = 2 } },
            caps = new { perTransaction = 25_000_000 },
            period = new { countOn = "DEPOSIT_PAID", kind = "MONTH" },
            rounding = new { mode = "DOWN", unit = 1000 },
        };
        var sim = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/policies",
            Policy(le, "SIM", 1, new { partnerIds = new[] { c.PartnerB } }, simRules, stages)), Created);
        var simRun = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/policies/{sim.Id}/simulate", new
        {
            deals = new object[]
            {
                new { label = "Căn hộ 1", projectId = c.A.Project, propertyType = "APT", listPriceExVat = 2_100_000_000m, discountTotal = 100_000_000m,
                    landValueDeductible = 300_000_000m, vatAmount = 170_000_000m, maintenanceFee = 40_000_000m, countDate = m0.ToString("yyyy-MM-dd") },
                new { label = "Căn hộ 2", projectId = c.A.Project, propertyType = "APT", listPriceExVat = 1_000_000_000m, countDate = m0.AddDays(1).ToString("yyyy-MM-dd") },
                new { label = "Shophouse", projectId = c.A.Project, propertyType = "SHOP", listPriceExVat = 1_500_000_000m, countDate = m0.AddDays(2).ToString("yyyy-MM-dd") },
            },
        }), Ok);
        var simDeals = simRun.Data.GetProperty("deals").EnumerateArray().Select(d => d.GetProperty("result")).ToList();
        // 1: 1% × 2 bn + 2M = 22M (1st unit, tier 0%). 2: 1% × 1 bn + 2M + 0.5% (2nd unit) = 17M. 3: shop override 2% × 1.5 bn + 10M + 0.5% = 47.5M → cap 25M.
        Assert.Equal([22_000_000m, 17_000_000m, 25_000_000m], simDeals.Select(d => d.GetProperty("total").GetDecimal()));
        Assert.True(simDeals[2].GetProperty("cappedPerTransaction").GetBoolean());
        Assert.Equal([6_600_000m, 8_800_000m, 6_600_000m], simDeals[0].GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("amount").GetDecimal()));
        Assert.Equal(5_000_000m, simRun.Data.GetProperty("bonuses")[0].GetProperty("amount").GetDecimal());
        Assert.Equal(69_000_000m, simRun.Data.GetProperty("total").GetDecimal());
        Assert.Equal("VALIDATION_ERROR", (await adm.Post("/api/v1/agy/commission/policies", Policy(le, "BAD", 1, new { },
            new { @base = "NET_PRICE_EX_VAT", components = new object[] { new { type = "PERCENT", pct = 1, formula = "gia*0.01" } },
                rounding = new { mode = "DOWN", unit = 1 } }, stages))).ErrorCode);   // no free-text formula
        Assert.Equal("VALIDATION_ERROR", (await adm.Post("/api/v1/agy/commission/policies", Policy(le, "BAD", 1, new { }, simRules,
            new object[] { new { trigger = "DEPOSIT_PAID", pct = 60 } }))).ErrorCode);   // stages must add up to 100%
        Assert.Empty((await TenantScenario.Ok(adm.Get("/api/v1/agy/commission/lines"), Ok)).Data.GetProperty("items").EnumerateArray());   // read-only

        // ------------------------------------------------------------------ policy for partner A: approved four-eyes, immutable once active
        var rules = new
        {
            @base = "NET_PRICE_EX_VAT",
            components = new object[]
            {
                new { type = "PERCENT", pct = 1 },
                new { type = "TIERED", measure = "UNITS", mode = "WHOLE", tiers = new object[] { new { from = 0, pct = 0 }, new { from = 2, pct = 0.5 } } },
                new { type = "BONUS", measure = "UNITS", threshold = 2, amount = 10_000_000 },
            },
            caps = new { perTransaction = 100_000_000 },
            period = new { countOn = "DEPOSIT_PAID", kind = "MONTH" },
            rounding = new { mode = "HALF_UP", unit = 1 },
        };
        var scopeA = new { projectIds = new[] { c.A.Project }, partnerIds = new[] { c.PartnerA } };
        var draft = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/policies", Policy(le, "HH-F1A", 10, scopeA, rules, stages)), Created);
        Assert.Equal("AGY_COMMISSION_POLICY_EXISTS", (await adm.Post("/api/v1/agy/commission/policies", Policy(le, "HH-F1A", 10, scopeA, rules, stages))).ErrorCode);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/policies/{draft.Id}/submit", new { rowVersion = Rv(draft) }), Ok);
        Assert.Equal("FORBIDDEN", (await adm.Post($"/api/v1/agy/commission/policies/{draft.Id}/retire", new { rowVersion = Rv(draft), reason = "Thử" })).ErrorCode);
        var admInbox = (await TenantScenario.Ok(adm.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray();
        Assert.DoesNotContain(admInbox, x => x.GetProperty("documentType").GetString() == "AGENCY_COMMISSION_POLICY");   // the author never approves
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_POLICY", draft.Id, "APPROVE", "Đã duyệt"), Ok);
        var active = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/policies/{draft.Id}"), Ok);
        Assert.Equal("ACTIVE", Status(active));
        Assert.Equal("AGY_COMMISSION_POLICY_IMMUTABLE", (await adm.Put($"/api/v1/agy/commission/policies/{draft.Id}",
            Policy(le, "HH-F1A", 10, scopeA, rules, stages) is var body ? Merge(body, Rv(active)) : null)).ErrorCode);
        var v2 = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/policies/{draft.Id}/versions"), Created);
        Assert.Equal((2, "DRAFT"), (v2.Data.GetProperty("versionNo").GetInt32(), Status(v2)));
        Assert.Equal("AGY_COMMISSION_POLICY_CONFLICT", (await adm.Post($"/api/v1/agy/commission/policies/{draft.Id}/versions")).ErrorCode);

        // ambiguity: another policy over the same partners / project / dates with the same priority is refused; another priority is fine
        var all = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/policies", Policy(le, "HH-CHUNG", 10, new { }, rules, stages)), Created);
        Assert.Equal("AGY_COMMISSION_POLICY_AMBIGUOUS", (await adm.Post($"/api/v1/agy/commission/policies/{all.Id}/submit", new { rowVersion = Rv(all) })).ErrorCode);
        all = await TenantScenario.Ok(adm.Put($"/api/v1/agy/commission/policies/{all.Id}", Merge(Policy(le, "HH-CHUNG", 5, new { }, rules, stages), Rv(all))), Ok);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/policies/{all.Id}/submit", new { rowVersion = Rv(all) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_POLICY", all.Id, "APPROVE"), Ok);

        // ------------------------------------------------------------------ scripted deals of partner A (last month) and B
        var price = (List: 1_000_000_000m, Net: 1_000_000_000m, Land: 200_000_000m, Vat: 80_000_000m, Fund: 20_000_000m);
        AgencyDeal Deal(long tx, long partner, string status, DateOnly? deposit, DateOnly? signed = null, DateOnly? closed = null,
            params (DateOnly On, decimal Amount)[] money) =>
            new(new AgencyDealFacts(tx, $"GD{tx}", le, c.A.Project, c.A.Tower, 800_000 + tx, partner, status, closed is null, null, At(m0.AddDays(-5)), price.List,
                0, price.Net, price.Land, price.Vat, price.Fund, price.Net + price.Vat + price.Fund, deposit is { } d ? At(d) : null, signed is { } s ? At(s) : null,
                null, closed is { } cl ? At(cl) : null), "APT", money.Select(m => new CollectedMoney(tx, At(m.On), m.Amount)).ToList());
        var script = new List<AgencyDeal>
        {
            Deal(1, c.PartnerA, "CONTRACT_SIGNED", m0, m0.AddDays(4), null, (m0, 300_000_000m), (m0.AddDays(5), 300_000_000m)),   // 600M ≥ 50% of 1.08 bn
            Deal(2, c.PartnerA, "DEPOSITED", m0.AddDays(1)),
            Deal(3, c.PartnerA, "DEPOSITED", m0.AddDays(2)),
            Deal(4, c.PartnerA, "BOOKED", null),
            Deal(5, c.PartnerB, "DEPOSITED", m0.AddDays(1)),
        };
        Api.AgencyDeals[c.A.TenantId] = script;
        Assert.Equal("FORBIDDEN", (await head.Post("/api/v1/agy/commission/recalculate", new { })).ErrorCode);
        var r1 = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { }), Ok);
        Assert.Empty(r1.Data.GetProperty("issues").EnumerateArray());
        async Task<List<JsonElement>> Lines(string query = "") =>
            (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/lines?pageSize=500{query}"), Ok)).Data.GetProperty("items").EnumerateArray().ToList();
        decimal Amt(List<JsonElement> ls, long tx, string stage) => ls.Single(l => l.GetProperty("transactionId").ValueKind == JsonValueKind.Number
            && l.GetProperty("transactionId").GetInt64() == tx && l.GetProperty("stageKey").GetString() == stage && l.GetProperty("lineType").GetString() == "STAGE")
            .GetProperty("amount").GetDecimal();
        string St(List<JsonElement> ls, long tx, string stage) => ls.Single(l => l.GetProperty("transactionId").ValueKind == JsonValueKind.Number
            && l.GetProperty("transactionId").GetInt64() == tx && l.GetProperty("stageKey").GetString() == stage && l.GetProperty("lineType").GetString() == "STAGE")
            .GetProperty("status").GetString()!;
        var lines = await Lines($"&partnerId={c.PartnerA}");
        // 3 deals counted last month ≥ 2 units ⇒ every deal at 1% + 0.5% (WHOLE) = 15M; split 30 / 40 / 30.
        Assert.Equal((4_500_000m, "EARNED"), (Amt(lines, 1, "DEPOSIT_PAID"), St(lines, 1, "DEPOSIT_PAID")));
        Assert.Equal((6_000_000m, "EARNED"), (Amt(lines, 1, "PAID_PCT_50"), St(lines, 1, "PAID_PCT_50")));   // customer paid 55% of the contract value
        Assert.Equal((4_500_000m, "PENDING"), (Amt(lines, 1, "HANDOVER_COMPLETED"), St(lines, 1, "HANDOVER_COMPLETED")));
        Assert.Equal((4_500_000m, "EARNED"), (Amt(lines, 3, "DEPOSIT_PAID"), St(lines, 3, "DEPOSIT_PAID")));
        Assert.Equal("PENDING", St(lines, 2, "PAID_PCT_50"));
        Assert.Equal((3_000_000m, "PENDING"), (Amt(lines, 4, "DEPOSIT_PAID"), St(lines, 4, "DEPOSIT_PAID")));   // not counted yet: provisional 1%
        var bonus = lines.Single(l => l.GetProperty("lineType").GetString() == "BONUS");
        Assert.Equal((10_000_000m, "EARNED", m0End.ToString("yyyy-MM-dd")), (bonus.GetProperty("amount").GetDecimal(), bonus.GetProperty("status").GetString(),
            bonus.GetProperty("earnedOn").GetString()));
        var evidence = JsonDocument.Parse(lines.First(l => l.GetProperty("stageKey").GetString() == "DEPOSIT_PAID").GetProperty("evidenceJson").GetString()!).RootElement;
        Assert.Equal("HH-F1A", evidence.GetProperty("policy").GetProperty("policyCode").GetString());
        Assert.Equal(1_000_000_000m, evidence.GetProperty("base").GetProperty("amount").GetDecimal());
        Assert.True(evidence.GetProperty("amountsExcludeVat").GetBoolean());
        // partner B falls under the general policy (priority 5): 1% + 0% (one unit) = 10M
        Assert.Equal(3_000_000m, Amt(await Lines($"&partnerId={c.PartnerB}"), 5, "DEPOSIT_PAID"));

        // recalculation is idempotent
        var r2 = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { partnerId = c.PartnerA }), Ok);
        Assert.Equal((0, 0, 0), (r2.Data.GetProperty("created").GetInt32(), r2.Data.GetProperty("updated").GetInt32(), r2.Data.GetProperty("reversed").GetInt32()));
        Assert.Equal(lines.Count, (await Lines($"&partnerId={c.PartnerA}")).Count);

        // ------------------------------------------------------------------ statement: generate, adjust, dispute, return, confirm, approve, paid
        var gen = new { partnerId = c.PartnerA, legalEntityId = le, periodFrom = m0.ToString("yyyy-MM-dd"), periodTo = m0End.ToString("yyyy-MM-dd") };
        Assert.Equal("FORBIDDEN", (await head.Post("/api/v1/agy/commission/statements", gen)).ErrorCode);
        var stm = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/statements", gen), Created);
        Assert.Equal((29_500_000m, 5), (stm.Data.GetProperty("totalAmount").GetDecimal(), stm.Data.GetProperty("lineCount").GetInt32()));   // 4.5+6+4.5+4.5+10
        Assert.Equal("AGY_COMMISSION_STATEMENT_EXISTS", (await adm.Post("/api/v1/agy/commission/statements", gen)).ErrorCode);
        Assert.Equal(10_500_000m, stm.Data.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("transactionId").ValueKind == JsonValueKind.Number
            && u.GetProperty("transactionId").GetInt64() == 1).GetProperty("amount").GetDecimal());   // per unit, for the later cost deferral
        Assert.Equal("VALIDATION_ERROR", (await adm.Post($"/api/v1/agy/commission/statements/{stm.Id}/adjustments", new { amount = 500_000m,
            rowVersion = Rv(stm) })).ErrorCode);   // reason required
        stm = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{stm.Id}/adjustments", new { amount = 500_000m, transactionId = 1,
            reason = "Bù chênh lệch làm tròn theo biên bản đối chiếu", rowVersion = Rv(stm) }), Ok);
        Assert.Equal(30_000_000m, stm.Data.GetProperty("totalAmount").GetDecimal());
        await PayeeAsync(adm, c.PartnerA, new { payeeType = "DOANH_NGHIEP" });   // ADR-080: payee tax profile required before submission
        stm = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{stm.Id}/submit", new { rowVersion = Rv(stm) }), Ok);
        Assert.Equal("SUBMITTED", Status(stm));

        // agency portal: own data only
        var agencyUser = new { userType = "AGENCY", partnerId = c.PartnerA, userName = "daily.hh", email = "daily.hh@example.test", fullName = "Đại lý HH",
            initialPassword = TenantScenario.Password, legalEntityIds = new[] { le } };
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/portal-users", agencyUser), Created);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/portal-users", agencyUser with { partnerId = c.PartnerB, userName = "daily.b", email = "daily.b@example.test" }),
            Created);
        var fa = await t.SignInAsync(Api, "daily.hh");
        var fb = await t.SignInAsync(Api, "daily.b");
        var myLines = (await TenantScenario.Ok(fa.Get("/api/v1/agency/me/commission/lines"), Ok)).Data.EnumerateArray().ToList();
        Assert.All(myLines, l => Assert.Equal(c.PartnerA, l.GetProperty("partnerId").GetInt64()));
        Assert.All(myLines, l => Assert.Equal("{}", l.GetProperty("evidenceJson").GetString()));
        Assert.Single((await TenantScenario.Ok(fa.Get("/api/v1/agency/me/commission/statements"), Ok)).Data.EnumerateArray());
        Assert.Empty((await TenantScenario.Ok(fb.Get("/api/v1/agency/me/commission/statements"), Ok)).Data.EnumerateArray());
        Assert.DoesNotContain((await TenantScenario.Ok(fb.Get("/api/v1/agency/me/commission/lines"), Ok)).Data.EnumerateArray(),
            l => l.GetProperty("partnerId").GetInt64() == c.PartnerA);
        Assert.Equal("NOT_FOUND", (await fb.Get($"/api/v1/agency/me/commission/statements/{stm.Id}")).ErrorCode);
        Assert.Equal("NOT_FOUND", (await fb.Post($"/api/v1/agency/me/commission/statements/{stm.Id}/confirm", new { })).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await fa.Get("/api/v1/agy/commission/lines")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await adm.Get("/api/v1/agency/me/commission/lines")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await fa.Post($"/api/v1/agency/me/commission/statements/{stm.Id}/dispute", new { note = "" })).ErrorCode);
        await TenantScenario.Ok(fa.Post($"/api/v1/agency/me/commission/statements/{stm.Id}/dispute", new { note = "Thiếu thưởng chỉ tiêu tháng trước" }), Ok);
        Assert.Equal("AGY_COMMISSION_STATEMENT_DISPUTED", (await ActAsync(head, "AGENCY_COMMISSION_STATEMENT", stm.Id, "APPROVE")).ErrorCode);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", stm.Id, "RETURN", "Đối chiếu lại với đại lý"), Ok);
        stm = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{stm.Id}"), Ok);
        Assert.Equal("DRAFT", Status(stm));
        stm = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{stm.Id}/submit", new { rowVersion = Rv(stm) }), Ok);
        await TenantScenario.Ok(fa.Post($"/api/v1/agency/me/commission/statements/{stm.Id}/confirm", new { note = "Đồng ý" }), Ok);
        Assert.Equal("INVALID_TRANSITION", (await c.Pay.Post($"/api/v1/agy/commission/statements/{stm.Id}/mark-paid", new { rowVersion = Rv(stm),
            paymentReference = "UNC-001", paidDate = Today, paymentMethod = "BANK_TRANSFER" })).ErrorCode);   // not approved yet
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", stm.Id, "APPROVE", "Khớp đối chiếu"), Ok);
        stm = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{stm.Id}"), Ok);
        Assert.Equal(("APPROVED", "CONFIRMED"), (Status(stm), stm.Data.GetProperty("agencyResponse").GetString()));
        // ADR-080: a DOANH_NGHIEP statement is paid only once the agency's VAT invoice is recorded (expected rate approved by the chief accountant)
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_VAT_EXPECTED_RATE", new { ratePct = 10, toleranceVnd = 0 });
        stm = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{stm.Id}/invoice", new { invoiceNo = "00000123", invoiceSeries = "1C26TAA",
            invoiceDate = Today, amountExVat = 30_000_000m, vatAmount = 3_000_000m, rowVersion = Rv(stm) }), Ok);
        // ADR-095: the sales side (statement manager) cannot record the payment any more
        Assert.Equal("FORBIDDEN", (await adm.Post($"/api/v1/agy/commission/statements/{stm.Id}/mark-paid", new { rowVersion = Rv(stm), paymentReference = "UNC-001",
            paidDate = Today, paymentMethod = "BANK_TRANSFER" })).ErrorCode);
        Assert.Equal("SOD_VIOLATION", (await head.Post($"/api/v1/agy/commission/statements/{stm.Id}/mark-paid", new { rowVersion = Rv(stm),
            paymentReference = "UNC-001", paidDate = Today, paymentMethod = "BANK_TRANSFER" })).ErrorCode);   // the approver
        stm = await TenantScenario.Ok(c.Pay.Post($"/api/v1/agy/commission/statements/{stm.Id}/mark-paid", new { rowVersion = Rv(stm), paymentReference = "UNC-001",
            paidDate = Today, paymentMethod = "BANK_TRANSFER" }), Ok);
        Assert.Equal("PAID", Status(stm));
        Assert.All(stm.Data.GetProperty("lines").EnumerateArray(), l => Assert.Equal("PAID", l.GetProperty("status").GetString()));

        // ------------------------------------------------------------------ cancellation after payment: REVERSE_ALL claws back what was paid
        lock (script) script[2] = Deal(3, c.PartnerA, "CANCELLED", m0.AddDays(2), closed: today);
        var r3 = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { partnerId = c.PartnerA }), Ok);
        lines = await Lines($"&partnerId={c.PartnerA}&transactionId=3");
        Assert.Equal("REVERSED", St(lines, 3, "PAID_PCT_50"));
        Assert.Equal("REVERSED", St(lines, 3, "HANDOVER_COMPLETED"));
        Assert.Equal("PAID", St(lines, 3, "DEPOSIT_PAID"));   // paid stays paid; a negative line goes to the next statement
        var claw = lines.Single(l => l.GetProperty("lineType").GetString() == "CLAWBACK");
        Assert.Equal((-4_500_000m, "EARNED"), (claw.GetProperty("amount").GetDecimal(), claw.GetProperty("status").GetString()));
        // still 2 units last month: no tier change for the others; the next run changes nothing
        Assert.Empty(await Lines($"&partnerId={c.PartnerA}&lineType=ADJUSTMENT"));
        var r4 = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { partnerId = c.PartnerA }), Ok);
        Assert.Equal((0, 0, 0), (r4.Data.GetProperty("created").GetInt32(), r4.Data.GetProperty("updated").GetInt32(), r4.Data.GetProperty("reversed").GetInt32()));

        // ADR-095 (BQ-173): the period is in a PAID statement – a deal dropping it below the tier no longer recalculates its tiers or its bonus
        // (no negative adjustment on the deals already paid; the cancelled deal itself is handled by its clawback mode)
        lock (script) script[1] = Deal(2, c.PartnerA, "CANCELLED", m0.AddDays(1), closed: today);
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { partnerId = c.PartnerA }), Ok);
        Assert.Empty(await Lines($"&partnerId={c.PartnerA}&lineType=ADJUSTMENT"));
        Assert.Contains(await Lines($"&partnerId={c.PartnerA}&transactionId=2"), l => l.GetProperty("lineType").GetString() == "CLAWBACK");

        // ------------------------------------------------------------------ guards below the application; nothing reaches the ledger
        await using var rt = new SqlConnection(db.RuntimeConnectionString);
        await rt.OpenAsync();
        await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId = c.A.TenantId, le = le.ToString() });
        async Task Throws(int number, string sql, object? p = null) =>
            Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p))).Number);
        await Throws(51125, "UPDATE agy.CommissionPolicy SET RulesJson = N'{}' WHERE Id = @Id", new { draft.Id });
        await Throws(51126, "UPDATE agy.CommissionLine SET Amount = Amount + 1 WHERE Id = @Id", new { Id = claw.GetProperty("id").GetInt64() });
        await Throws(51127, "UPDATE agy.CommissionStatement SET Status = 'DRAFT' WHERE Id = @Id", new { stm.Id });
        await Throws(229, "DELETE FROM agy.CommissionLine WHERE Id = @Id", new { Id = claw.GetProperty("id").GetInt64() });
        Assert.Equal(0, await rt.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM gl.JournalEntry"));
        Api.AgencyDeals.TryRemove(c.A.TenantId, out _);
    }

    private static Dictionary<string, object?> Merge(object body, string rowVersion)
    {
        var d = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(body))!;
        d["rowVersion"] = rowVersion;
        return d;
    }

    [SkippableFact]
    public async Task Commission_on_a_real_agency_deal_is_earned_when_the_deposit_is_paid_by_the_worker_job()
    {
        Skip.IfNot(db.Available, Skip_);
        var c = await ArrangeCommissionAsync(1);
        var (t, adm, head, a) = (c.A.T, c.Adm, c.Head, c.A);
        var p1 = a.Units[0];
        await ApproveRuleAsync(a.Maker, a.Approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false, queueEnabled = false });
        await ApproveRuleAsync(a.Maker, a.Approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(a.Maker, a.Approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(a.Maker, a.Approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(a.TenantId, t.LegalEntityId, a.Tower, "DEPOSIT");

        // distribution contract (approved by the head) and allocation of the unit to partner A
        var terms = new { basis = "NET_EX_VAT", ratePct = 1m, paymentCondition = "Theo chính sách hoa hồng đã duyệt" };
        var doc = (await TenantScenario.Ok(adm.Upload("/api/v1/doc/documents", "hdpp.pdf", DocumentTests.Pdf("HDPP"),
            new Dictionary<string, string> { ["title"] = "HĐPP", ["category"] = "CONTRACT", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        var ctr = await TenantScenario.Ok(adm.Post("/api/v1/agy/contracts", new { partnerId = c.PartnerA, projectId = a.Project, validFrom = Today,
            validTo = BusinessToday.AddYears(1).ToString("yyyy-MM-dd"), commissionTerms = terms, signedDocumentId = doc }), Created);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr.Id}/allocations", new { propertyId = p1 }), Ok);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr.Id}/submit", new { rowVersion = Rv(ctr) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_CONTRACT", ctr.Id, "APPROVE"), Ok);

        // policy scoped by the distribution contract: 1% of the net price before VAT, 100% when the deposit is paid
        await ApprovePolicyAsync(adm, head, Policy(t.LegalEntityId, "HH-HD", 1, new { distributionContractIds = new[] { ctr.Id }, propertyTypes = new[] { "APT" } },
            new { @base = "NET_PRICE_EX_VAT", components = new object[] { new { type = "PERCENT", pct = 1 } }, rounding = new { mode = "DOWN", unit = 1 } },
            new object[] { new { trigger = "DEPOSIT_PAID", pct = 100 } }, "REVERSE_UNEARNED", Today));

        // agency deal: hold → quotation accepted → deposit → receipts confirmed
        var h = await TenantScenario.Ok(a.Sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = a.CustA, salesChannel = "AGENCY",
            agencyPartnerId = (long?)c.PartnerA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(a.Sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = a.PlanId, customerId = a.CustA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(a.Sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        var accepted = await TenantScenario.Ok(a.Sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        var net = accepted.Data.GetProperty("netPriceExVat").GetDecimal();
        await a.Sales.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(a.Sales.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);

        // before the deposit is paid: a pending line with the projected amount
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { }), Ok);
        var line = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/lines?transactionId={tx}"), Ok)).Data.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(("PENDING", Math.Floor(net / 100m)), (line.GetProperty("status").GetString(), line.GetProperty("amount").GetDecimal()));

        var cashierRole = await RoleAsync(t, "CASHIER_HH", "prj.project.view", "sal.transaction.view", "sal.deposit.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm");
        var cashier = await UserWithRoleAsync(t, "cashierhh", cashierRole);
        var accountant = await UserWithRoleAsync(t, "accountanthh", cashierRole);
        var rc = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "CASH", receivedDate = Today,
            amount = 300_000_000m }), Created);
        await accountant.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{rc.Id}/confirm"), Ok);
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(a.Sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));

        // the Worker job (no user) earns the stage; a manual run afterwards changes nothing
        await using (var sp = CommissionWorker())
            Assert.Contains("created=0 updated=1", await sp.GetRequiredService<ScheduledJobRunner>().RunNowAsync(CommissionRecalcJob.JobId));
        line = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/lines?transactionId={tx}"), Ok)).Data.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(("EARNED", Today), (line.GetProperty("status").GetString(), line.GetProperty("earnedOn").GetString()));
        var again = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { }), Ok);
        Assert.Equal((0, 0), (again.Data.GetProperty("created").GetInt32(), again.Data.GetProperty("updated").GetInt32()));

        // the statement shows the unit and project codes (through the M06 / M04 contracts), not internal ids
        var stm = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/statements", new { partnerId = c.PartnerA, legalEntityId = t.LegalEntityId,
            periodFrom = Today, periodTo = Today }), Created);
        var unit = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{stm.Id}"), Ok)).Data.GetProperty("units").EnumerateArray().Single();
        var code = (await TenantScenario.Ok(a.Pm.Get($"/api/v1/prop/properties/{p1}"), Ok)).Data.GetProperty("propertyCode").GetString();
        Assert.Equal((p1, code, "SAL"), (unit.GetProperty("propertyId").GetInt64(), unit.GetProperty("propertyCode").GetString(),
            unit.GetProperty("projectCode").GetString()));
    }

    private ServiceProvider CommissionWorker()
    {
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
        s.AddAgencyJobs();
        s.AddScoped<IBusinessRules, LandBase.Platform.Rules.BusinessRuleService>();
        s.AddSingleton<ScheduledJobRunner>();
        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
