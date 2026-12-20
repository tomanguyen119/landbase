using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 17 end-to-end (M10 slice 1, ADR-024): a partner activated four-eyes; a distribution contract with the commission terms of the signed
/// contract (recorded, not computed) approved through workflow AGENCY_CONTRACT by someone other than its author; units allocated (exclusive
/// blocks other contracts); an AGENCY hold only for an allocated unit of an active contract, within the contract's hold limit.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Agency_partners_contracts_and_allocations_gate_agency_holds()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(3);
        var (p1, p2, p3) = (units[0], units[1], units[2]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });

        var adminRole = await RoleAsync(t, "AGENCY_ADMIN", "prj.project.view", "prop.property.view", "doc.document.view", "doc.document.upload",
            "agy.partner.view", "agy.partner.manage", "agy.partner.activate", "agy.contract.view", "agy.contract.manage", "agy.allocation.manage");
        var headRole = await RoleAsync(t, "AGENCY_HEAD", "prj.project.view", "agy.partner.view", "agy.partner.activate", "agy.contract.view",
            "agy.contract.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "AGYCTR", workflowName = "AGYCTR", documentType = "AGENCY_CONTRACT",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        var adm = await UserWithRoleAsync(t, "agyadmin", adminRole);
        var head = await UserWithRoleAsync(t, "agyhead", headRole);
        await adm.StepUp(TenantScenario.NewPassword);
        await head.StepUp(TenantScenario.NewPassword);

        // ------------------------------------------------------------------ partner: registered, never self-activated
        var partner = await TenantScenario.Ok(adm.Post("/api/v1/agy/partners", new { partnerCode = "F1-001", partnerName = "Công ty CP Phân phối F1",
            taxCode = "0312345678", contactPhone = "0909000111" }), Created);
        Assert.Equal("VALIDATION_ERROR", (await adm.Post("/api/v1/agy/partners", new { partnerCode = "F1-X", partnerName = "X", taxCode = "123" })).ErrorCode);
        Assert.Equal("AGY_PARTNER_EXISTS", (await adm.Post("/api/v1/agy/partners", new { partnerCode = "F1-002", partnerName = "Trùng MST",
            taxCode = "0312345678" })).ErrorCode);
        Assert.Equal("SOD_VIOLATION", (await adm.Post($"/api/v1/agy/partners/{partner.Id}/activate", new { rowVersion = Rv(partner) })).ErrorCode);
        partner = await TenantScenario.Ok(head.Post($"/api/v1/agy/partners/{partner.Id}/activate", new { rowVersion = Rv(partner) }), Ok);
        Assert.Equal("ACTIVE", Status(partner));
        Assert.Equal("AGY_PARTNER_LOCKED", (await adm.Put($"/api/v1/agy/partners/{partner.Id}", new { partnerName = "Tên khác", taxCode = "0312345678",
            rowVersion = Rv(partner) })).ErrorCode);

        var agencyHold = new { propertyId = p1, customerId = custA, salesChannel = "AGENCY", agencyPartnerId = (long?)partner.Id };
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/sal/holds", agencyHold with { agencyPartnerId = (long?)null })).ErrorCode);
        Assert.Equal("AGY_NO_ACTIVE_CONTRACT", (await sales.Post("/api/v1/sal/holds", agencyHold)).ErrorCode);

        // ------------------------------------------------------------------ contract: terms of the signed contract, approved by someone else
        var terms = new { basis = "NET_EX_VAT", ratePct = 2.5m, paymentCondition = "Khách thanh toán đủ 30% giá trị HĐMB", contractClause = "Điều 5" };
        var ctrBody = new { partnerId = partner.Id, projectId = project, validFrom = Today, validTo = BusinessToday.AddYears(1).ToString("yyyy-MM-dd"),
            commissionTerms = (object?)terms, maxActiveHolds = (short?)1, signedDocumentId = (long?)null, rowVersion = (string?)null };
        Assert.Equal("VALIDATION_ERROR", (await adm.Post("/api/v1/agy/contracts", ctrBody with { commissionTerms = null })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await adm.Post("/api/v1/agy/contracts", ctrBody with { commissionTerms = new { basis = "NET_EX_VAT",
            paymentCondition = "x" } })).ErrorCode);   // neither a rate nor a fixed amount
        var ctr = await TenantScenario.Ok(adm.Post("/api/v1/agy/contracts", ctrBody), Created);
        Assert.StartsWith("HDPP", ctr.Data.GetProperty("contractNo").GetString());
        Assert.Equal("AGY_CONTRACT_EXISTS", (await adm.Post("/api/v1/agy/contracts", ctrBody)).ErrorCode);
        Assert.Equal("AGY_SIGNED_FILE_REQUIRED", (await adm.Post($"/api/v1/agy/contracts/{ctr.Id}/submit", new { rowVersion = Rv(ctr) })).ErrorCode);
        var doc = (await TenantScenario.Ok(adm.Upload("/api/v1/doc/documents", "hdpp.pdf", DocumentTests.Pdf("HDPP F1"),
            new Dictionary<string, string> { ["title"] = "HĐPP F1", ["category"] = "CONTRACT", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        ctr = await TenantScenario.Ok(adm.Put($"/api/v1/agy/contracts/{ctr.Id}", ctrBody with { signedDocumentId = doc, rowVersion = Rv(ctr) }), Ok);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr.Id}/allocations", new { propertyId = p1, isExclusive = true }), Ok);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr.Id}/submit", new { rowVersion = Rv(ctr) }), Ok);
        Assert.Equal("AGY_NO_ACTIVE_CONTRACT", (await sales.Post("/api/v1/sal/holds", agencyHold)).ErrorCode);   // pending is not active
        await TenantScenario.Ok(ActAsync(head, "AGENCY_CONTRACT", ctr.Id, "APPROVE", "Đúng HĐ đã ký"), Ok);
        ctr = await TenantScenario.Ok(adm.Get($"/api/v1/agy/contracts/{ctr.Id}"), Ok);
        Assert.Equal("ACTIVE", Status(ctr));
        Assert.Contains("\"ratePct\":2.5", ctr.Data.GetProperty("commissionTermsJson").GetString());

        // ------------------------------------------------------------------ exclusive allocation keeps a second agency off the unit
        var p2nd = await TenantScenario.Ok(adm.Post("/api/v1/agy/partners", new { partnerCode = "F1-003", partnerName = "Đại lý thứ hai",
            taxCode = "0398765432" }), Created);
        var ctr2 = await TenantScenario.Ok(adm.Post("/api/v1/agy/contracts", ctrBody with { partnerId = p2nd.Id, maxActiveHolds = null }), Created);
        Assert.Equal("AGY_ALLOCATION_EXCLUSIVE", (await adm.Post($"/api/v1/agy/contracts/{ctr2.Id}/allocations", new { propertyId = p1 })).ErrorCode);
        Assert.Equal("AGY_ALLOCATION_EXCLUSIVE", (await adm.Post($"/api/v1/agy/contracts/{ctr2.Id}/allocations", new { subdivisionId = tower })).ErrorCode);
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr2.Id}/allocations", new { propertyId = p2 }), Ok);

        // ------------------------------------------------------------------ holds through the agency
        Assert.Equal("AGY_NOT_ALLOCATED", (await sales.Post("/api/v1/sal/holds", agencyHold with { propertyId = p2 })).ErrorCode);
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", agencyHold), Created);
        var tx1 = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{h1.Data.GetProperty("transactionId").GetInt64()}"), Ok);
        Assert.Equal(("AGENCY", partner.Id), (tx1.Data.GetProperty("salesChannel").GetString(), tx1.Data.GetProperty("agencyPartnerId").GetInt64()));
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/contracts/{ctr.Id}/allocations", new { propertyId = p3 }), Ok);
        Assert.Equal("SAL_AGENCY_HOLD_LIMIT_EXCEEDED", (await sales.Post("/api/v1/sal/holds", agencyHold with { propertyId = p3, customerId = custB })).ErrorCode);
        var allocP3 = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/contracts/{ctr.Id}"), Ok)).Data.GetProperty("allocations").EnumerateArray()
            .Single(x => x.GetProperty("propertyId").GetInt64() == p3).GetProperty("id").GetInt64();
        await TenantScenario.Ok(adm.Post($"/api/v1/agy/allocations/{allocP3}/revoke", new { reason = "Rút căn về bán trực tiếp" }), Ok);
        await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p3, customerId = custB, salesChannel = "DIRECT" }), Created);

        // ------------------------------------------------------------------ agency portal (ADR-044): own contracts, allocated units, own deals
        var agencyUser = new { userType = "AGENCY", partnerId = partner.Id, userName = "daily.f1", email = "daily.f1@example.test", fullName = "Đại lý F1",
            initialPassword = TenantScenario.Password, legalEntityIds = new[] { t.LegalEntityId } };
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/core/portal-users", agencyUser with { partnerId = p2nd.Id })).ErrorCode);   // draft partner
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/portal-users", agencyUser), Created);
        var f1 = await t.SignInAsync(Api, "daily.f1");
        var myContracts = (await TenantScenario.Ok(f1.Get("/api/v1/agency/me/contracts"), Ok)).Data;
        var only = Assert.Single(myContracts.EnumerateArray());   // not the second agency's contract
        Assert.Equal((ctr.Id, true), (only.GetProperty("id").GetInt64(), only.GetProperty("inForce").GetBoolean()));
        var myUnits = (await TenantScenario.Ok(f1.Get("/api/v1/agency/me/units"), Ok)).Data;
        var unit = Assert.Single(myUnits.EnumerateArray());   // p3 was revoked
        Assert.Equal((p1, true, false), (unit.GetProperty("propertyId").GetInt64(), unit.GetProperty("isExclusive").GetBoolean(),
            unit.GetProperty("available").GetBoolean()));   // held already
        var myDeals = (await TenantScenario.Ok(f1.Get("/api/v1/agency/me/transactions"), Ok)).Data;
        Assert.Equal(tx1.Id, Assert.Single(myDeals.EnumerateArray()).GetProperty("id").GetInt64());
        Assert.False(string.IsNullOrEmpty(myDeals[0].GetProperty("customerName").GetString()));
        Assert.Equal("USER_TYPE_FORBIDDEN", (await f1.Get("/api/v1/customer/me/transactions")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await f1.Get("/api/v1/agy/partners")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await sales.Get("/api/v1/agency/me/units")).ErrorCode);

        // a suspended partner sells nothing
        partner = await TenantScenario.Ok(head.Post($"/api/v1/agy/partners/{partner.Id}/suspend", new { rowVersion = Rv(partner),
            reason = "Vi phạm quy chế bán hàng" }), Ok);
        Assert.Equal("AGY_PARTNER_NOT_ACTIVE", (await sales.Post("/api/v1/sal/holds", agencyHold with { propertyId = p2 })).ErrorCode);
        Assert.Empty((await TenantScenario.Ok(f1.Get("/api/v1/agency/me/units"), Ok)).Data.EnumerateArray());   // nothing to sell while suspended

        // ------------------------------------------------------------------ Sprint 18 (ADR-025): the dashboard counts what happened, per permission
        var viewerRole = await RoleAsync(t, "DASHBOARD_INV", "rpt.dashboard.view", "prop.property.view", "prj.project.view");
        var viewer = await UserWithRoleAsync(t, "dashinv", viewerRole);
        var dash = await TenantScenario.Ok(viewer.Get($"/api/v1/rpt/dashboard?projectId={project}"), Ok);
        var kpis = dash.Data.GetProperty("kpis").EnumerateArray().ToDictionary(x => x.GetProperty("code").GetString()!, x => x.GetProperty("value").GetDecimal());
        Assert.Equal((3m, 2m, 1m, 0m), (kpis["INV_UNITS_TOTAL"], kpis["INV_UNITS_IN_PROCESS"], kpis["INV_UNITS_AVAILABLE"], kpis["INV_UNITS_SOLD"]));
        Assert.DoesNotContain("SAL_HOLDS_CREATED", kpis.Keys);   // no sal.transaction.view: hidden, not zero
        Assert.True(dash.Data.GetProperty("hiddenCount").GetInt32() > 0);
        var execRole = await RoleAsync(t, "DASHBOARD_ALL", "rpt.dashboard.view", "prop.property.view", "prj.project.view", "sal.transaction.view",
            "ctr.contract.view", "crm.lead.view", "pay.receipt.view", "col.schedule.view", "hdo.plan.view", "hdo.defect.view");
        var exec = await UserWithRoleAsync(t, "dashall", execRole);
        var full = await TenantScenario.Ok(exec.Get($"/api/v1/rpt/dashboard?projectId={project}"), Ok);
        var all = full.Data.GetProperty("kpis").EnumerateArray().ToDictionary(x => x.GetProperty("code").GetString()!, x => x.GetProperty("value"));
        Assert.Equal(2m, all["SAL_HOLDS_CREATED"].GetDecimal());
        // Sprint 45 (ADR-052): cash-flow outlook shows inflow (col.schedule.view) and hides outflow without pur.request.view
        var cf = await TenantScenario.Ok(exec.Get($"/api/v1/rpt/cash-flow?projectId={project}&months=24"), Ok);
        Assert.True(cf.Data.GetProperty("inflowVisible").GetBoolean());
        Assert.False(cf.Data.GetProperty("outflowVisible").GetBoolean());
        Assert.All(cf.Data.GetProperty("months").EnumerateArray(), m => Assert.Equal(System.Text.Json.JsonValueKind.Null, m.GetProperty("committedOutflow").ValueKind));
        Assert.Equal("FORBIDDEN", (await sales.Get("/api/v1/rpt/cash-flow")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await sales.Get("/api/v1/rpt/dashboard")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await viewer.Get("/api/v1/rpt/dashboard?from=2026-12-10&to=2026-12-01")).ErrorCode);

        // ------------------------------------------------------------------ guards below the application
        await using var rt = new SqlConnection(db.RuntimeConnectionString);
        await rt.OpenAsync();
        await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId, le = t.LegalEntityId.ToString() });
        async Task Throws(int number, string sql, object? p = null) =>
            Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p))).Number);
        await Throws(51121, "UPDATE agy.AgencyContract SET CommissionTermsJson = N'{}' WHERE Id = @Id", new { ctr.Id });
        await Throws(51121, "UPDATE agy.AgencyContract SET Status = 'DRAFT' WHERE Id = @Id", new { ctr.Id });
        await Throws(51120, "UPDATE agy.AgencyPartner SET TaxCode = '0300000000' WHERE Id = @Id", new { partner.Id });
        await Throws(51122, "UPDATE agy.DistributionAllocation SET Status = 'ACTIVE' WHERE Id = @allocP3", new { allocP3 });
        await Throws(229, "DELETE FROM agy.AgencyPartner WHERE Id = @Id", new { partner.Id });
        await Throws(230, "UPDATE agy.AgencyContract SET PartnerId = PartnerId WHERE Id = @Id", new { ctr.Id });
    }
}
