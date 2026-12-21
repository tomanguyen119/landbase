using System.Net;
using System.Text.Json;
using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// Configurability scenarios T01–T10 of the product owner (docs/landcore-architecture-governance/tests/CUSTOMIZATION_TESTS.md): one test per
/// scenario, run against the real API and SQL Server. Where the product lacks a capability the test exercises the nearest capability that exists
/// and asserts the current behaviour precisely (the gap is reported in the document, never faked). Part of <see cref="SalesTests"/> so the shared
/// arrangers (tenant, roles, released and priced units, customers) are reused; every method name starts with CustomizationScenario_ so the set
/// runs with <c>--filter FullyQualifiedName~CustomizationScenario</c>.
/// </summary>
public sealed partial class SalesTests
{
    private const string BizModel = "/api/v1/core/business-model";

    private static string[] StringArray(JsonElement e) => e.EnumerateArray().Select(x => x.GetString()!).ToArray();

    private static async Task<long> MyIdAsync(ApiUser u) => (await TenantScenario.Ok(u.Get("/api/v1/auth/me"), Ok)).Data.GetProperty("userId").GetInt64();

    private static async Task<int> BizVersionAsync(ApiUser admin) =>
        (await TenantScenario.Ok(admin.Get(BizModel), Ok)).Data.GetProperty("versionNo").GetInt32();

    private static async Task<string[]> DisabledModulesAsync(ApiUser anyone) =>
        StringArray((await TenantScenario.Ok(anyone.Get($"{BizModel}/modules"), Ok)).Data.GetProperty("disabledModules"));

    private static async Task<JsonElement> InstanceOfAsync(ApiUser u, string documentType, long documentId) =>
        (await TenantScenario.Ok(u.Get($"/api/v1/wf/documents/{documentType}/{documentId}"), Ok)).Data;

    private static async Task<List<JsonElement>> InboxOfAsync(ApiUser u) =>
        (await TenantScenario.Ok(u.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray().ToList();

    private static bool HasTask(List<JsonElement> inbox, string documentType, long documentId) =>
        inbox.Any(x => x.GetProperty("documentType").GetString() == documentType && x.GetProperty("documentId").GetInt64() == documentId);

    private static object RoundingRule(string mode) => new { currency = "VND", decimals = 0, mode, level = "LINE" };

    private static async Task<long> RuleDraftAsync(ApiUser maker, long? scopeLegalEntityId, string mode, string effectiveFrom) =>
        (await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "PRICE_ROUNDING", scopeLegalEntityId,
            value = RoundingRule(mode), legalReference = "Quyết định nội bộ (test)", effectiveFrom }), Created)).Id;

    private static object HoldPolicy(int hours, int extensionHours = 12) => new { durationHours = hours, maxActivePerSale = 5, allowMoney = false,
        queueEnabled = false, extensionHours, maxExtensions = 2 };

    /// <summary>A user holding the role for every legal entity of the tenant (group level, scope "all").</summary>
    private async Task<(ApiUser User, long Id)> GroupUserAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId, scope = new { v = 1, all = true } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        await u.StepUp(TenantScenario.NewPassword);
        return (u, id);
    }

    private static double HeldHours(ApiUser.Result hold) =>
        (hold.Data.GetProperty("expiresAt").GetDateTime() - hold.Data.GetProperty("heldAt").GetDateTime()).TotalHours;

    // ================================================================================================================ T01 developer, full flow
    [SkippableFact]
    public async Task CustomizationScenario_T01_developer_runs_land_investment_legal_gate_release_hold_deposit_and_contract()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, project, tower, units, planId, custA, _) = await ArrangeAsync(1);
        var p1 = units[0];

        // ------------------------------------------------------------------ business profile DEVELOPER, every module kept on
        var applied = await TenantScenario.Ok(t.Admin.Post($"{BizModel}/apply-recommendation", new { enterpriseTypes = new[] { "DEVELOPER" },
            disableNotRecommended = false, reason = "Chủ đầu tư dùng đủ quy trình", expectedVersionNo = 0 }), Ok);
        Assert.Empty(StringArray(applied.Data.GetProperty("disabled")));
        Assert.Equal("DEVELOPER", applied.Data.GetProperty("config").GetProperty("primaryEnterpriseType").GetString());
        Assert.Empty(await DisabledModulesAsync(sales));

        // ------------------------------------------------------------------ land parcel of the project and an approved investment case
        var analystRole = await RoleAsync(t, "T01_ANALYST", "prj.project.view", "doc.document.view", "doc.document.upload", "land.parcel.view",
            "land.parcel.manage", "ivm.case.view", "ivm.case.manage");
        var boardRole = await RoleAsync(t, "T01_BOARD", "doc.document.view", "land.parcel.view", "ivm.case.view", "ivm.case.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "T01_IVM", workflowName = "Duyệt phương án đầu tư",
            documentType = "INVESTMENT_CASE", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Hội đồng đầu tư", approvalMode = "ANY", approverType = "ROLE", approverRoleId = boardRole } } }), Created);
        var analyst = await UserWithRoleAsync(t, "t01analyst", analystRole);
        var board = await UserWithRoleAsync(t, "t01board", boardRole);
        await board.StepUp(TenantScenario.NewPassword);
        var parcel = await TenantScenario.Ok(analyst.Post("/api/v1/land/parcels", new { parcelCode = "TD-T01", parcelName = "Khu đất dự án", projectId = project,
            province = "TP.HCM", areaM2 = 10_000m, landUsePurpose = "ODT", rowVersion = (string?)null }), Created);
        Assert.Equal(project, parcel.Data.GetProperty("projectId").GetInt64());
        var feasibility = (await TenantScenario.Ok(analyst.Upload("/api/v1/doc/documents", "bckt-t01.pdf", DocumentTests.Pdf("BCKT T01"),
            new Dictionary<string, string> { ["title"] = "BCKT T01", ["category"] = "LEGAL", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        var ivm = await TenantScenario.Ok(analyst.Post("/api/v1/ivm/cases", new { title = "Phương án đầu tư T01", projectId = project,
            totalInvestment = 2_000_000_000m, expectedRevenue = 2_400_000_000m, expectedProfit = 400_000_000m, feasibilityDocumentId = feasibility,
            parcelIds = new[] { parcel.Id } }), Created);
        ivm = await TenantScenario.Ok(analyst.Post($"/api/v1/ivm/cases/{ivm.Id}/submit", new { rowVersion = Rv(ivm) }), Ok);
        await TenantScenario.Ok(ActAsync(board, "INVESTMENT_CASE", ivm.Id, "APPROVE", "Thông qua"), Ok);
        var ivmDone = await TenantScenario.Ok(analyst.Get($"/api/v1/ivm/cases/{ivm.Id}"), Ok);
        Assert.Equal("APPROVED", Status(ivmDone));
        Assert.Equal(parcel.Id, ivmDone.Data.GetProperty("parcels")[0].GetProperty("parcelId").GetInt64());

        // ------------------------------------------------------------------ released unit (ArrangeAsync: approved price list, gate HOLD), hold
        Assert.Equal("AVAILABLE", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p1}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString());
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicy(24));
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = planId, customerId = custA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);

        // ------------------------------------------------------------------ legal gate: at HOLD a deposit is refused; at DEPOSIT it is taken
        // (the gate decision itself – documents, approval SALES_GATE – is tested end-to-end in AuditLegalTests / SalesGatePriceListTests)
        await sales.StepUp(TenantScenario.NewPassword);
        var depositBody = new { transactionId = tx, amount = 300_000_000m, dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"),
            signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") };
        Assert.Equal("SAL_SALES_GATE_CLOSED", (await sales.Post("/api/v1/sal/deposits", depositBody)).ErrorCode);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", depositBody), Created);
        Assert.Equal("BOOKED", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p1}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString());

        // the deposit is paid through two-person receipts ⇒ DEPOSITED
        var accountingRole = await RoleAsync(t, "T01_ACC", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm");
        var cashier = await UserWithRoleAsync(t, "t01cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "t01accountant", accountingRole);
        var receipt = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 300_000_000m, bankReference = "FT26T01" }), Created);
        await accountant.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{receipt.Id}/confirm"), Ok);
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));

        // ------------------------------------------------------------------ sale contract drafted from the deposited deal
        var legalRole = await RoleAsync(t, "T01_LEGAL", "prj.project.view", "doc.document.view", "doc.document.upload", "ctr.template.view",
            "ctr.template.manage", "ctr.contract.view");
        var legalHeadRole = await RoleAsync(t, "T01_LEGAL_HEAD", "prj.project.view", "ctr.template.view", "ctr.template.approve", "ctr.contract.view",
            "ctr.contract.approve");
        var clerkRole = await RoleAsync(t, "T01_CLERK", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.contract.view", "ctr.contract.create", "ctr.contract.check");
        foreach (var (code, wfType) in new[] { ("T01_TPL", "CONTRACT_TEMPLATE"), ("T01_HDMB", "SALE_CONTRACT") })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType,
                variant = "STANDARD", priority = 0,
                steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = legalHeadRole } } }), Created);
        var legal = await UserWithRoleAsync(t, "t01legal", legalRole);
        var legalHead = await UserWithRoleAsync(t, "t01legalhead", legalHeadRole);
        var clerk = await UserWithRoleAsync(t, "t01clerk", clerkRole);
        await legalHead.StepUp(TenantScenario.NewPassword);
        async Task<long> UploadAs(ApiUser u, string title, string category) =>
            (await TenantScenario.Ok(u.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
                new Dictionary<string, string> { ["title"] = title, ["category"] = category, ["confidentiality"] = "INTERNAL" }), Created)).Id;
        var tpl = await TenantScenario.Ok(legal.Post("/api/v1/ctr/templates", new { legalEntityId = t.LegalEntityId, templateCode = "HDMB-T01",
            templateName = "Hợp đồng mua bán căn hộ", contractKind = "SALE_APARTMENT", documentId = await UploadAs(legal, "Mau HDMB T01", "TEMPLATE"),
            effectiveFrom = Today }), Created);
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{tpl.Id}/submit", new { rowVersion = Rv(tpl) }), Ok);
        await TenantScenario.Ok(ActAsync(legalHead, "CONTRACT_TEMPLATE", tpl.Id, "APPROVE"), Ok);
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_OFFSET", new { offsetInto = "PRINCIPAL_IN_SEQUENCE" });
        var contract = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/contracts", new { transactionId = tx, templateId = tpl.Id,
            documentId = await UploadAs(clerk, "HDMB T01 v1", "CONTRACT"), signerUserId = await MyIdAsync(director),
            expectedSignDate = BusinessToday.AddDays(2).ToString("yyyy-MM-dd") }), Created);
        Assert.Equal("DRAFT", Status(contract));
        Assert.Equal("CONTRACT_DRAFTING", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)));
        Assert.Equal(300_000_000m, contract.Data.GetProperty("versions")[0].GetProperty("snapshot").GetProperty("depositsPaid").GetDecimal());

        // The legal gate is enforced again at the contract: still at DEPOSIT ⇒ the SALES_GATE_CONTRACT check fails and the contract stays a draft.
        Assert.Equal("CTR_CHECK_FAILED", (await clerk.Post($"/api/v1/ctr/contracts/{contract.Id}/checks/run",
            new { rowVersion = Rv(contract), submitForReview = true })).ErrorCode);
        var checks = (await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/contracts/{contract.Id}"), Ok)).Data.GetProperty("latestChecks").EnumerateArray()
            .ToDictionary(x => x.GetProperty("checkCode").GetString()!, x => x.GetProperty("result").GetString()!);
        Assert.Equal("FAIL", checks["SALES_GATE_CONTRACT"]);
        Assert.Equal("PASS", checks["PRICE_MATCH_QUOTATION"]);
    }

    // ================================================================================================================ T02 brokerage company
    [SkippableFact]
    public async Task CustomizationScenario_T02_brokerage_profile_turns_developer_modules_off_and_keeps_crm_sales_and_commission_working()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, pm, _, sales, _, maker, approver, project, tower, units, _, _, _) = await ArrangeAsync(1);
        var admin = t.Admin;

        // ------------------------------------------------------------------ BROKERAGE recommendation applied, modules not recommended turned off
        var applied = await TenantScenario.Ok(admin.Post($"{BizModel}/apply-recommendation", new { enterpriseTypes = new[] { "BROKERAGE" },
            disableNotRecommended = true, reason = "Công ty môi giới: chỉ CRM, sản phẩm, giao dịch, hoa hồng", expectedVersionNo = 0 }), Ok);
        var turnedOff = StringArray(applied.Data.GetProperty("disabled"));
        foreach (var developerOnly in new[] { "land", "investment", "construction", "procurement", "budget", "contract", "collection", "handover", "asset" })
            Assert.Contains(developerOnly, turnedOff);
        foreach (var kept in new[] { "crm", "marketing", "project", "property", "sales", "pricing", "admin", "workflow", "documents" })
            Assert.DoesNotContain(kept, turnedOff);
        // "legal" (Sales Gate) cannot be turned off while sales is on: sales depends on it (catalogue dependency) – a broker keeps it.
        Assert.DoesNotContain("legal", turnedOff);
        Assert.Equal("BIZCONFIG_MODULE_REQUIRED_BY", (await admin.Put($"{BizModel}/modules/legal", new { enabled = false,
            reason = "Môi giới không quản lý pháp lý dự án", expectedVersionNo = await BizVersionAsync(admin) })).ErrorCode);
        // agency & commission is not in the BROKERAGE recommendation: the broker turns it on itself.
        Assert.Contains("agency", turnedOff);
        await TenantScenario.Ok(admin.Put($"{BizModel}/modules/agency", new { enabled = true, reason = "Dùng hoa hồng cho cộng tác viên",
            expectedVersionNo = await BizVersionAsync(admin) }), Ok);
        var disabled = await DisabledModulesAsync(sales);
        Assert.Contains("land", disabled);
        Assert.Contains("contract", disabled);
        Assert.DoesNotContain("agency", disabled);
        Assert.DoesNotContain("crm", disabled);
        Assert.DoesNotContain("sales", disabled);

        // ------------------------------------------------------------------ CRM, products and transactions still work
        var customer = await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerType = "INDIVIDUAL", fullName = "Lê Văn Môi Giới", dateOfBirth = "1990-01-02", nationalityCode = "VN",
            identities = new[] { new { idType = "CCCD", idNumber = "079090000333", issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
            contactPoints = new[] { new { channel = "PHONE", value = "0912000333", isPrimary = true } },
            consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } },
        }), Created);
        await TenantScenario.Ok(sales.Get("/api/v1/prop/properties"), Ok);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicy(24));
        var hold = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[0], customerId = customer.Id }), Created);
        Assert.Equal("ACTIVE", Status(hold));

        // ------------------------------------------------------------------ agency partners and commission read side
        var agyRole = await RoleAsync(t, "T02_AGENCY", "prj.project.view", "agy.partner.view", "agy.partner.manage", "agy.contract.view",
            "agy.commission.view");
        var agy = await UserWithRoleAsync(t, "t02agency", agyRole);
        await TenantScenario.Ok(agy.Post("/api/v1/agy/partners", new { partnerCode = "CTV-01", partnerName = "Cộng tác viên môi giới 01",
            taxCode = "0312340001", contactPhone = "0909000222" }), Created);
        Assert.Equal(1, (await TenantScenario.Ok(agy.Get("/api/v1/agy/partners"), Ok)).Data.GetProperty("items").GetArrayLength());
        await TenantScenario.Ok(agy.Get("/api/v1/agy/commission/policies"), Ok);
        await TenantScenario.Ok(agy.Get("/api/v1/agy/commission/lines"), Ok);

        // ------------------------------------------------------------------ what a broker cannot do (evidence of the gaps)
        // 1. A unit must belong to a project (and subdivision) of the tenant: no consigned / listing stock without a project.
        var typeId = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{units[0]}"), Ok)).Data.GetProperty("propertyTypeId").GetInt64();
        var noProject = await pm.Post("/api/v1/prop/properties", new { subdivisionId = tower, propertyTypeId = typeId, propertyCode = "KY-GUI-01",
            unitNo = "01", netAreaM2 = 60m });
        Assert.Equal((HttpStatusCode.NotFound, "NOT_FOUND"), (noProject.Status, noProject.ErrorCode));
        // 2. The project carries only the tenant's own legal entity ("pháp nhân chủ đầu tư") – no field for a third-party owner / developer.
        var prj = (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{project}"), Ok)).Data;
        Assert.Equal(t.LegalEntityId, prj.GetProperty("legalEntityId").GetInt64());
        Assert.DoesNotContain(prj.EnumerateObject(), p => p.Name.Contains("developer", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("owner", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("investor", StringComparison.OrdinalIgnoreCase));
        // 3. The catalogue states the brokerage gaps honestly (brokerage service contract / receivable brokerage fee).
        var gaps = StringArray((await TenantScenario.Ok(admin.Get($"{BizModel}/recommendation?types=BROKERAGE"), Ok)).Data.GetProperty("gaps"));
        Assert.Contains(gaps, g => g.Contains("phí môi giới phải thu"));
        Assert.Contains(gaps, g => g.Contains("sản phẩm hiện phải thuộc một dự án"));
    }

    // ================================================================================================================ T03 distribution house
    [SkippableFact]
    public async Task CustomizationScenario_T03_distributor_sells_several_projects_but_a_project_cannot_carry_a_third_party_developer()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;

        // Nearest capability: each external developer modelled as one more legal entity of the tenant (one project per legal entity).
        var leB = (await TenantScenario.Ok(admin.Post("/api/v1/core/legal-entities", new { code = "CDT_B", legalName = "Dự án của chủ đầu tư B",
            entityType = "OTHER", isDeveloper = true }), Created)).Id;
        var pmRole = await RoleAsync(t, "T03_PM", "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view");
        var pmRes = await admin.Post("/api/v1/core/users", new { userName = "t03pm", email = "t03pm@example.test", fullName = "t03pm",
            initialPassword = TenantScenario.Password, legalEntityIds = new[] { t.LegalEntityId, leB }, defaultLegalEntityId = t.LegalEntityId });
        Assert.True(pmRes.Status == Created, pmRes.ToString());
        await TenantScenario.Ok(admin.Post($"/api/v1/core/users/{pmRes.Id}/role-assignments",
            new { roleId = pmRole, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId, leB } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var pm = await t.SignInAsync(Api, "t03pm");

        pm.LegalEntityHeader = t.LegalEntityId.ToString();
        var pA = await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "PP-A", projectName = "Dự án chủ đầu tư A",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79", developerName = "Công ty CĐT A" }), Created);
        pm.LegalEntityHeader = leB.ToString();
        var pB = await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "PP-B", projectName = "Dự án chủ đầu tư B",
            projectType = "LANDED_HOUSING", provinceCode = "01" }), Created);
        async Task<long[]> ProjectsIn(long? le)
        {
            pm.LegalEntityHeader = le?.ToString();
            var list = (await TenantScenario.Ok(pm.Get("/api/v1/prj/projects"), Ok)).Data;
            return (list.ValueKind == JsonValueKind.Array ? list : list.GetProperty("items")).EnumerateArray().Select(p => p.GetProperty("id").GetInt64()).ToArray();
        }
        // one user works both developers' projects; the list follows the legal-entity context (switcher), each project stays in its own entity
        Assert.Equal([pA.Id], await ProjectsIn(t.LegalEntityId));
        Assert.Equal([pB.Id], await ProjectsIn(leB));
        pm.LegalEntityHeader = null;

        // Evidence of the gap: the owner of a project is always the tenant's own legal entity; a developer name sent by the client is dropped.
        pm.LegalEntityHeader = t.LegalEntityId.ToString();
        var a = (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{pA.Id}"), Ok)).Data;
        pm.LegalEntityHeader = leB.ToString();
        var b = (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{pB.Id}"), Ok)).Data;
        Assert.Equal((t.LegalEntityId, leB), (a.GetProperty("legalEntityId").GetInt64(), b.GetProperty("legalEntityId").GetInt64()));
        Assert.DoesNotContain(a.EnumerateObject(), p => p.Name.Contains("developer", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Công ty CĐT A", a.GetRawText());
        var gaps = StringArray((await TenantScenario.Ok(admin.Get($"{BizModel}/recommendation?types=DISTRIBUTOR"), Ok)).Data.GetProperty("gaps"));
        Assert.Contains(gaps, g => g.Contains("PHẢI THU từ chủ đầu tư"));
        Assert.Contains(gaps, g => g.Contains("chiều nhận"));
    }

    // ================================================================================================================ T04 property management
    [SkippableFact]
    public async Task CustomizationScenario_T04_property_manager_has_asset_register_and_maintenance_tickets_but_no_lease()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, pm, _, _, _, maker, approver, project, _, units, _, custA, _) = await ArrangeAsync(1);
        var unit = units[0];
        await TenantScenario.Ok(t.Admin.Put($"{BizModel}/profile", new { enterpriseTypes = new[] { "ASSET_MANAGEMENT", "LEASING" },
            reason = "Quản lý vận hành và cho thuê", expectedVersionNo = 0 }), Ok);

        // ------------------------------------------------------------------ asset register (technical asset of the building)
        var keeperRole = await RoleAsync(t, "T04_KEEPER", "prj.project.view", "ast.asset.view", "ast.asset.manage");
        var keeper = await UserWithRoleAsync(t, "t04keeper", keeperRole);
        var asset = await TenantScenario.Ok(keeper.Post("/api/v1/ast/assets", new { assetCode = "TB-THANG-MAY-01", assetName = "Thang máy tháp 1",
            category = "THIET_BI", serialNo = "ELV-01", acquisitionDate = "2026-11-02", acquisitionCost = 1_200_000_000m, location = "Tháp 1" }), Created);
        asset = await TenantScenario.Ok(keeper.Post($"/api/v1/ast/assets/{asset.Id}/transfer", new { rowVersion = Rv(asset), location = "Tháp 1 – trục A",
            projectId = project, note = "Bàn giao vận hành" }), Ok);
        Assert.Equal(["REGISTER", "TRANSFER"], asset.Data.GetProperty("movements").EnumerateArray().Select(m => m.GetProperty("movementType").GetString()!).ToArray());

        // ------------------------------------------------------------------ maintenance request of a resident through customer service
        await ApproveRuleAsync(maker, approver, t, "CS_TICKET_SLA", new { byPriority = new Dictionary<string, object>
            { ["HIGH"] = new { firstResponseHours = 4, resolutionHours = 72 } } });
        var csRole = await RoleAsync(t, "T04_CS", "prj.project.view", "prop.property.view", "cs.ticket.view", "cs.ticket.create", "cs.ticket.manage");
        var agent = await UserWithRoleAsync(t, "t04cs", csRole);
        var agentId = await MyIdAsync(agent);
        var tk = await TenantScenario.Ok(agent.Post("/api/v1/cs/tickets", new { customerId = custA, propertyId = (long?)unit, category = "MAINTENANCE",
            priority = "HIGH", channel = "HOTLINE", subject = "Bảo trì điều hòa", description = "Điều hòa phòng khách không lạnh" }), Created);
        Assert.Equal(("NEW", project), (Status(tk), tk.Data.GetProperty("projectId").GetInt64()));
        Assert.NotEqual(JsonValueKind.Null, tk.Data.GetProperty("resolutionDueAt").ValueKind);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/assign", new { assignedUserId = agentId, rowVersion = Rv(tk) }), Ok);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/start", new { rowVersion = Rv(tk) }), Ok);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/resolve", new { rowVersion = Rv(tk), content = "Đã vệ sinh và nạp gas" }), Ok);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/close", new { rowVersion = Rv(tk), confirmationChannel = "HOTLINE",
            customerRating = 5 }), Ok);
        Assert.Equal("CLOSED", Status(tk));

        // ------------------------------------------------------------------ the gap: no lease contract, no rent invoicing, LEASED unreachable
        // The occupancy transition IN_USE → LEASED (PropertyStatusRules) requires cs.occupancy.update, which no module registers: nobody can set it.
        var permissionCodes = (await TenantScenario.Ok(t.Admin.Get("/api/v1/core/permissions"), Ok)).Data.EnumerateArray()
            .Select(p => p.GetProperty("permissionCode").GetString()!).ToList();
        Assert.DoesNotContain("cs.occupancy.update", permissionCodes);
        Assert.DoesNotContain(permissionCodes, c => c.Split('.').Any(part => part is "lease" or "leasing" or "rent" or "rental" or "tenancy"));
        Assert.Equal("NOT_IN_USE", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{unit}"), Ok)).Data.GetProperty("statuses")
            .GetProperty("occupancy").GetString());
        var gaps = StringArray((await TenantScenario.Ok(t.Admin.Get($"{BizModel}/recommendation?types=LEASING"), Ok)).Data.GetProperty("gaps"));
        Assert.Contains(gaps, g => g.Contains("Hợp đồng thuê (kỳ hạn"));
        Assert.Contains(gaps, g => g.Contains("LEASED"));
    }

    // ================================================================================================================ T05 group with subsidiaries
    [SkippableFact]
    public async Task CustomizationScenario_T05_each_legal_entity_of_a_group_uses_its_own_workflow_and_its_own_rule_version()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var le1 = t.LegalEntityId;
        var le2 = (await TenantScenario.Ok(admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty con 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        var le3 = (await TenantScenario.Ok(admin.Post("/api/v1/core/legal-entities", new { code = "LE3", legalName = "Công ty con 3 (theo tập đoàn)",
            entityType = "PROJECT_COMPANY" }), Created)).Id;

        async Task<ApiUser> SubsidiaryUserAsync(string name, long le, long roleId)
        {
            var id = await TenantScenario.CreateUser(admin, name, le);
            await TenantScenario.Ok(admin.Post($"/api/v1/core/users/{id}/role-assignments",
                new { roleId, scope = new { v = 1, legalEntityIds = new[] { le } } }), Created);
            await t.ApproveAllPendingAsync(t.Admin2);
            var u = await t.SignInAsync(Api, name);
            u.LegalEntityHeader = le.ToString();
            return u;
        }
        var maker2 = await SubsidiaryUserAsync("maker2", le2, t.MakerRoleId);
        var approver2 = await SubsidiaryUserAsync("approver2", le2, t.ApproverRoleId);
        await approver2.StepUp(TenantScenario.NewPassword);
        var approver2Id = await MyIdAsync(approver2);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);

        // ------------------------------------------------------------------ one definition per subsidiary for the same document type
        object Def(string code, long le, long userId, string stepName) => new { workflowCode = code, workflowName = code, documentType = "BUSINESS_RULE",
            variant = "ACCOUNTING", legalEntityId = le, priority = 0,
            steps = new[] { new { stepNo = 1, stepName, approvalMode = "ANY", approverType = "USER", approverUserId = userId } } };
        var defLe1 = (await TenantScenario.Ok(admin.Post("/api/v1/wf/definitions", Def("RULE_ACC_CTY1", le1, t.ApproverId, "Kế toán trưởng công ty 1")),
            Created)).Id;
        var defLe2 = (await TenantScenario.Ok(admin.Post("/api/v1/wf/definitions", Def("RULE_ACC_CTY2", le2, approver2Id, "Kế toán trưởng công ty 2")),
            Created)).Id;
        // a subsidiary's approver who holds the permission only for another legal entity cannot be named
        Assert.Equal("VALIDATION_ERROR", (await admin.Post("/api/v1/wf/definitions", Def("RULE_ACC_BAD", le2, t.ApproverId, "Sai pháp nhân"))).ErrorCode);
        var defTenant = (await TenantScenario.Ok(admin.Get("/api/v1/wf/definitions?documentType=BUSINESS_RULE"), Ok)).Data.EnumerateArray()
            .Single(d => d.GetProperty("workflowCode").GetString() == "RULE_ACC").GetProperty("id").GetInt64();

        var r1 = await RuleDraftAsync(maker, le1, "AWAY_FROM_ZERO", "2027-01-01");
        var r2 = await RuleDraftAsync(maker2, le2, "TO_EVEN", "2027-01-01");
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{r1}/submit"), Ok);
        await TenantScenario.Ok(maker2.Post($"/api/v1/core/rules/versions/{r2}/submit"), Ok);
        Assert.Equal(defLe1, (await InstanceOfAsync(maker, "BUSINESS_RULE", r1)).GetProperty("definitionId").GetInt64());
        Assert.Equal(defLe2, (await InstanceOfAsync(maker2, "BUSINESS_RULE", r2)).GetProperty("definitionId").GetInt64());
        var inbox1 = await InboxOfAsync(approver);
        var inbox2 = await InboxOfAsync(approver2);
        Assert.True(HasTask(inbox1, "BUSINESS_RULE", r1) && !HasTask(inbox1, "BUSINESS_RULE", r2));
        Assert.True(HasTask(inbox2, "BUSINESS_RULE", r2) && !HasTask(inbox2, "BUSINESS_RULE", r1));
        Assert.Equal("APPROVED", (await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{r1}/approve"), Ok)).Data.GetProperty("status").GetString());
        Assert.Equal("APPROVED", (await TenantScenario.Ok(approver2.Post($"/api/v1/core/rules/versions/{r2}/approve"), Ok)).Data.GetProperty("status").GetString());

        // ------------------------------------------------------------------ group-wide (tenant) version: the tenant definition RULE_ACC applies,
        // decided at group level (a subsidiary's approver, scoped to one legal entity, is not entitled: WF_NO_APPROVER without a group approver)
        var rGroupDenied = await RuleDraftAsync(maker, null, "DOWN", "2027-01-01");
        Assert.Equal("WF_NO_APPROVER", (await maker.Post($"/api/v1/core/rules/versions/{rGroupDenied}/submit")).ErrorCode);
        var (groupCfo, _) = await GroupUserAsync(t, "groupcfo", t.ApproverRoleId);
        Assert.Equal("DRAFT", (await TenantScenario.Ok(maker.Get($"/api/v1/core/rules/versions/{rGroupDenied}"), Ok)).Data.GetProperty("status").GetString());
        var rGroup = rGroupDenied;
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{rGroup}/submit"), Ok);
        Assert.Equal(defTenant, (await InstanceOfAsync(maker, "BUSINESS_RULE", rGroup)).GetProperty("definitionId").GetInt64());
        Assert.False(HasTask(await InboxOfAsync(approver), "BUSINESS_RULE", rGroup) || HasTask(await InboxOfAsync(approver2), "BUSINESS_RULE", rGroup));
        Assert.Equal("APPROVED", (await TenantScenario.Ok(groupCfo.Post($"/api/v1/core/rules/versions/{rGroup}/approve"), Ok)).Data
            .GetProperty("status").GetString());

        // ------------------------------------------------------------------ resolution: the subsidiary's version wins, others fall back to the group's
        async Task<(long VersionId, int Specificity, string Mode)> PreviewAsync(long le)
        {
            var p = (await TenantScenario.Ok(admin.Post("/api/v1/core/rules/evaluate-preview", new { ruleCode = "PRICE_ROUNDING", legalEntityId = le,
                businessDate = "2027-01-15" }), Ok)).Data;
            return (p.GetProperty("versionId").GetInt64(), p.GetProperty("specificity").GetInt32(),
                JsonDocument.Parse(p.GetProperty("valueJson").GetString()!).RootElement.GetProperty("mode").GetString()!);
        }
        Assert.Equal((r1, 1, "AWAY_FROM_ZERO"), await PreviewAsync(le1));
        Assert.Equal((r2, 1, "TO_EVEN"), await PreviewAsync(le2));
        Assert.Equal((rGroup, 0, "DOWN"), await PreviewAsync(le3));
    }

    // ================================================================================================================ T06 two tenants, two policies
    [SkippableFact]
    public async Task CustomizationScenario_T06_two_tenants_have_their_own_hold_and_discount_policies_and_never_see_each_other()
    {
        Skip.IfNot(db.Available, Skip_);
        var a = await ArrangeAsync(1);
        var b = await ArrangeAsync(1);

        async Task<(ApiUser.Result Hold, ApiUser.Result Quotation)> SellAsync(Arranged x, int holdHours, object tiers)
        {
            await ApproveRuleAsync(x.Maker, x.Approver, x.T, "SAL_HOLD_POLICY", HoldPolicy(holdHours));
            await ApproveRuleAsync(x.Maker, x.Approver, x.T, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
            await ApproveRuleAsync(x.Maker, x.Approver, x.T, "SAL_DISCOUNT_APPROVAL", new { tiers });
            await ApprovedPolicyAsync(x.Pm, x.Director, new { projectId = x.Project, policyCode = "OPEN5", policyName = "Ưu đãi mở bán 5%",
                policyType = "DISCOUNT", effectiveFrom = Today, priority = 10, stackable = true, condition = new { v = 1 },
                calculation = new { v = 1, effect = "PRICE_REDUCTION", type = "PCT_OF_BASE", @base = "LIST_PRICE_EX_VAT", pct = 5 } });
            var hold = await TenantScenario.Ok(x.Sales.Post("/api/v1/sal/holds", new { propertyId = x.Units[0], customerId = x.CustA }), Created);
            var q = await TenantScenario.Ok(x.Sales.Post("/api/v1/sal/quotations", new { propertyId = x.Units[0], paymentPlanTemplateId = x.PlanId,
                customerId = x.CustA, transactionId = hold.Data.GetProperty("transactionId").GetInt64() }), Created);
            return (hold, await TenantScenario.Ok(x.Sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok));
        }
        var (holdA, quoteA) = await SellAsync(a, 24, new object[] { new { maxPct = 2, approverRole = "NONE" }, new { maxPct = 8, approverRole = "SALES_DIRECTOR" } });
        var (holdB, quoteB) = await SellAsync(b, 48, new object[] { new { maxPct = 10, approverRole = "NONE" } });

        Assert.InRange(HeldHours(holdA), 23.99, 24.01);
        Assert.InRange(HeldHours(holdB), 47.99, 48.01);
        // same 5 % discount: tenant A needs its sales director, tenant B issues directly
        Assert.Equal(("PENDING_APPROVAL", "SALES_DIRECTOR"), (Status(quoteA), quoteA.Data.GetProperty("approverRole").GetString()));
        Assert.Equal("ISSUED", Status(quoteB));

        // ------------------------------------------------------------------ isolation: neither the deal nor the configuration crosses tenants
        Assert.Equal(HttpStatusCode.NotFound, (await a.Sales.Get($"/api/v1/sal/holds/{holdB.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Sales.Get($"/api/v1/sal/transactions/{holdB.Data.GetProperty("transactionId").GetInt64()}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Sales.Get($"/api/v1/sal/quotations/{quoteA.Id}")).Status);
        var rulesA = (await TenantScenario.Ok(a.T.Admin.Get("/api/v1/core/rules/versions?ruleCode=SAL_HOLD_POLICY"), Ok)).Data.EnumerateArray().ToList();
        Assert.Single(rulesA);
        Assert.Equal(a.T.LegalEntityId, rulesA[0].GetProperty("scopeLegalEntityId").GetInt64());
        Assert.Contains("\"durationHours\":24", rulesA[0].GetProperty("valueJson").GetString());
        // the rule evaluation log of tenant B's hold is invisible to tenant A (RLS): an empty list, not B's entries
        Assert.Equal(0, (await TenantScenario.Ok(a.T.Admin.Get($"/api/v1/core/rules/evaluations?entityType=sal.Hold&entityId={holdB.Id}"), Ok)).Data.GetArrayLength());
        Assert.Equal(1, (await TenantScenario.Ok(b.T.Admin.Get($"/api/v1/core/rules/evaluations?entityType=sal.Hold&entityId={holdB.Id}"), Ok)).Data.GetArrayLength());
    }

    // ================================================================================================================ T07 change while running
    [SkippableFact]
    public async Task CustomizationScenario_T07_a_new_workflow_version_leaves_running_approvals_on_the_old_version()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        // the CFO holds the approve permission through a role of their own (not RULE_APPROVER), for the whole group
        var cfoRole = await RoleAsync(t, "CFO_RULE", "core.rule.view", "core.rule.approve");
        var (cfo, cfoId) = await GroupUserAsync(t, "cfo7", cfoRole);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        List<JsonElement> RuleAcc(ApiUser.Result r) =>
            r.Data.EnumerateArray().Where(d => d.GetProperty("workflowCode").GetString() == "RULE_ACC").ToList();
        var v1 = RuleAcc(await TenantScenario.Ok(t.Admin.Get("/api/v1/wf/definitions?documentType=BUSINESS_RULE"), Ok)).Single().GetProperty("id").GetInt64();

        // A request running on version 1 (approver: role RULE_APPROVER)
        var running = await RuleDraftAsync(maker, t.LegalEntityId, "AWAY_FROM_ZERO", "2027-01-01");
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{running}/submit"), Ok);

        // Version 2 of the same chain: the approver changes to the CFO in person.
        var v2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC", workflowName = "Duyệt quy tắc kế toán (v2)",
            documentType = "BUSINESS_RULE", variant = "ACCOUNTING", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Giám đốc tài chính", approvalMode = "ANY", approverType = "USER", approverUserId = cfoId } } }),
            Created)).Id;
        var all = RuleAcc(await TenantScenario.Ok(t.Admin.Get("/api/v1/wf/definitions?documentType=BUSINESS_RULE&includeInactive=true"), Ok));
        Assert.Equal([(v2, 2, true), (v1, 1, false)], all.Select(d => (d.GetProperty("id").GetInt64(), d.GetProperty("versionNo").GetInt32(),
            d.GetProperty("isActive").GetBoolean())));

        // the running request stays on version 1 and its approver; a new request takes version 2
        Assert.Equal(v1, (await InstanceOfAsync(maker, "BUSINESS_RULE", running)).GetProperty("definitionId").GetInt64());
        Assert.True(HasTask(await InboxOfAsync(approver), "BUSINESS_RULE", running));
        Assert.False(HasTask(await InboxOfAsync(cfo), "BUSINESS_RULE", running));
        var fresh = await RuleDraftAsync(maker, t.LegalEntityId, "TO_EVEN", "2027-02-01");
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{fresh}/submit"), Ok);
        Assert.Equal(v2, (await InstanceOfAsync(maker, "BUSINESS_RULE", fresh)).GetProperty("definitionId").GetInt64());
        Assert.True(HasTask(await InboxOfAsync(cfo), "BUSINESS_RULE", fresh));
        Assert.False(HasTask(await InboxOfAsync(approver), "BUSINESS_RULE", fresh));

        // both complete, each on its own version (the retired version 1 still finishes what it started)
        Assert.Equal("APPROVED", (await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{running}/approve"), Ok)).Data.GetProperty("status").GetString());
        Assert.Equal("APPROVED", (await TenantScenario.Ok(cfo.Post($"/api/v1/core/rules/versions/{fresh}/approve"), Ok)).Data.GetProperty("status").GetString());
        Assert.Equal(("APPROVED", v1), ((await InstanceOfAsync(maker, "BUSINESS_RULE", running)).GetProperty("status").GetString(),
            (await InstanceOfAsync(maker, "BUSINESS_RULE", running)).GetProperty("definitionId").GetInt64()));
    }

    [SkippableFact]
    public async Task CustomizationScenario_T07_a_new_rule_version_changes_new_deals_and_leaves_captured_values_of_running_deals()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, sales, _, maker, approver, project, _, units, _, custA, custB) = await ArrangeAsync(3);
        var tomorrow = BusinessToday.AddDays(1).ToString("yyyy-MM-dd");

        // version 1: legal entity, 24 h
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicy(24));
        var v1 = (await TenantScenario.Ok(t.Admin.Get("/api/v1/core/rules/versions?ruleCode=SAL_HOLD_POLICY"), Ok)).Data.EnumerateArray().Single()
            .GetProperty("id").GetInt64();
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[0], customerId = custA }), Created);
        Assert.InRange(HeldHours(h1), 23.99, 24.01);
        var h1Expiry = h1.Data.GetProperty("expiresAt").GetDateTime();

        // version 2 of the same scope from tomorrow, 48 h: version 1 is closed today, today's deals keep version 1
        var v2 = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "SAL_HOLD_POLICY", scopeLegalEntityId = t.LegalEntityId,
            value = HoldPolicy(48), legalReference = "Quyết định nội bộ (test)", effectiveFrom = tomorrow }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v2.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v2.Id}/approve"), Ok);
        Assert.Equal(Today, (await TenantScenario.Ok(t.Admin.Get($"/api/v1/core/rules/versions/{v1}"), Ok)).Data.GetProperty("effectiveTo").GetString());
        async Task<long> ResolvedOn(string date) => (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/rules/evaluate-preview", new { ruleCode = "SAL_HOLD_POLICY",
            legalEntityId = t.LegalEntityId, projectId = project, businessDate = date }), Ok)).Data.GetProperty("versionId").GetInt64();
        Assert.Equal(v1, await ResolvedOn(Today));
        Assert.Equal(v2.Id, await ResolvedOn(tomorrow));
        var h2 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[1], customerId = custA }), Created);
        Assert.InRange(HeldHours(h2), 23.99, 24.01);

        // version 3 for this project, effective today, 72 h: more specific, new deals take it at once
        var v3 = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode = "SAL_HOLD_POLICY", scopeLegalEntityId = t.LegalEntityId,
            scopeProjectId = project, value = HoldPolicy(72, extensionHours: 6), legalReference = "Quyết định nội bộ (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v3.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v3.Id}/approve"), Ok);
        var h3 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[2], customerId = custB }), Created);
        Assert.InRange(HeldHours(h3), 71.99, 72.01);

        // the running holds keep the expiry captured when they were placed, and the evaluation log names the version used
        var h1Now = await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h1.Id}"), Ok);
        Assert.Equal(h1Expiry, h1Now.Data.GetProperty("expiresAt").GetDateTime());
        async Task<long[]> VersionsUsed(long holdId) => (await TenantScenario.Ok(t.Admin.Get($"/api/v1/core/rules/evaluations?entityType=sal.Hold&entityId={holdId}"),
            Ok)).Data.EnumerateArray().Select(e => e.GetProperty("versionId").GetInt64()).ToArray();
        Assert.Equal([v1], await VersionsUsed(h1.Id));
        Assert.Equal([v3.Id], await VersionsUsed(h3.Id));

        // Observed behaviour (recorded in the document): an extension of a running hold reads the rule in force at the extension, not the one
        // captured at placement – h1 is extended by version 3's 6 h, not version 1's 12 h.
        var ext = await TenantScenario.Ok(sales.Post($"/api/v1/sal/holds/{h1.Id}/extend", new { rowVersion = Rv(h1Now), reason = "Khách cần thêm thời gian" }), Ok);
        Assert.Equal(h1Expiry.AddHours(6), ext.Data.GetProperty("expiresAt").GetDateTime());
        Assert.Equal([v3.Id, v1], await VersionsUsed(h1.Id));
    }

    // ================================================================================================================ T08 form change, history kept
    [SkippableFact]
    public async Task CustomizationScenario_T08_changing_or_deactivating_a_custom_field_keeps_stored_values_and_their_audit()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, _, _, _, _, _, _, _, units, _, _, _) = await ArrangeAsync(1);
        var unit = units[0];
        const string defs = "/api/v1/core/custom-fields/definitions";
        var values = $"/api/v1/core/custom-fields/values/PROPERTY/{unit}";
        JsonElement? FieldOf(ApiUser.Result r, string code) =>
            r.Data.GetProperty("fields").EnumerateArray().Where(f => f.GetProperty("code").GetString() == code).Cast<JsonElement?>().FirstOrDefault();

        var f = await TenantScenario.Ok(t.Admin.Post(defs, new { entityType = "PROPERTY", processingPurpose = "Mô tả sản phẩm", fieldCode = "MAU_SON",
            label = "Màu sơn", dataType = "TEXT", maxLength = 100 }), Created);
        var huong = await TenantScenario.Ok(t.Admin.Post(defs, new { entityType = "PROPERTY", processingPurpose = "Mô tả sản phẩm", fieldCode = "HUONG_CUA",
            label = "Hướng cửa", dataType = "SELECT", options = new[] { new { code = "DONG", label = "Đông" }, new { code = "TAY", label = "Tây" } } }), Created);
        await TenantScenario.Ok(pm.Put(values, new { values = new { MAU_SON = "Trắng ngà", HUONG_CUA = "DONG" } }), Ok);

        // 1. the form changes: new label, option "Đông" retired – the stored value and its display stay
        f = await TenantScenario.Ok(t.Admin.Put($"{defs}/{f.Id}", new { label = "Màu sơn ngoại thất", dataType = "TEXT", maxLength = 100, rowVersion = Rv(f) }), Ok);
        await TenantScenario.Ok(t.Admin.Put($"{defs}/{huong.Id}", new { label = "Hướng cửa", dataType = "SELECT",
            options = new object[] { new { code = "DONG", label = "Đông", isActive = false }, new { code = "TAY", label = "Tây" } }, rowVersion = Rv(huong) }), Ok);
        var read = await TenantScenario.Ok(pm.Get(values), Ok);
        Assert.Equal(("Màu sơn ngoại thất", "Trắng ngà"), (FieldOf(read, "MAU_SON")!.Value.GetProperty("label").GetString(),
            FieldOf(read, "MAU_SON")!.Value.GetProperty("value").GetString()));
        Assert.Equal(("DONG", "Đông"), (FieldOf(read, "HUONG_CUA")!.Value.GetProperty("value").GetString(),
            FieldOf(read, "HUONG_CUA")!.Value.GetProperty("displayValue").GetString()));

        // 2. the field is deactivated: hidden from the record form (precise current behaviour), the stored row is NOT deleted
        f = await TenantScenario.Ok(t.Admin.Put($"{defs}/{f.Id}", new { label = "Màu sơn ngoại thất", dataType = "TEXT", maxLength = 100, isActive = false,
            rowVersion = Rv(f) }), Ok);
        Assert.Null(FieldOf(await TenantScenario.Ok(pm.Get(values), Ok), "MAU_SON"));
        Assert.Equal("VALIDATION_ERROR", (await pm.Put(values, new { values = new { MAU_SON = "Xanh" } })).ErrorCode);   // no write to a retired field
        Assert.Equal(1, (await TenantScenario.Ok(t.Admin.Get($"{defs}/{f.Id}"), Ok)).Data.GetProperty("valueCount").GetInt32());
        var stored = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<string>(
            "SELECT ValueText FROM core.CustomFieldValue WHERE FieldId = @Id AND EntityId = @unit", new { f.Id, unit }));
        Assert.Equal("Trắng ngà", stored);
        Assert.Contains((await TenantScenario.Ok(t.Admin.Get($"{defs}?entityType=PROPERTY&includeInactive=true"), Ok)).Data.EnumerateArray(),
            d => d.GetProperty("fieldCode").GetString() == "MAU_SON" && !d.GetProperty("isActive").GetBoolean());

        // 3. history intact: the value change on the unit and every definition change are in the audit log with before / after
        var audit = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c => (await c.QueryAsync<(string Action, string EntityName, string? Before, string? After)>("""
            SELECT Action, EntityName, BeforeJson, AfterJson FROM core.AuditLog
            WHERE (EntityName = 'prop.Property' AND EntityId = @unit AND Action = 'CUSTOM_FIELDS_UPDATE')
               OR (EntityName = 'core.CustomFieldDefinition' AND EntityId = @Id)
            ORDER BY Id;
            """, new { unit, f.Id })).ToList());
        // a string property as its text, any other value as raw JSON (null, true, …); a missing property or document as null
        static string? Prop(string? json, string name)
        {
            if (json is null || !JsonDocument.Parse(json).RootElement.TryGetProperty(name, out var v)) return null;
            return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
        }
        Assert.Contains(audit, x => x.Action == "CUSTOM_FIELDS_UPDATE" && Prop(x.After, "cf.MAU_SON") == "Trắng ngà" && Prop(x.Before, "cf.MAU_SON") == "null");
        Assert.Equal(["CREATE", "UPDATE", "UPDATE"], audit.Where(x => x.EntityName == "core.CustomFieldDefinition").Select(x => x.Action));
        var defUpdates = audit.Where(x => x.Action == "UPDATE").ToList();
        Assert.Equal(("Màu sơn", "Màu sơn ngoại thất"), (Prop(defUpdates[0].Before, "label"), Prop(defUpdates[0].After, "label")));
        Assert.Equal(("true", "false"), (Prop(defUpdates[1].Before, "isActive"), Prop(defUpdates[1].After, "isActive")));

        // 4. reactivated: the old value is back unchanged
        await TenantScenario.Ok(t.Admin.Put($"{defs}/{f.Id}", new { label = "Màu sơn ngoại thất", dataType = "TEXT", maxLength = 100, isActive = true,
            rowVersion = Rv(f) }), Ok);
        Assert.Equal("Trắng ngà", FieldOf(await TenantScenario.Ok(pm.Get(values), Ok), "MAU_SON")!.Value.GetProperty("value").GetString());
    }

    // ================================================================================================================ T09 extra approval step
    [SkippableFact]
    public async Task CustomizationScenario_T09_an_added_approval_step_applies_to_new_requests_only()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        // the CFO holds the approve permission through a role of their own (not RULE_APPROVER), for the whole group
        var cfoRole = await RoleAsync(t, "CFO_RULE", "core.rule.view", "core.rule.approve");
        var (cfo, cfoId) = await GroupUserAsync(t, "cfo9", cfoRole);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);

        var old = await RuleDraftAsync(maker, t.LegalEntityId, "AWAY_FROM_ZERO", "2027-01-01");
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{old}/submit"), Ok);

        var v2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_ACC", workflowName = "Duyệt quy tắc kế toán – 2 cấp",
            documentType = "BUSINESS_RULE", variant = "ACCOUNTING", priority = 0, steps = new object[]
            {
                new { stepNo = 1, stepName = "Kế toán trưởng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId },
                new { stepNo = 2, stepName = "Giám đốc tài chính (bước mới)", approvalMode = "ANY", approverType = "USER", approverUserId = cfoId },
            } }), Created)).Id;
        var neu = await RuleDraftAsync(maker, t.LegalEntityId, "TO_EVEN", "2027-02-01");
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{neu}/submit"), Ok);
        Assert.Equal(v2, (await InstanceOfAsync(maker, "BUSINESS_RULE", neu)).GetProperty("definitionId").GetInt64());

        // the old request: one approval completes it
        Assert.Equal("APPROVED", (await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{old}/approve"), Ok)).Data.GetProperty("status").GetString());
        // the new request: step 1 leaves it pending, step 2 (new) is needed – and the step-1 approver cannot take it (four eyes)
        Assert.Equal("PENDING_APPROVAL", (await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{neu}/approve"), Ok)).Data.GetProperty("status").GetString());
        Assert.False(HasTask(await InboxOfAsync(approver), "BUSINESS_RULE", neu));
        var step2 = (await InboxOfAsync(cfo)).Single(x => x.GetProperty("documentType").GetString() == "BUSINESS_RULE" && x.GetProperty("documentId").GetInt64() == neu);
        Assert.Equal(2, step2.GetProperty("stepNo").GetInt32());
        Assert.Equal("APPROVED", (await TenantScenario.Ok(cfo.Post($"/api/v1/core/rules/versions/{neu}/approve"), Ok)).Data.GetProperty("status").GetString());

        var oldInst = await InstanceOfAsync(maker, "BUSINESS_RULE", old);
        var newInst = await InstanceOfAsync(maker, "BUSINESS_RULE", neu);
        Assert.Equal(["SUBMIT", "APPROVE", "COMPLETE"], oldInst.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString()));
        Assert.Equal(["SUBMIT", "APPROVE", "APPROVE", "COMPLETE"], newInst.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString()));
        Assert.Equal(1, oldInst.GetProperty("tasks").GetArrayLength());
        Assert.Equal(2, newInst.GetProperty("tasks").GetArrayLength());
    }

    // ================================================================================================================ T10 module off with data
    [SkippableFact]
    public async Task CustomizationScenario_T10_turning_off_a_module_with_transactions_keeps_data_and_in_flight_deals_but_blocks_new_documents()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, sales, _, maker, approver, _, _, units, _, custA, _) = await ArrangeAsync(2);
        var admin = t.Admin;
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicy(24));
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[0], customerId = custA }), Created);
        var tx1 = h1.Data.GetProperty("transactionId").GetInt64();
        Task<int> CountAsync(string table) => db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {table}"));
        var (holds, deals) = (await CountAsync("sal.Hold"), await CountAsync("sal.[Transaction]"));

        // sales is required by agency, contract, collection (and handover through contract): those go first, then sales itself
        Assert.Equal("BIZCONFIG_MODULE_REQUIRED_BY", (await admin.Put($"{BizModel}/modules/sales", new { enabled = false, reason = "Ngừng bán hàng",
            expectedVersionNo = 0 })).ErrorCode);
        foreach (var key in new[] { "handover", "agency", "contract", "collection", "sales" })
            await TenantScenario.Ok(admin.Put($"{BizModel}/modules/{key}", new { enabled = false, reason = "Ngừng bán hàng trực tiếp",
                expectedVersionNo = await BizVersionAsync(admin) }), Ok);
        Assert.Contains("sales", await DisabledModulesAsync(sales));   // the web menu hides it (InternalShell.test.tsx, ADR-112)

        // data is not deleted and stays readable through the API
        Assert.Equal((holds, deals), (await CountAsync("sal.Hold"), await CountAsync("sal.[Transaction]")));
        Assert.Equal("ACTIVE", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h1.Id}"), Ok)));
        Assert.Equal("HOLD", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx1}"), Ok)));
        await TenantScenario.Ok(sales.Get("/api/v1/sal/holds"), Ok);

        // LD-031 (BQ-264): the server refuses NEW documents of the disabled module – 409 MODULE_DISABLED, nothing written
        var h2 = await sales.Post("/api/v1/sal/holds", new { propertyId = units[1], customerId = custA });
        Assert.Equal((HttpStatusCode.Conflict, "MODULE_DISABLED"), (h2.Status, h2.ErrorCode));
        var dep = await sales.Post("/api/v1/sal/deposits", new { transactionId = tx1, amount = 100_000_000m });
        Assert.Equal((HttpStatusCode.Conflict, "MODULE_DISABLED"), (dep.Status, dep.ErrorCode));
        Assert.Equal((holds, deals), (await CountAsync("sal.Hold"), await CountAsync("sal.[Transaction]")));

        // ... but the in-flight deal can still be finished: the hold is released (the way a HOLD deal is cancelled, ADR-018)
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/holds/{h1.Id}/release", new { rowVersion = Rv(h1), reason = "Khách không mua nữa" }), Ok);
        Assert.Equal("RELEASED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h1.Id}"), Ok)));
        Assert.Equal("RELEASED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx1}"), Ok)));

        // turned back on: nothing was lost, new documents are accepted again, the history shows each change with its reason
        await TenantScenario.Ok(admin.Put($"{BizModel}/modules/sales", new { enabled = true, reason = "Mở bán lại", expectedVersionNo = await BizVersionAsync(admin) }), Ok);
        Assert.DoesNotContain("sales", await DisabledModulesAsync(sales));
        Assert.Equal("RELEASED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h1.Id}"), Ok)));
        var h3 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[1], customerId = custA }), Created);
        Assert.Equal("ACTIVE", Status(h3));
        Assert.Equal((holds + 1, deals + 1), (await CountAsync("sal.Hold"), await CountAsync("sal.[Transaction]")));
        var history = await TenantScenario.Ok(admin.Get($"{BizModel}/history?pageSize=20"), Ok);
        Assert.Equal(6, history.Data.GetProperty("total").GetInt32());
        Assert.All(history.Data.GetProperty("items").EnumerateArray(), i => Assert.False(string.IsNullOrWhiteSpace(i.GetProperty("reason").GetString())));
    }

    // ================================================================================================================ T10b one module off, others on
    [SkippableFact]
    public async Task CustomizationScenario_T10b_turning_off_one_module_blocks_only_its_own_new_documents()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, sales, _, maker, approver, _, _, units, _, custA, _) = await ArrangeAsync(1);
        var admin = t.Admin;
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", HoldPolicy(24));
        foreach (var key in new[] { "marketing", "asset" })
            await TenantScenario.Ok(admin.Put($"{BizModel}/modules/{key}", new { enabled = false, reason = "Không dùng phân hệ này",
                expectedVersionNo = await BizVersionAsync(admin) }), Ok);

        // the disabled modules refuse new documents (before any permission or validation check: nothing is written)
        var campaign = await sales.Post("/api/v1/mkt/campaigns", new { campaignCode = "FB-OFF", campaignName = "Chiến dịch khi tắt", channel = "FACEBOOK",
            startDate = "2026-12-01", plannedBudget = 1_000_000m });
        Assert.Equal((HttpStatusCode.Conflict, "MODULE_DISABLED"), (campaign.Status, campaign.ErrorCode));
        var asset = await sales.Post("/api/v1/ast/assets", new { assetCode = "TS-OFF", assetName = "Máy tính", category = "MAY_MOC",
            acquisitionDate = "2026-11-02", acquisitionCost = 1m });
        Assert.Equal((HttpStatusCode.Conflict, "MODULE_DISABLED"), (asset.Status, asset.ErrorCode));

        // every other module keeps working: CRM (which marketing depends on) and sales create as before
        await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerType = "INDIVIDUAL", fullName = "Phạm Văn Khác", dateOfBirth = "1991-03-04", nationalityCode = "VN",
            identities = new[] { new { idType = "CCCD", idNumber = "079091000444", issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
            contactPoints = new[] { new { channel = "PHONE", value = "0912000444", isPrimary = true } },
            consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } },
        }), Created);
        Assert.Equal("ACTIVE", Status(await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = units[0], customerId = custA }), Created)));

        // marketing back on: the request reaches the normal checks again (this user has no marketing permission) – asset stays blocked
        await TenantScenario.Ok(admin.Put($"{BizModel}/modules/marketing", new { enabled = true, reason = "Dùng lại marketing",
            expectedVersionNo = await BizVersionAsync(admin) }), Ok);
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/mkt/campaigns", new { campaignCode = "FB-ON", campaignName = "Chiến dịch khi bật",
            channel = "FACEBOOK", startDate = "2026-12-01", plannedBudget = 1_000_000m })).ErrorCode);
        Assert.Equal("MODULE_DISABLED", (await sales.Post("/api/v1/ast/assets", new { assetCode = "TS-OFF", assetName = "Máy tính", category = "MAY_MOC",
            acquisitionDate = "2026-11-02", acquisitionCost = 1m })).ErrorCode);
    }
}
