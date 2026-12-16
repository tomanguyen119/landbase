using System.Net;
using System.Text.Json;
using Dapper;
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
/// Sprint 10 end-to-end (M09 slice 2): holds serialised by the database (one active transaction per property, two concurrent requests ⇒ one
/// winner), quota and extension limits from SAL_HOLD_POLICY, expiry by the Worker job; quotations priced by M06 (issued directly or after a
/// discount approval through workflow QUOTATION_DISCOUNT), acceptance superseding the others; a deposit within SAL_DEPOSIT_POLICY moving the
/// transaction and the property HOLD → BOOKED only when the sales gate is at DEPOSIT. The database guards (frozen amounts, no direct money) hold
/// below the application.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class SalesTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK, Conflict = HttpStatusCode.Conflict;
    private static DateOnly BusinessToday => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string Today => BusinessToday.ToString("yyyy-MM-dd");

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserWithRoleAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private static async Task ApproveRuleAsync(ApiUser maker, ApiUser approver, TenantScenario t, string ruleCode, object value)
    {
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode, scopeLegalEntityId = t.LegalEntityId, value,
            legalReference = "Quyết định nội bộ (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
    }

    private static async Task<ApiUser.Result> ActAsync(ApiUser approver, string documentType, long documentId, string action, string? comment = null)
    {
        var inbox = await TenantScenario.Ok(approver.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("documentType").GetString() == documentType && x.GetProperty("documentId").GetInt64() == documentId);
        return await approver.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action, comment });
    }

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static string Status(ApiUser.Result r) => r.Data.GetProperty("status").GetString()!;

    private ServiceProvider Worker()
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
        s.AddSingleton<ScheduledJobRunner>();
        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private sealed class DenyAll : IPermissionChecker
    {
        public bool Has(string permissionCode) => false;
        public void Ensure(string permissionCode) => throw new ForbiddenException();
    }

    private async Task<long> TenantIdAsync(string code)
    {
        await using var s = new SqlConnection(db.SystemConnectionString);
        await s.OpenAsync();
        await s.ExecuteAsync("EXEC sys.sp_set_session_context N'IsSystem', 1");
        return await s.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @code", new { code });
    }

    /// <summary>The gate itself is tested end-to-end in <see cref="SalesGatePriceListTests"/>; here the administrator sets the level directly.</summary>
    private Task SetGateAsync(long tenantId, long le, long subdivisionId, string level) =>
        db.AsTenantAdminAsync(tenantId, [le], c => c.ExecuteAsync("UPDATE prj.Subdivision SET SalesGateLevel = @level WHERE Id = @subdivisionId",
            new { level, subdivisionId }));

    [SkippableFact]
    public async Task Holds_quotations_and_deposits_follow_the_rules_and_the_database_serialises_the_property()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var tenantId = await TenantIdAsync(t.Code);

        var pmRole = await RoleAsync(t, "PM_SALES", "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view",
            "prop.property.manage", "prop.propertytype.manage", "prop.pricelist.view", "prop.pricelist.unreleased.view", "prop.pricelist.manage",
            "prop.property.release", "prop.salespolicy.view", "prop.salespolicy.manage", "prop.paymentplan.view", "prop.paymentplan.manage");
        var directorRole = await RoleAsync(t, "SALES_DIRECTOR", "prj.project.view", "prop.pricelist.view", "prop.pricelist.unreleased.view",
            "prop.pricelist.approve", "prop.salespolicy.view", "prop.salespolicy.approve", "prop.paymentplan.view", "prop.paymentplan.approve",
            "sal.transaction.view", "sal.quotation.view", "sal.quotation.approve", "sal.hold.release");
        var salesRole = await RoleAsync(t, "SALES", "prj.project.view", "prop.property.view", "crm.customer.view", "crm.customer.create",
            "crm.consent.view", "crm.consent.manage", "sal.transaction.view", "sal.transaction.hold", "sal.hold.extend", "sal.transaction.party.manage",
            "sal.quotation.view", "sal.quotation.create", "sal.quotation.accept", "sal.deposit.view", "sal.deposit.create");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_SAL", (string?)"SALES", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_CRM", "CRM", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_COL", "COLLECTION", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_TAX", "TAX", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_PROP", "PROPERTY", "BUSINESS_RULE", t.ApproverRoleId), ("PRICE", null, "PRICE_LIST", directorRole),
                     ("POLICY", null, "SALES_POLICY", directorRole), ("PLAN", null, "PAYMENT_PLAN_TEMPLATE", directorRole),
                     ("QDISC", "SALES_DIRECTOR", "QUOTATION_DISCOUNT", directorRole),
                 })
            await TenantScenario.Ok(admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var pm = await UserWithRoleAsync(t, "pm", pmRole);
        var director = await UserWithRoleAsync(t, "director", directorRole);
        var sales = await UserWithRoleAsync(t, "sales", salesRole);
        var sales2 = await UserWithRoleAsync(t, "sales2", salesRole);
        await director.StepUp(TenantScenario.NewPassword);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);

        // ------------------------------------------------------------------ inventory: project, three apartments, approved price, released
        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "SAL", projectName = "Dự án bán hàng",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var tower = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER" }), Created)).Id;
        var type = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var units = new List<long>();
        foreach (var no in new[] { "01", "02", "03" })
            units.Add((await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
                propertyCode = $"A-12{no}", floorNo = "12", unitNo = no, netAreaM2 = 75.5m }), Created)).Id);
        var (p1, p2, p3) = (units[0], units[1], units[2]);

        await ApproveRuleAsync(maker, approver, t, "TAX_VAT", new { ratePct = 10, landDeductionMethod = "PER_LINE_INPUT", invoiceTiming = "ON_COLLECTION" });
        await ApproveRuleAsync(maker, approver, t, "MAINTENANCE_FUND", new { pctOfPriceExVat = 2, collectedAtInstallment = "HANDOVER" });
        await ApproveRuleAsync(maker, approver, t, "PRICE_ROUNDING", new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" });
        await ApproveRuleAsync(maker, approver, t, "COL_PAYMENT_CAPS", new { firstPaymentMaxPct = 30, beforeHandoverMaxPct = 70,
            beforeCertificateMaxPct = 95, depositCountsInFirst = true, maintenanceFeeExcluded = true, basis = "PRICE_EX_VAT" });
        var pl = (await TenantScenario.Ok(pm.Post("/api/v1/prop/price-lists", new { projectId = project, priceListCode = "BG1",
            priceListName = "Bảng giá đợt 1" }), Created)).Id;
        var vid = (await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-lists/{pl}/versions", new { effectiveFrom = DateTime.UtcNow.AddMinutes(-1) }), Created)).Id;
        var priced = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", new
        {
            lines = units.Select(p => new { propertyId = p, unitPriceExVat = 50_000_000m, landValueDeductible = 500_000_000m }).ToArray(),
        }), Ok);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/submit", new { rowVersion = Rv(priced) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "PRICE_LIST", vid, "APPROVE"), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "HOLD");
        await TenantScenario.Ok(pm.Post("/api/v1/prop/properties/release", new { propertyIds = units, reason = "Mở bán đợt 1" }), Ok);

        // Payment plan (approved, within the caps).
        object Line(short seq, string name, string trigger, string basis, decimal? pct = null, int? days = null) =>
            new { seqNo = seq, lineName = name, triggerType = trigger, basisType = basis, pct, daysOffset = days };
        var plan = await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "STD",
            planName = "Tiêu chuẩn", planType = "STANDARD", effectiveFrom = Today, lines = new[]
            {
                Line(1, "Ký HĐMB", "ON_SIGNING", "PCT_OF_PRICE_EX_VAT", 30), Line(2, "Sau 60 ngày", "DAYS_AFTER_SIGNING", "PCT_OF_PRICE_EX_VAT", 40, 60),
                Line(3, "Bàn giao", "ON_HANDOVER", "REMAINDER"), Line(4, "Nhận sổ", "ON_CERTIFICATE", "PCT_OF_PRICE_EX_VAT", 5),
            } }), Created);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{plan.Id}/submit", new { rowVersion = Rv(plan) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "PAYMENT_PLAN_TEMPLATE", plan.Id, "APPROVE"), Ok);

        // Customers (consent rule requires CONTRACT for creating a customer and a transaction).
        await ApproveRuleAsync(maker, approver, t, "CRM_CONSENT_PURPOSES", new { policyVersion = "2026.1", purposes = new object[]
        {
            new { code = "CONTRACT", name = "Giao kết và thực hiện hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE", "LEAD_CONVERT", "TRANSACTION_CREATE" } },
        } });
        object Customer(string name, string idNo, string phone) => new
        {
            customerType = "INDIVIDUAL", fullName = name, dateOfBirth = "1985-03-04", nationalityCode = "VN",
            identities = new[] { new { idType = "CCCD", idNumber = idNo, issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
            contactPoints = new[] { new { channel = "PHONE", value = phone, isPrimary = true } },
            consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } },
        };
        var custA = (await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", Customer("Nguyễn Văn An", "079085000111", "0912000111")), Created)).Id;
        var custB = (await TenantScenario.Ok(sales2.Post("/api/v1/crm/customers", Customer("Trần Thị Bình", "079085000222", "0912000222")), Created)).Id;

        // ------------------------------------------------------------------ holds
        var holdP1 = new { propertyId = p1, customerId = custA, salesChannel = "DIRECT" };
        Assert.Equal("RULE_NOT_CONFIGURED", (await sales.Post("/api/v1/sal/holds", holdP1)).ErrorCode);   // no hold policy, no hold
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/sal/holds", holdP1 with { salesChannel = "AGENCY" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA, holdAmount = 50_000_000m })).ErrorCode);

        // Two sales people race for the same unit: the database lets exactly one win.
        var race = await Task.WhenAll(sales.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA }),
            sales2.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }));
        Assert.Single(race, r => r.Status == Created);
        var loser = Assert.Single(race, r => r.Status != Created);
        Assert.Equal((Conflict, "SAL_PROPERTY_NOT_AVAILABLE"), (loser.Status, loser.ErrorCode));
        var winnerIndex = Array.FindIndex(race, r => r.Status == Created);
        var winner = winnerIndex == 0 ? sales : sales2;
        var raceHold = race[winnerIndex];
        Assert.Equal("ACTIVE", Status(raceHold));
        Assert.StartsWith("GC", raceHold.Data.GetProperty("holdNo").GetString());
        Assert.Equal("HOLD", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p2}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString());

        // Release by someone else needs sal.hold.release; the owner releases with a reason; the unit is back on sale.
        var other = winnerIndex == 0 ? sales2 : sales;
        Assert.Equal("FORBIDDEN", (await other.Post($"/api/v1/sal/holds/{raceHold.Id}/release", new { rowVersion = Rv(raceHold), reason = "Khách đổi ý" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await winner.Post($"/api/v1/sal/holds/{raceHold.Id}/release", new { rowVersion = Rv(raceHold) })).ErrorCode);
        var released = await TenantScenario.Ok(winner.Post($"/api/v1/sal/holds/{raceHold.Id}/release", new { rowVersion = Rv(raceHold), reason = "Khách đổi ý" }), Ok);
        Assert.Equal("RELEASED", Status(released));
        Assert.Equal("AVAILABLE", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p2}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString());

        // Quota: two active holds per sales person.
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", holdP1), Created);
        var h3 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p3, customerId = custA }), Created);
        Assert.Equal("SAL_HOLD_LIMIT_EXCEEDED", (await sales.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA })).ErrorCode);
        Assert.Equal("SAL_PROPERTY_NOT_AVAILABLE", (await sales2.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custB })).ErrorCode);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/holds/{h3.Id}/release", new { rowVersion = Rv(h3), reason = "Giữ nhầm căn" }), Ok);

        // Extension: once (maxExtensions = 1).
        var ext = await TenantScenario.Ok(sales.Post($"/api/v1/sal/holds/{h1.Id}/extend", new { rowVersion = Rv(h1), reason = "Khách cần thêm thời gian" }), Ok);
        Assert.Equal(1, ext.Data.GetProperty("extendedCount").GetInt32());
        Assert.True(ext.Data.GetProperty("expiresAt").GetDateTime() > h1.Data.GetProperty("expiresAt").GetDateTime());
        Assert.Equal("SAL_HOLD_EXTENSION_NOT_ALLOWED", (await sales.Post($"/api/v1/sal/holds/{h1.Id}/extend",
            new { rowVersion = Rv(ext), reason = "Thêm lần nữa" })).ErrorCode);

        // Expiry by the Worker job: hold EXPIRED, transaction closed, unit back to AVAILABLE.
        var hB = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = p3, customerId = custB }), Created);
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE sal.Hold SET HeldAt = DATEADD(HOUR, -2, SYSUTCDATETIME()), ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE Id = @Id", new { hB.Id }));
        await using (var worker = Worker())
            Assert.Contains("expired=1", await worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync(HoldExpiryJob.JobId));
        Assert.Equal("EXPIRED", Status(await TenantScenario.Ok(sales2.Get($"/api/v1/sal/holds/{hB.Id}"), Ok)));
        var txB = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/transactions/{hB.Data.GetProperty("transactionId").GetInt64()}"), Ok);
        Assert.Equal("EXPIRED", Status(txB));
        Assert.False(txB.Data.GetProperty("isActive").GetBoolean());
        Assert.Equal("AVAILABLE", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p3}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString());

        // ------------------------------------------------------------------ quotations
        var txId = h1.Data.GetProperty("transactionId").GetInt64();
        var quoteInput = new { propertyId = p1, paymentPlanTemplateId = plan.Id, customerId = custA, transactionId = txId };
        var preview = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations/calculate", quoteInput), Ok);
        Assert.NotEmpty(preview.Data.GetProperty("warnings").EnumerateArray());   // validity and discount rules not configured yet
        Assert.Equal(4_178_000_000m, preview.Data.GetProperty("pricing").GetProperty("totalPrice").GetDecimal());
        Assert.Equal("RULE_NOT_CONFIGURED", (await sales.Post("/api/v1/sal/quotations", quoteInput)).ErrorCode);
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[]
        {
            new { maxPct = 2, approverRole = "NONE" }, new { maxPct = 8, approverRole = "SALES_DIRECTOR" },
        } });
        Assert.Equal("SAL_NOT_TRANSACTION_OWNER", (await sales2.Post("/api/v1/sal/quotations", quoteInput with { customerId = custB })).ErrorCode);

        var q1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", quoteInput), Created);
        Assert.Equal("DRAFT", Status(q1));
        Assert.StartsWith("BG", q1.Data.GetProperty("quotationNo").GetString());
        Assert.Equal(4_178_000_000m, q1.Data.GetProperty("totalPrice").GetDecimal());
        Assert.True(q1.Data.GetProperty("schedule").GetArrayLength() >= 4);
        var q1Issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q1.Id}/issue", new { rowVersion = Rv(q1) }), Ok);
        Assert.Equal("ISSUED", Status(q1Issued));   // no discount: tier NONE

        // An approved 5 % discount policy: the next quotation needs the director (tier ≤ 8 %).
        var policy = await TenantScenario.Ok(pm.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "OPEN",
            policyName = "Ưu đãi mở bán", policyType = "DISCOUNT", effectiveFrom = Today, priority = 10, stackable = true, condition = new { v = 1 },
            calculation = new { v = 1, effect = "PRICE_REDUCTION", type = "PCT_OF_BASE", @base = "LIST_PRICE_EX_VAT", pct = 5 } }), Created);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/sales-policies/{policy.Id}/submit", new { rowVersion = Rv(policy) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "SALES_POLICY", policy.Id, "APPROVE"), Ok);

        var q2 = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", quoteInput), Created);
        Assert.Equal(188_750_000m, q2.Data.GetProperty("discountTotal").GetDecimal());
        Assert.Equal(3_586_250_000m, q2.Data.GetProperty("netPriceExVat").GetDecimal());
        Assert.Single(q2.Data.GetProperty("policyLines").EnumerateArray());
        var q2Pending = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q2.Id}/issue", new { rowVersion = Rv(q2) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(q2Pending));
        Assert.Equal("SALES_DIRECTOR", q2Pending.Data.GetProperty("approverRole").GetString());
        Assert.Equal("INVALID_TRANSITION", (await sales.Post($"/api/v1/sal/quotations/{q2.Id}/accept",
            new { rowVersion = Rv(q2Pending), acceptanceChannel = "IN_PERSON" })).ErrorCode);
        await TenantScenario.Ok(ActAsync(director, "QUOTATION_DISCOUNT", q2.Id, "APPROVE", "Đồng ý chiết khấu"), Ok);
        var q2Issued = await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q2.Id}"), Ok);
        Assert.Equal("ISSUED", Status(q2Issued));
        Assert.NotEqual(JsonValueKind.Null, q2Issued.Data.GetProperty("approvedBy").ValueKind);

        // ------------------------------------------------------------------ deposit: needs an accepted quotation and the gate at DEPOSIT
        var depositBody = new { transactionId = txId, amount = 300_000_000m, dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"),
            signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") };
        Assert.Equal("STEP_UP_REQUIRED", (await sales.Post("/api/v1/sal/deposits", depositBody)).ErrorCode);   // critical, human only
        await sales.StepUp(TenantScenario.NewPassword);
        Assert.Equal("SAL_NO_ACCEPTED_QUOTATION", (await sales.Post("/api/v1/sal/deposits", depositBody)).ErrorCode);

        var accepted = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q2.Id}/accept",
            new { rowVersion = Rv(q2Issued), acceptanceChannel = "IN_PERSON" }), Ok);
        Assert.Equal("ACCEPTED", Status(accepted));
        Assert.Equal("SUPERSEDED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q1.Id}"), Ok)));
        Assert.Equal(q2.Id, (await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txId}"), Ok)).Data.GetProperty("acceptedQuotationId").GetInt64());

        Assert.Equal("RULE_NOT_CONFIGURED", (await sales.Post("/api/v1/sal/deposits", depositBody)).ErrorCode);
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        var tooMuch = await sales.Post("/api/v1/sal/deposits", depositBody with { amount = 400_000_000m });   // max 10 % × 3 586 250 000
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", tooMuch.ErrorCode);
        Assert.Equal("SAL_DEPOSIT_EXCEEDS_POLICY", (await sales.Post("/api/v1/sal/deposits",
            depositBody with { dueDate = BusinessToday.AddDays(10).ToString("yyyy-MM-dd") })).ErrorCode);
        Assert.Equal("SAL_SALES_GATE_CLOSED", (await sales.Post("/api/v1/sal/deposits", depositBody)).ErrorCode);   // gate only at HOLD
        Assert.Equal("HOLD", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txId}"), Ok)));   // nothing half-done

        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        var deposit = await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", depositBody), Created);
        Assert.Equal("PENDING_PAYMENT", Status(deposit));
        Assert.StartsWith("DC", deposit.Data.GetProperty("depositNo").GetString());
        Assert.Equal(0m, deposit.Data.GetProperty("paidAmount").GetDecimal());
        Assert.Equal("BOOKED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txId}"), Ok)));
        Assert.Equal("CONVERTED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/holds/{h1.Id}"), Ok)));
        Assert.Equal("BOOKED", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p1}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString());
        Assert.Equal("INVALID_TRANSITION", (await sales.Post("/api/v1/sal/deposits", depositBody)).ErrorCode);   // one deposit per hold
        var timeline = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txId}/timeline"), Ok);
        Assert.True(timeline.Data.GetArrayLength() >= 2);

        // ------------------------------------------------------------------ guards below the application
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync("EXEC sys.sp_set_session_context N'TenantId', @tenantId; EXEC sys.sp_set_session_context N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Quotation SET ScheduleJson = N'[]' WHERE Id = @Id", new { q2.Id }));
            Assert.Equal(51083, e.Number);   // amounts and schedule frozen once out of DRAFT
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Deposit SET PaidAmount = Amount WHERE Id = @Id", new { deposit.Id }));
            Assert.Equal(230, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM sal.Hold WHERE Id = @Id", new { h1.Id }));
            Assert.Equal(229, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Quotation SET Status = 'DRAFT' WHERE Id = @Id", new { q2.Id }));
            Assert.Equal(51084, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Deposit SET Status = 'PAID' WHERE Id = @Id", new { deposit.Id }));
            Assert.Equal(51086, e.Number);
        }
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE sal.Quotation SET ValidUntil = DATEADD(DAY, 30, ValidUntil) WHERE Id = @Id", new { q2.Id }));
            Assert.Equal(51083, e.Number);
            // A second active transaction on the same unit is impossible, whatever writes it.
            e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("""
                INSERT INTO sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                    SalesUserId, Status, IsActive, StatusChangedAt, CurrencyCode)
                SELECT TenantId, LegalEntityId, 'GDX', ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel, SalesUserId, 'HOLD', 1,
                    SYSUTCDATETIME(), 'VND' FROM sal.[Transaction] WHERE Id = @txId
                """, new { txId }));
            Assert.Contains(e.Number, new[] { 2601, 2627 });
            return 0;
        });

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync("EXEC sys.sp_set_session_context N'IsSystem', 1");
        var events = (await sys.QueryAsync<string>("SELECT EventType FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType IN " +
            "('Transaction.StatusChanged', 'Quotation.Accepted', 'Deposit.Created')", new { tenantId })).ToList();
        Assert.Equal(1, events.Count(e => e == "Quotation.Accepted"));
        Assert.Equal(1, events.Count(e => e == "Deposit.Created"));
        Assert.True(events.Count(e => e == "Transaction.StatusChanged") >= 6);
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.BusinessRuleEvaluation WHERE EntityType = 'sal.Deposit' AND EntityId = @Id", new { deposit.Id }));
    }
}
