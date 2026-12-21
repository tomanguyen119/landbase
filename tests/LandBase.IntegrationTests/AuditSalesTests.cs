using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// A05 audit (ADR-116) – Sales &amp; CRM: the opportunity is the working object of a sale (one customer, many opportunities; shortlist; activities such
/// as site visits; stage follows the deal), a hold must name the customer's own open opportunity, customer ownership (sales person / agency /
/// protection) changes only with a reason and is audited, an accepted price is not changed by a later policy, cancel and swap keep the opportunity
/// consistent, agencies see only their own deals, and the funnel report counts what happened.
/// </summary>
public sealed partial class SalesTests
{
    private static readonly string[] SellerPermissions =
    [
        "prj.project.view", "prop.property.view", "crm.customer.view", "crm.customer.create", "crm.consent.view", "crm.consent.manage",
        "crm.lead.view", "crm.lead.create", "crm.lead.update", "crm.lead.convert", "crm.opportunity.view", "crm.opportunity.manage",
        "crm.activity.view", "crm.activity.manage", "sal.transaction.view", "sal.transaction.hold", "sal.transaction.party.manage",
        "sal.quotation.view", "sal.quotation.create", "sal.quotation.accept", "sal.deposit.view", "sal.deposit.create", "sal.cancellation.view",
        "sal.cancellation.create", "sal.swap.view", "sal.swap.create", "col.schedule.view",
    ];

    private async Task<(ApiUser User, long Id)> SellerAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return (u, id);
    }

    private static string Stage(ApiUser.Result r) => r.Data.GetProperty("stage").GetString()!;

    [SkippableFact]
    public async Task Audit_A05_opportunity_shortlist_activities_and_stage_follow_the_deal()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(3);
        var (p1, p2, _) = (units[0], units[1], units[2]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        var (seller, _) = await SellerAsync(t, "seller", await RoleAsync(t, "SELLER_A05", SellerPermissions));

        // One customer, several opportunities (repeat purchase in the same project is allowed); each one its own record.
        var o1 = await TenantScenario.Ok(seller.Post("/api/v1/crm/opportunities", new { customerId = custA, projectId = project, expectedValue = 4_000_000_000m }),
            Created);
        Assert.Equal(("NEW", custA), (Stage(o1), o1.Data.GetProperty("customerId").GetInt64()));
        Assert.StartsWith("CH", o1.Data.GetProperty("opportunityCode").GetString());
        var o2 = await TenantScenario.Ok(seller.Post("/api/v1/crm/opportunities", new { customerId = custA, projectId = project }), Created);
        Assert.Equal(2, (await TenantScenario.Ok(seller.Get($"/api/v1/crm/opportunities?customerId={custA}"), Ok)).Data.GetArrayLength());
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/crm/opportunities", new { customerId = custA, projectId = project })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await seller.Post("/api/v1/crm/opportunities", new { customerId = custA })).ErrorCode);

        // Pre-deal stages are moved by people; HOLD / DEPOSIT are not theirs to set.
        Assert.Equal("VALIDATION_ERROR", (await seller.Post($"/api/v1/crm/opportunities/{o1.Id}/stage", new { stage = "HOLD", rowVersion = Rv(o1) })).ErrorCode);
        var o1Visit = await TenantScenario.Ok(seller.Post($"/api/v1/crm/opportunities/{o1.Id}/stage", new { stage = "SITE_VISIT", rowVersion = Rv(o1),
            note = "Hẹn đi xem nhà mẫu" }), Ok);
        Assert.Equal("SITE_VISIT", Stage(o1Visit));
        Assert.Equal("CONCURRENCY_CONFLICT", (await seller.Post($"/api/v1/crm/opportunities/{o1.Id}/stage", new { stage = "NEGOTIATION", rowVersion = Rv(o1) })).ErrorCode);

        // Activities belong to the opportunity (the customer comes from it; another customer is refused – histories never mix).
        var visit = await TenantScenario.Ok(seller.Post("/api/v1/crm/activities", new { opportunityId = o1.Id, activityType = "SITE_VISIT",
            subject = "Đi xem căn mẫu A-1201", done = true }), Created);
        Assert.Equal((o1.Id, custA), (visit.Data.GetProperty("opportunityId").GetInt64(), visit.Data.GetProperty("customerId").GetInt64()));
        Assert.Equal("VALIDATION_ERROR", (await seller.Post("/api/v1/crm/activities", new { opportunityId = o1.Id, customerId = custB, activityType = "CALL",
            subject = "Gọi nhầm khách" })).ErrorCode);
        Assert.Single((await TenantScenario.Ok(seller.Get($"/api/v1/crm/activities?opportunityId={o1.Id}"), Ok)).Data.EnumerateArray());

        // Shortlist: units of the opportunity's project, once each; not a reservation (the unit stays AVAILABLE).
        var shortlist = await TenantScenario.Ok(seller.Post($"/api/v1/crm/opportunities/{o1.Id}/interests", new { propertyId = p1, interestLevel = "HIGH" }), Ok);
        var interest = Assert.Single(shortlist.Data.EnumerateArray());
        Assert.Equal(("A-1201", "AVAILABLE"), (interest.GetProperty("propertyCode").GetString(), interest.GetProperty("salesStatus").GetString()));
        await TenantScenario.Ok(seller.Post($"/api/v1/crm/opportunities/{o1.Id}/interests", new { propertyId = p2 }), Ok);
        Assert.Equal("CRM_INTEREST_EXISTS", (await seller.Post($"/api/v1/crm/opportunities/{o1.Id}/interests", new { propertyId = p1 })).ErrorCode);
        var removed = await TenantScenario.Ok(seller.Delete($"/api/v1/crm/opportunities/{o1.Id}/interests/{interest.GetProperty("id").GetInt64()}"), Ok);
        Assert.Equal(p2, Assert.Single(removed.Data.EnumerateArray()).GetProperty("propertyId").GetInt64());

        // A hold must name the customer's own open opportunity of the same project (was: any id accepted silently).
        Assert.Equal("SAL_OPPORTUNITY_MISMATCH", (await seller.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custB, opportunityId = o1.Id })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await seller.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA, opportunityId = 987654321L })).ErrorCode);
        var h1 = await TenantScenario.Ok(seller.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA, opportunityId = o1.Id }), Created);
        var tx1 = h1.Data.GetProperty("transactionId").GetInt64();
        var o1Held = await TenantScenario.Ok(seller.Get($"/api/v1/crm/opportunities/{o1.Id}"), Ok);
        Assert.Equal(("HOLD", tx1), (Stage(o1Held), o1Held.Data.GetProperty("transactionId").GetInt64()));
        Assert.Equal("CRM_OPPORTUNITY_HAS_ACTIVE_DEAL", (await seller.Post($"/api/v1/crm/opportunities/{o1.Id}/stage",
            new { stage = "NEGOTIATION", rowVersion = Rv(o1Held) })).ErrorCode);

        // The deal falls (hold released): the stage stays as the record of what happened, and the person may move it back.
        await TenantScenario.Ok(seller.Post($"/api/v1/sal/holds/{h1.Id}/release", new { rowVersion = Rv(h1), reason = "Khách cân nhắc thêm" }), Ok);
        var o1Back = await TenantScenario.Ok(seller.Post($"/api/v1/crm/opportunities/{o1.Id}/stage", new { stage = "NEGOTIATION", rowVersion = Rv(o1Held) }), Ok);
        Assert.Equal("NEGOTIATION", Stage(o1Back));

        // A closed opportunity is not used for a new deal.
        await TenantScenario.Ok(seller.Post($"/api/v1/crm/opportunities/{o2.Id}/close-lost", new { lostReasonCode = "PRICE", rowVersion = Rv(o2) }), Ok);
        Assert.Equal("SAL_OPPORTUNITY_CLOSED", (await seller.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA, opportunityId = o2.Id })).ErrorCode);

        // Evidence: stage moves and the deal link are audited, the shortlist row is never deleted (soft delete only).
        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var actions = (await sys.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE TenantId = @tenantId AND EntityName = 'crm.Opportunity' AND EntityId = @Id",
            new { tenantId, o1.Id })).ToList();
        Assert.Contains("CREATE", actions);
        Assert.Equal(2, actions.Count(a => a == "STAGE_CHANGE"));
        Assert.Contains("DEAL_LINK", actions);
        Assert.Equal(2, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crm.OpportunityInterest WHERE OpportunityId = @Id", new { o1.Id }));
        await using var rt = new SqlConnection(db.RuntimeConnectionString);
        await rt.OpenAsync();
        await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId, le = t.LegalEntityId.ToString() });
        var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM crm.OpportunityInterest WHERE OpportunityId = @Id", new { o1.Id }));
        Assert.Equal(229, e.Number);
    }

    [SkippableFact]
    public async Task Audit_A05_accepted_price_survives_a_policy_change_and_cancel_or_swap_keep_the_opportunity_consistent()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(3);
        var (p1, p2, p3) = (units[0], units[1], units[2]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 10, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        var (seller, _) = await SellerAsync(t, "seller", await RoleAsync(t, "SELLER_A05", SellerPermissions));
        async Task<ApiUser.Result> Accepted(long propertyId, long customerId, long transactionId)
        {
            var q = await TenantScenario.Ok(seller.Post("/api/v1/sal/quotations", new { propertyId, paymentPlanTemplateId = planId, customerId, transactionId }), Created);
            var issued = await TenantScenario.Ok(seller.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
            return await TenantScenario.Ok(seller.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        }

        // ------------------------------------------------------------------ booked deal with its opportunity
        var o1 = await TenantScenario.Ok(seller.Post("/api/v1/crm/opportunities", new { customerId = custA, projectId = project }), Created);
        var h1 = await TenantScenario.Ok(seller.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA, opportunityId = o1.Id }), Created);
        var tx1 = h1.Data.GetProperty("transactionId").GetInt64();
        var q1 = await Accepted(p1, custA, tx1);
        var agreed = (q1.Data.GetProperty("totalPrice").GetDecimal(), q1.Data.GetProperty("netPriceExVat").GetDecimal());
        Assert.Equal(4_178_000_000m, agreed.Item1);

        // A new discount policy approved after the customer accepted: the accepted quotation (the agreed price) does not move; a new quote would.
        var policy = await TenantScenario.Ok(pm.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "LATE",
            policyName = "Ưu đãi sau", policyType = "DISCOUNT", effectiveFrom = Today, priority = 10, stackable = true, condition = new { v = 1 },
            calculation = new { v = 1, effect = "PRICE_REDUCTION", type = "PCT_OF_BASE", @base = "LIST_PRICE_EX_VAT", pct = 5 } }), Created);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/sales-policies/{policy.Id}/submit", new { rowVersion = Rv(policy) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "SALES_POLICY", policy.Id, "APPROVE"), Ok);
        var q1Now = await TenantScenario.Ok(seller.Get($"/api/v1/sal/quotations/{q1.Id}"), Ok);
        Assert.Equal(("ACCEPTED", agreed), (Status(q1Now), (q1Now.Data.GetProperty("totalPrice").GetDecimal(), q1Now.Data.GetProperty("netPriceExVat").GetDecimal())));
        Assert.Equal(q1.Id, (await TenantScenario.Ok(seller.Get($"/api/v1/sal/transactions/{tx1}"), Ok)).Data.GetProperty("acceptedQuotationId").GetInt64());
        var fresh = await TenantScenario.Ok(seller.Post("/api/v1/sal/quotations/calculate", new { propertyId = p1, paymentPlanTemplateId = planId,
            customerId = custA, transactionId = tx1 }), Ok);
        Assert.True(fresh.Data.GetProperty("pricing").GetProperty("totalPrice").GetDecimal() < agreed.Item1);

        await seller.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(seller.Post("/api/v1/sal/deposits", new { transactionId = tx1, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var o1Dep = await TenantScenario.Ok(seller.Get($"/api/v1/crm/opportunities/{o1.Id}"), Ok);
        Assert.Equal(("DEPOSIT", tx1), (Stage(o1Dep), o1Dep.Data.GetProperty("transactionId").GetInt64()));
        Assert.Equal(agreed.Item1, (await TenantScenario.Ok(seller.Get($"/api/v1/sal/quotations/{q1.Id}"), Ok)).Data.GetProperty("totalPrice").GetDecimal());

        // ------------------------------------------------------------------ cancel the booking (approved): deal closed, unit out of sale, opportunity free
        var c = await TenantScenario.Ok(seller.Post("/api/v1/sal/cancellations", new { transactionId = tx1, cancelType = "CUSTOMER_REQUEST",
            reason = "Khách không thu xếp được tài chính" }), Created);
        await TenantScenario.Ok(seller.Post($"/api/v1/sal/cancellations/{c.Id}/submit", new { rowVersion = Rv(c) }), Ok);
        Assert.Equal("CRM_OPPORTUNITY_HAS_ACTIVE_DEAL", (await seller.Post($"/api/v1/crm/opportunities/{o1.Id}/stage",
            new { stage = "NEGOTIATION", rowVersion = Rv(o1Dep) })).ErrorCode);
        await TenantScenario.Ok(ActAsync(director, "TRANSACTION_CANCEL", c.Id, "APPROVE", "Đồng ý hủy"), Ok);
        Assert.Equal("CANCELLED", Status(await TenantScenario.Ok(seller.Get($"/api/v1/sal/transactions/{tx1}"), Ok)));
        Assert.Equal("CANCELLED", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p1}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString());
        Assert.Equal("SAL_PROPERTY_NOT_AVAILABLE", (await seller.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custB })).ErrorCode);
        Assert.Equal("NEGOTIATION", Stage(await TenantScenario.Ok(seller.Post($"/api/v1/crm/opportunities/{o1.Id}/stage",
            new { stage = "NEGOTIATION", rowVersion = Rv(o1Dep) }), Ok)));
        Assert.Equal(agreed.Item1, (await TenantScenario.Ok(seller.Get($"/api/v1/sal/quotations/{q1.Id}"), Ok)).Data.GetProperty("totalPrice").GetDecimal());

        // ------------------------------------------------------------------ swap a held deal P2 → P3: the opportunity follows the new deal
        var h2 = await TenantScenario.Ok(seller.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA, opportunityId = o1.Id }), Created);
        var tx2 = h2.Data.GetProperty("transactionId").GetInt64();
        var w = await TenantScenario.Ok(seller.Post("/api/v1/sal/swaps", new { fromTransactionId = tx2, toPropertyId = p3, reason = "Khách muốn tầng cao" }), Created);
        var tx3 = w.Data.GetProperty("toTransactionId").GetInt64();
        await Accepted(p3, custA, tx3);
        var wFresh = await TenantScenario.Ok(seller.Get($"/api/v1/sal/swaps/{w.Id}"), Ok);
        await TenantScenario.Ok(seller.Post($"/api/v1/sal/swaps/{w.Id}/submit", new { rowVersion = Rv(wFresh) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "UNIT_SWAP", w.Id, "APPROVE", "Đồng ý đổi căn"), Ok);
        Assert.Equal("SWAPPED_OUT", Status(await TenantScenario.Ok(seller.Get($"/api/v1/sal/transactions/{tx2}"), Ok)));
        var tx3Dto = await TenantScenario.Ok(seller.Get($"/api/v1/sal/transactions/{tx3}"), Ok);
        Assert.Equal(("HOLD", o1.Id), (Status(tx3Dto), tx3Dto.Data.GetProperty("opportunityId").GetInt64()));
        var o1Swapped = await TenantScenario.Ok(seller.Get($"/api/v1/crm/opportunities/{o1.Id}"), Ok);
        Assert.Equal(("HOLD", tx3), (Stage(o1Swapped), o1Swapped.Data.GetProperty("transactionId").GetInt64()));
        // History of the customer is intact: three deals, each with its own status.
        var deals = (await TenantScenario.Ok(seller.Get($"/api/v1/sal/transactions?customerId={custA}"), Ok)).Data.GetProperty("items").EnumerateArray()
            .ToDictionary(x => x.GetProperty("id").GetInt64(), x => x.GetProperty("status").GetString());
        Assert.Equal(("CANCELLED", "SWAPPED_OUT", "HOLD"), (deals[tx1], deals[tx2], deals[tx3]));
    }

    [SkippableFact]
    public async Task Audit_A05_customer_ownership_is_audited_protected_and_agencies_see_only_their_own_deals()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(3);
        var (p1, p2, p3) = (units[0], units[1], units[2]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        var sellerRole = await RoleAsync(t, "SELLER_A05", SellerPermissions);
        var (seller, sellerId) = await SellerAsync(t, "seller", sellerRole);
        var (rival, _) = await SellerAsync(t, "rival", sellerRole);
        var (lead, _) = await SellerAsync(t, "teamlead", await RoleAsync(t, "TEAM_LEAD_A05", "crm.customer.view", "crm.customer.reassign"));

        // ------------------------------------------------------------------ agencies F1 and F2, each with an active contract and one unit
        var adminRole = await RoleAsync(t, "AGENCY_ADMIN", "prj.project.view", "prop.property.view", "doc.document.view", "doc.document.upload",
            "agy.partner.view", "agy.partner.manage", "agy.contract.view", "agy.contract.manage", "agy.allocation.manage");
        var headRole = await RoleAsync(t, "AGENCY_HEAD", "prj.project.view", "agy.partner.view", "agy.partner.activate", "agy.contract.view", "agy.contract.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "AGYCTR", workflowName = "AGYCTR", documentType = "AGENCY_CONTRACT",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        var adm = await UserWithRoleAsync(t, "agyadmin", adminRole);
        var head = await UserWithRoleAsync(t, "agyhead", headRole);
        await adm.StepUp(TenantScenario.NewPassword);
        await head.StepUp(TenantScenario.NewPassword);
        async Task<long> AgencyAsync(string code, string taxCode, long unit)
        {
            var partner = await TenantScenario.Ok(adm.Post("/api/v1/agy/partners", new { partnerCode = code, partnerName = $"Đại lý {code}", taxCode }), Created);
            await TenantScenario.Ok(head.Post($"/api/v1/agy/partners/{partner.Id}/activate", new { rowVersion = Rv(partner) }), Ok);
            var doc = (await TenantScenario.Ok(adm.Upload("/api/v1/doc/documents", $"{code}.pdf", DocumentTests.Pdf($"HDPP {code}"),
                new Dictionary<string, string> { ["title"] = $"HĐPP {code}", ["category"] = "CONTRACT", ["confidentiality"] = "INTERNAL" }), Created)).Id;
            var ctr = await TenantScenario.Ok(adm.Post("/api/v1/agy/contracts", new { partnerId = partner.Id, projectId = project, validFrom = Today,
                validTo = BusinessToday.AddYears(1).ToString("yyyy-MM-dd"), commissionTerms = new { basis = "NET_EX_VAT", ratePct = 2m, paymentCondition = "Đủ 30%" },
                signedDocumentId = doc }), Created);
            await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr.Id}/allocations", new { propertyId = unit, isExclusive = true }), Ok);
            await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr.Id}/submit", new { rowVersion = Rv(ctr) }), Ok);
            await TenantScenario.Ok(ActAsync(head, "AGENCY_CONTRACT", ctr.Id, "APPROVE", "Đúng HĐ đã ký"), Ok);
            await TenantScenario.Ok(t.Admin.Post("/api/v1/core/portal-users", new { userType = "AGENCY", partnerId = partner.Id, userName = $"agy.{code.ToLowerInvariant()}",
                email = $"agy.{code.ToLowerInvariant()}@example.test", fullName = $"Đại lý {code}", initialPassword = TenantScenario.Password,
                legalEntityIds = new[] { t.LegalEntityId } }), Created);
            return partner.Id;
        }
        var f1 = await AgencyAsync("F1", "0311111111", p1);
        var f2 = await AgencyAsync("F2", "0322222222", p2);

        // ------------------------------------------------------------------ ownership: only with crm.customer.reassign, reason, audited; protection holds
        var custNow = await TenantScenario.Ok(lead.Get($"/api/v1/crm/customers/{custA}"), Ok);
        var ownerBody = new { ownerUserId = (long?)sellerId, ownerAgencyPartnerId = (long?)f1, protectedUntil = (DateTime?)DateTime.UtcNow.AddDays(30),
            reason = (string?)"Khách do đại lý F1 giới thiệu, giao cho seller chăm sóc", rowVersion = Rv(custNow) };
        Assert.Equal("FORBIDDEN", (await seller.Post($"/api/v1/crm/customers/{custA}/owner", ownerBody)).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await lead.Post($"/api/v1/crm/customers/{custA}/owner", ownerBody with { reason = null })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await lead.Post($"/api/v1/crm/customers/{custA}/owner",
            ownerBody with { protectedUntil = DateTime.UtcNow.AddDays(-1) })).ErrorCode);
        var owned = await TenantScenario.Ok(lead.Post($"/api/v1/crm/customers/{custA}/owner", ownerBody), Ok);
        Assert.Equal((sellerId, f1), (owned.Data.GetProperty("ownerUserId").GetInt64(), owned.Data.GetProperty("ownerAgencyPartnerId").GetInt64()));
        Assert.Equal("CONCURRENCY_CONFLICT", (await lead.Post($"/api/v1/crm/customers/{custA}/owner", ownerBody)).ErrorCode);
        var custOwned = await TenantScenario.Ok(seller.Get($"/api/v1/crm/customers/{custA}"), Ok);
        Assert.Equal(f1, custOwned.Data.GetProperty("ownerAgencyPartnerId").GetInt64());

        // A protected customer is not taken by another sales person (hold or new opportunity) – the owner still can.
        Assert.Equal("CRM_CUSTOMER_PROTECTED", (await rival.Post("/api/v1/sal/holds", new { propertyId = p3, customerId = custA })).ErrorCode);
        Assert.Equal("CRM_CUSTOMER_PROTECTED", (await rival.Post("/api/v1/crm/opportunities", new { customerId = custA, projectId = project })).ErrorCode);
        await TenantScenario.Ok(seller.Post("/api/v1/crm/opportunities", new { customerId = custA, projectId = project }), Created);

        // ------------------------------------------------------------------ agency deals: each agency sees only its own, and no CRM at all
        var hF1 = await TenantScenario.Ok(seller.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA, salesChannel = "AGENCY", agencyPartnerId = f1 }),
            Created);
        var hF2 = await TenantScenario.Ok(rival.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB, salesChannel = "AGENCY", agencyPartnerId = f2 }),
            Created);
        Assert.Equal("AGY_NOT_ALLOCATED", (await rival.Post("/api/v1/sal/holds", new { propertyId = p3, customerId = custB, salesChannel = "AGENCY",
            agencyPartnerId = f2 })).ErrorCode);
        var a1 = await t.SignInAsync(Api, "agy.f1");
        var a2 = await t.SignInAsync(Api, "agy.f2");
        var f1Deals = (await TenantScenario.Ok(a1.Get("/api/v1/agency/me/transactions"), Ok)).Data;
        var f2Deals = (await TenantScenario.Ok(a2.Get("/api/v1/agency/me/transactions"), Ok)).Data;
        Assert.Equal(hF1.Data.GetProperty("transactionId").GetInt64(), Assert.Single(f1Deals.EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Equal(hF2.Data.GetProperty("transactionId").GetInt64(), Assert.Single(f2Deals.EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Equal("USER_TYPE_FORBIDDEN", (await a1.Get("/api/v1/crm/customers")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await a1.Get($"/api/v1/crm/customers/{custB}")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await a2.Get($"/api/v1/sal/transactions/{hF1.Data.GetProperty("transactionId").GetInt64()}")).ErrorCode);

        // The deal keeps its own seller and channel – ownership never rewrites history.
        var txF2 = await TenantScenario.Ok(rival.Get($"/api/v1/sal/transactions/{hF2.Data.GetProperty("transactionId").GetInt64()}"), Ok);
        Assert.Equal(("AGENCY", f2), (txF2.Data.GetProperty("salesChannel").GetString(), txF2.Data.GetProperty("agencyPartnerId").GetInt64()));

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var audit = await sys.QuerySingleAsync<(string BeforeJson, string AfterJson)>("""
            SELECT BeforeJson, AfterJson FROM core.AuditLog WHERE TenantId = @tenantId AND EntityName = 'crm.Customer' AND EntityId = @custA AND Action = 'REASSIGN_OWNER'
            """, new { tenantId, custA });
        var after = JsonDocument.Parse(audit.AfterJson).RootElement.EnumerateObject().ToDictionary(x => x.Name.ToLowerInvariant(), x => x.Value);
        var before = JsonDocument.Parse(audit.BeforeJson).RootElement.EnumerateObject().ToDictionary(x => x.Name.ToLowerInvariant(), x => x.Value);
        Assert.StartsWith("Khách do đại lý F1", after["reason"].GetString());
        Assert.Equal((f1, sellerId), (after["owneragencypartnerid"].GetInt64(), after["owneruserid"].GetInt64()));
        Assert.Equal(JsonValueKind.Null, before["owneragencypartnerid"].ValueKind);
    }

    [SkippableFact]
    public async Task Audit_A05_funnel_report_counts_leads_opportunities_holds_and_deposits()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(3);
        var (p1, p2, p3) = (units[0], units[1], units[2]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        var (seller, sellerId) = await SellerAsync(t, "seller", await RoleAsync(t, "SELLER_A05", SellerPermissions));
        var (boss, _) = await SellerAsync(t, "boss", await RoleAsync(t, "SALES_HEAD_A05", "prj.project.view", "sal.report.view"));

        // Leads: one converted (qualified first), one lost, one still new.
        async Task<ApiUser.Result> Lead(string name, string phone) =>
            await TenantScenario.Ok(seller.Post("/api/v1/crm/leads", new { projectId = project, fullName = name, phone, sourceChannel = "WEBSITE" }), Created);
        var l1 = await Lead("Khách Một", "0901000001");
        await Lead("Khách Hai", "0901000002");
        var l2 = (await TenantScenario.Ok(seller.Get("/api/v1/crm/leads?phone=0901000002"), Ok)).Data.GetProperty("items")[0].GetProperty("id").GetInt64();
        await Lead("Khách Ba", "0901000003");
        await TenantScenario.Ok(seller.Post("/api/v1/crm/activities", new { leadId = l1.Id, activityType = "CALL", subject = "Gọi lần đầu", done = true }), Created);
        var l1c = await TenantScenario.Ok(seller.Get($"/api/v1/crm/leads/{l1.Id}"), Ok);
        var l1q = await TenantScenario.Ok(seller.Post($"/api/v1/crm/leads/{l1.Id}/status", new { status = "QUALIFIED", rowVersion = Rv(l1c) }), Ok);
        var converted = await TenantScenario.Ok(seller.Post($"/api/v1/crm/leads/{l1.Id}/convert", new { customerId = custA, rowVersion = Rv(l1q) }), Ok);
        var opp = converted.Data.GetProperty("opportunityId").GetInt64();
        var l2r = await TenantScenario.Ok(seller.Get($"/api/v1/crm/leads/{l2}"), Ok);
        await TenantScenario.Ok(seller.Post($"/api/v1/crm/leads/{l2}/close-lost", new { lostReasonCode = "PRICE", rowVersion = Rv(l2r) }), Ok);
        await TenantScenario.Ok(seller.Post("/api/v1/crm/activities", new { opportunityId = opp, activityType = "SITE_VISIT", subject = "Xem nhà mẫu", done = true }),
            Created);

        // Deals: two holds, one deposited (value = accepted quotation total), one released.
        var h1 = await TenantScenario.Ok(seller.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA, opportunityId = opp }), Created);
        var tx1 = h1.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(seller.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = planId, customerId = custA, transactionId = tx1 }),
            Created);
        var qi = await TenantScenario.Ok(seller.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        await TenantScenario.Ok(seller.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(qi), acceptanceChannel = "IN_PERSON" }), Ok);
        await seller.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(seller.Post("/api/v1/sal/deposits", new { transactionId = tx1, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var h2 = await TenantScenario.Ok(seller.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }), Created);
        await TenantScenario.Ok(seller.Post($"/api/v1/sal/holds/{h2.Id}/release", new { rowVersion = Rv(h2), reason = "Khách đổi ý" }), Ok);

        Assert.Equal("FORBIDDEN", (await seller.Get("/api/v1/sal/reports/funnel")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await boss.Get($"/api/v1/sal/reports/funnel?from={BusinessToday.AddDays(1):yyyy-MM-dd}&to={Today}")).ErrorCode);
        var f = await TenantScenario.Ok(boss.Get($"/api/v1/sal/reports/funnel?projectId={project}&from={Today}&to={Today}"), Ok);
        var stages = f.Data.GetProperty("stages").EnumerateArray().ToDictionary(x => x.GetProperty("code").GetString()!, x => x.GetProperty("count").GetInt32());
        Assert.Equal(3, stages["LEAD"]);
        Assert.Equal(1, stages["QUALIFIED"]);
        Assert.Equal(1, stages["CONVERTED"]);
        Assert.Equal(1, stages["OPPORTUNITY"]);
        Assert.Equal(1, stages["SITE_VISIT"]);
        Assert.Equal(2, stages["HOLD"]);
        Assert.Equal(1, stages["DEPOSIT"]);
        Assert.Equal(0, stages["CONTRACT"]);
        var rates = f.Data.GetProperty("rates");
        Assert.Equal(33.33m, rates.GetProperty("leadToCustomerPct").GetDecimal());
        Assert.Equal(50m, rates.GetProperty("holdToDepositPct").GetDecimal());
        Assert.Equal(0m, rates.GetProperty("depositToContractPct").GetDecimal());
        Assert.Equal(JsonValueKind.Null, rates.GetProperty("opportunityWinPct").ValueKind);   // nothing closed yet: no rate, not 0
        Assert.Equal(1, f.Data.GetProperty("holdsReleasedOrExpired").GetInt32());
        Assert.Equal(4_178_000_000m, f.Data.GetProperty("depositedValue").GetDecimal());
        var me = Assert.Single(f.Data.GetProperty("bySalesPerson").EnumerateArray());
        Assert.Equal((sellerId, 2, 1), (me.GetProperty("salesUserId").GetInt64(), me.GetProperty("holds").GetInt32(), me.GetProperty("deposits").GetInt32()));
        // Another period: nothing.
        var empty = await TenantScenario.Ok(boss.Get($"/api/v1/sal/reports/funnel?projectId={project}&from=2020-01-01&to=2020-01-31"), Ok);
        Assert.All(empty.Data.GetProperty("stages").EnumerateArray(), x => Assert.Equal(0, x.GetProperty("count").GetInt32()));
    }
}
