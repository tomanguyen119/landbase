using System.Net;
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
public sealed partial class SalesTests(SqlFixture db)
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
        s.AddLandBaseWorkflowWithdrawal();   // as the Worker host registers it (expired pending holds, LD-001)
        s.AddCollectionJobs();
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
        await s.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return await s.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @code", new { code });
    }

    /// <summary>The gate itself is tested end-to-end in <see cref="SalesGatePriceListTests"/>; here the administrator sets the level directly.</summary>
    private Task SetGateAsync(long tenantId, long le, long subdivisionId, string level) =>
        db.AsTenantAdminAsync(tenantId, [le], c => c.ExecuteAsync("UPDATE prj.Subdivision SET SalesGateLevel = @level WHERE Id = @subdivisionId",
            new { level, subdivisionId }));

    private sealed record Arranged(TenantScenario T, long TenantId, ApiUser Pm, ApiUser Director, ApiUser Sales, ApiUser Sales2, ApiUser Maker,
        ApiUser Approver, long Project, long Tower, List<long> Units, long PlanId, long CustA, long CustB);

    /// <summary>Tenant, roles, workflow definitions, released and priced units, an approved payment plan and two customers.
    /// <paramref name="unitPricesPerM2"/>: price ex VAT per m² of each unit (75.5 m²), default 50 000 000.</summary>
    private async Task<Arranged> ArrangeAsync(int unitCount, decimal[]? unitPricesPerM2 = null)
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var tenantId = await TenantIdAsync(t.Code);

        var pmRole = await RoleAsync(t, "PM_SALES", "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view",
            "prop.property.manage", "prop.propertytype.manage", "prop.pricelist.view", "prop.pricelist.unreleased.view", "prop.pricelist.manage",
            "prop.property.release", "prop.salespolicy.view", "prop.salespolicy.manage", "prop.paymentplan.view", "prop.paymentplan.manage");
        var directorRole = await RoleAsync(t, "SALES_DIRECTOR", "prj.project.view", "prop.pricelist.view", "prop.pricelist.unreleased.view",
            "prop.pricelist.approve", "prop.salespolicy.view", "prop.salespolicy.approve", "prop.paymentplan.view", "prop.paymentplan.approve",
            "sal.transaction.view", "sal.quotation.view", "sal.quotation.approve", "sal.hold.release", "sal.cancellation.view",
            "sal.cancellation.approve", "sal.swap.view", "sal.swap.approve");
        var salesRole = await RoleAsync(t, "SALES", "prj.project.view", "prop.property.view", "crm.customer.view", "crm.customer.create",
            "crm.consent.view", "crm.consent.manage", "sal.transaction.view", "sal.transaction.hold", "sal.hold.extend", "sal.transaction.party.manage",
            "sal.quotation.view", "sal.quotation.create", "sal.quotation.accept", "sal.deposit.view", "sal.deposit.create",
            "sal.cancellation.view", "sal.cancellation.create", "sal.swap.view", "sal.swap.create", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_SAL", (string?)"SALES", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_CRM", "CRM", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_COL", "COLLECTION", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_TAX", "TAX", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_PROP", "PROPERTY", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_HDO", "HANDOVER", "BUSINESS_RULE", t.ApproverRoleId), ("PRICE", null, "PRICE_LIST", directorRole),
                     ("POLICY", null, "SALES_POLICY", directorRole), ("PLAN", null, "PAYMENT_PLAN_TEMPLATE", directorRole),
                     ("QDISC", "SALES_DIRECTOR", "QUOTATION_DISCOUNT", directorRole), ("TXCANCEL", null, "TRANSACTION_CANCEL", directorRole),
                     ("SWAP", "STANDARD", "UNIT_SWAP", directorRole), ("SWAP_LOW", "LOWER_PRICE", "UNIT_SWAP", directorRole),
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
        foreach (var no in Enumerable.Range(1, unitCount).Select(i => i.ToString("00")))
            units.Add((await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
                propertyCode = $"A-12{no}", floorNo = "12", unitNo = no, netAreaM2 = 75.5m }), Created)).Id);

        await ApproveRuleAsync(maker, approver, t, "TAX_VAT", new { ratePct = 10, landDeductionMethod = "PER_LINE_INPUT", invoiceTiming = "ON_COLLECTION" });
        await ApproveRuleAsync(maker, approver, t, "MAINTENANCE_FUND", new { pctOfPriceExVat = 2, collectedAtInstallment = "HANDOVER" });
        await ApproveRuleAsync(maker, approver, t, "PRICE_ROUNDING", new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" });
        await ApproveRuleAsync(maker, approver, t, "COL_PAYMENT_CAPS", new { firstPaymentMaxPct = 30, beforeHandoverMaxPct = 70,
            beforeCertificateMaxPct = 95, depositCountsInFirst = true, maintenanceFeeExcluded = true, basis = "PRICE_EX_VAT" });
        var pl = (await TenantScenario.Ok(pm.Post("/api/v1/prop/price-lists", new { projectId = project, priceListCode = "BG1",
            priceListName = "Bảng giá đợt 1" }), Created)).Id;
        var vid = (await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-lists/{pl}/versions", new { effectiveFrom = TenantScenario.RecentInstantToday() }), Created)).Id;
        var priced = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", new
        {
            lines = units.Select((p, i) => new { propertyId = p, unitPriceExVat = unitPricesPerM2?[i] ?? 50_000_000m,
                landValueDeductible = 500_000_000m }).ToArray(),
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
        return new Arranged(t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, plan.Id, custA, custB);
    }

    [SkippableFact]
    public async Task Holds_quotations_and_deposits_follow_the_rules_and_the_database_serialises_the_property()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, project, tower, units, planId, custA, custB) = await ArrangeAsync(3);
        var (p1, p2, p3) = (units[0], units[1], units[2]);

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
        var quoteInput = new { propertyId = p1, paymentPlanTemplateId = planId, customerId = custA, transactionId = txId };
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
        // Evidence: which rule versions were applied when the quotation was issued (admin rule view); a sales user may not read the rule log.
        var evals = await TenantScenario.Ok(t.Admin.Get($"/api/v1/core/rules/evaluations?entityType=sal.Quotation&entityId={q1.Id}"), Ok);
        Assert.Contains(evals.Data.EnumerateArray(), e => e.GetProperty("ruleCode").GetString()!.Length > 0 && e.GetProperty("entityId").GetInt64() == q1.Id);
        Assert.Equal("FORBIDDEN", (await sales.Get($"/api/v1/core/rules/evaluations?entityType=sal.Quotation&entityId={q1.Id}")).ErrorCode);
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

        // co-ownership before the contract: one buyer (the deal's customer), shares of owners sum to 100; the previous set is kept as history
        var txNow = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{txId}"), Ok);
        object Party(long c, string role, decimal? pct) => new { customerId = c, partyRole = role, ownershipPct = pct };
        Assert.Equal("SAL_PARTY_SHARE_INVALID", (await sales.Put($"/api/v1/sal/transactions/{txId}/parties", new { rowVersion = Rv(txNow),
            parties = new[] { Party(custA, "BUYER", 60m), Party(custB, "CO_BUYER", 30m) } })).ErrorCode);
        Assert.Equal("SAL_PARTY_SHARE_INVALID", (await sales.Put($"/api/v1/sal/transactions/{txId}/parties", new { rowVersion = Rv(txNow),
            parties = new[] { Party(custB, "BUYER", 100m) } })).ErrorCode);
        var withCo = await TenantScenario.Ok(sales.Put($"/api/v1/sal/transactions/{txId}/parties", new { rowVersion = Rv(txNow),
            parties = new[] { Party(custA, "BUYER", 60m), Party(custB, "CO_BUYER", 40m), Party(custB, "GUARANTOR", null) } }), Ok);
        var current = withCo.Data.GetProperty("parties").EnumerateArray().Where(x => x.GetProperty("validTo").ValueKind == JsonValueKind.Null).ToList();
        Assert.Equal(3, current.Count);
        Assert.Equal(100m, current.Where(x => x.GetProperty("ownershipPct").ValueKind != JsonValueKind.Null).Sum(x => x.GetProperty("ownershipPct").GetDecimal()));
        Assert.Contains(withCo.Data.GetProperty("parties").EnumerateArray(), x => x.GetProperty("validTo").ValueKind != JsonValueKind.Null);
        Assert.Equal("CONCURRENCY_CONFLICT", (await sales.Put($"/api/v1/sal/transactions/{txId}/parties", new { rowVersion = Rv(txNow),
            parties = new[] { Party(custA, "BUYER", 100m) } })).ErrorCode);

        // ------------------------------------------------------------------ guards below the application
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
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
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var events = (await sys.QueryAsync<string>("SELECT EventType FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType IN " +
            "('Transaction.StatusChanged', 'Quotation.Accepted', 'Deposit.Created')", new { tenantId })).ToList();
        Assert.Equal(1, events.Count(e => e == "Quotation.Accepted"));
        Assert.Equal(1, events.Count(e => e == "Deposit.Created"));
        Assert.True(events.Count(e => e == "Transaction.StatusChanged") >= 6);
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.BusinessRuleEvaluation WHERE EntityType = 'sal.Deposit' AND EntityId = @Id", new { deposit.Id }));
    }

    [SkippableFact]
    public async Task Cancellation_and_unit_swap_go_through_approval_and_close_the_old_deal()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, sales2, maker, approver, _, tower, units, planId, custA, custB) = await ArrangeAsync(4);
        var (p1, p2, p3, p4) = (units[0], units[1], units[2], units[3]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        string SalesStatusOf(ApiUser.Result r) => r.Data.GetProperty("statuses").GetProperty("sales").GetString()!;
        async Task<string> PropertyStatus(long p) => SalesStatusOf(await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p}"), Ok));
        async Task<ApiUser.Result> AcceptedQuotation(ApiUser who, long propertyId, long customerId, long transactionId)
        {
            var q = await TenantScenario.Ok(who.Post("/api/v1/sal/quotations", new { propertyId, paymentPlanTemplateId = planId, customerId, transactionId }), Created);
            var issued = await TenantScenario.Ok(who.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
            return await TenantScenario.Ok(who.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        }

        // ------------------------------------------------------------------ a booked deal on P1
        var h1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx1 = h1.Data.GetProperty("transactionId").GetInt64();
        Assert.Equal("INVALID_TRANSITION", (await sales.Post("/api/v1/sal/cancellations",
            new { transactionId = tx1, cancelType = "CUSTOMER_REQUEST", reason = "Khách đổi ý" })).ErrorCode);   // a hold is released, not cancelled
        await AcceptedQuotation(sales, p1, custA, tx1);
        await sales.StepUp(TenantScenario.NewPassword);
        var deposit = await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", new { transactionId = tx1, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);

        // ------------------------------------------------------------------ cancellation: draft, discard, again, approve
        var cancelBody = new { transactionId = tx1, cancelType = "CUSTOMER_REQUEST", reason = "Khách không thu xếp được tài chính" };
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/sal/cancellations", cancelBody with { cancelType = "WHATEVER" })).ErrorCode);
        var c1 = await TenantScenario.Ok(sales.Post("/api/v1/sal/cancellations", cancelBody), Created);
        Assert.Equal("DRAFT", Status(c1));
        Assert.StartsWith("HG", c1.Data.GetProperty("cancellationNo").GetString());
        Assert.Equal(0m, c1.Data.GetProperty("collectedAmount").GetDecimal());
        Assert.Equal("BOOKED", c1.Data.GetProperty("fromStatus").GetString());
        Assert.Equal("SAL_OPEN_CHANGE_REQUEST", (await sales.Post("/api/v1/sal/cancellations", cancelBody)).ErrorCode);
        Assert.Equal("SAL_OPEN_CHANGE_REQUEST", (await sales.Post("/api/v1/sal/swaps",
            new { fromTransactionId = tx1, toPropertyId = p4, reason = "Khách muốn căn góc" })).ErrorCode);
        var discarded = await TenantScenario.Ok(sales.Post($"/api/v1/sal/cancellations/{c1.Id}/discard", new { rowVersion = Rv(c1), reason = "Khách ở lại" }), Ok);
        Assert.Equal("CANCELLED", Status(discarded));

        var c2 = await TenantScenario.Ok(sales.Post("/api/v1/sal/cancellations", cancelBody), Created);
        var c2Pending = await TenantScenario.Ok(sales.Post($"/api/v1/sal/cancellations/{c2.Id}/submit", new { rowVersion = Rv(c2) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(c2Pending));
        Assert.Equal("BOOKED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx1}"), Ok)));   // nothing changes before approval
        await TenantScenario.Ok(ActAsync(director, "TRANSACTION_CANCEL", c2.Id, "APPROVE", "Đồng ý hủy"), Ok);
        var c2Done = await TenantScenario.Ok(sales.Get($"/api/v1/sal/cancellations/{c2.Id}"), Ok);
        Assert.Equal("COMPLETED", Status(c2Done));
        Assert.NotEqual(JsonValueKind.Null, c2Done.Data.GetProperty("approvedBy").ValueKind);
        var tx1Closed = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx1}"), Ok);
        Assert.Equal("CANCELLED", Status(tx1Closed));
        Assert.False(tx1Closed.Data.GetProperty("isActive").GetBoolean());
        Assert.Equal("CANCELLED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{deposit.Id}"), Ok)));
        var closedSchedule = (await TenantScenario.Ok(sales.Get($"/api/v1/col/schedules?transactionId={tx1}"), Ok)).Data[0];
        Assert.Equal("CLOSED", closedSchedule.GetProperty("status").GetString());   // M12 closes the unpaid deposit schedule with the deal
        Assert.False(closedSchedule.GetProperty("isCurrent").GetBoolean());
        Assert.Equal("CANCELLED", closedSchedule.GetProperty("installments")[0].GetProperty("status").GetString());
        Assert.Equal("CANCELLED", await PropertyStatus(p1));   // waits for re-release by M06
        Assert.Single((await TenantScenario.Ok(sales.Get($"/api/v1/sal/cancellations?transactionId={tx1}&status=COMPLETED"), Ok)).Data
            .GetProperty("items").EnumerateArray());

        // ------------------------------------------------------------------ unit swap of a held deal P2 → P3 (approved)
        var h2 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custB }), Created);
        var tx2 = h2.Data.GetProperty("transactionId").GetInt64();
        Assert.Equal("SAL_PROPERTY_NOT_AVAILABLE", (await sales2.Post("/api/v1/sal/swaps",
            new { fromTransactionId = tx2, toPropertyId = p1, reason = "Khách muốn đổi căn" })).ErrorCode);   // P1 is CANCELLED, not on sale
        var w1 = await TenantScenario.Ok(sales2.Post("/api/v1/sal/swaps", new { fromTransactionId = tx2, toPropertyId = p3, reason = "Khách muốn tầng cao" }),
            Created);
        Assert.Equal("DRAFT", Status(w1));
        Assert.StartsWith("DCN", w1.Data.GetProperty("swapNo").GetString());
        var tx3 = w1.Data.GetProperty("toTransactionId").GetInt64();
        Assert.Equal("HOLD", await PropertyStatus(p3));
        var tx3Dto = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/transactions/{tx3}"), Ok);
        Assert.Equal("HOLD", Status(tx3Dto));
        Assert.Equal(custB, tx3Dto.Data.GetProperty("primaryCustomerId").GetInt64());
        Assert.Equal("SAL_NO_ACCEPTED_QUOTATION", (await sales2.Post($"/api/v1/sal/swaps/{w1.Id}/submit", new { rowVersion = Rv(w1) })).ErrorCode);
        Assert.Equal("SAL_OPEN_CHANGE_REQUEST", (await sales2.Post($"/api/v1/sal/holds/{h2.Id}/release",
            new { rowVersion = Rv(h2), reason = "Khách đổi ý" })).ErrorCode);
        await AcceptedQuotation(sales2, p3, custB, tx3);
        var w1Fresh = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/swaps/{w1.Id}"), Ok);
        var w1Pending = await TenantScenario.Ok(sales2.Post($"/api/v1/sal/swaps/{w1.Id}/submit", new { rowVersion = Rv(w1Fresh) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(w1Pending));
        Assert.Equal("STANDARD", w1Pending.Data.GetProperty("approvalVariant").GetString());

        // Holds under review do not expire: the approval decides.
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync("""
            UPDATE sal.Hold SET HeldAt = DATEADD(HOUR, -30, SYSUTCDATETIME()), ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME())
            WHERE TransactionId IN (@tx2, @tx3);
            """, new { tx2, tx3 }));
        await using (var worker = Worker())
            await worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync(HoldExpiryJob.JobId);
        Assert.Equal("HOLD", Status(await TenantScenario.Ok(sales2.Get($"/api/v1/sal/transactions/{tx3}"), Ok)));
        Assert.Equal("HOLD", Status(await TenantScenario.Ok(sales2.Get($"/api/v1/sal/transactions/{tx2}"), Ok)));

        await TenantScenario.Ok(ActAsync(director, "UNIT_SWAP", w1.Id, "APPROVE", "Đồng ý đổi căn"), Ok);
        Assert.Equal("APPROVED", Status(await TenantScenario.Ok(sales2.Get($"/api/v1/sal/swaps/{w1.Id}"), Ok)));
        var tx2Closed = await TenantScenario.Ok(sales2.Get($"/api/v1/sal/transactions/{tx2}"), Ok);
        Assert.Equal("SWAPPED_OUT", Status(tx2Closed));
        Assert.False(tx2Closed.Data.GetProperty("isActive").GetBoolean());
        Assert.Equal("RELEASED", Status(await TenantScenario.Ok(sales2.Get($"/api/v1/sal/holds/{h2.Id}"), Ok)));
        Assert.Equal("AVAILABLE", await PropertyStatus(p2));
        Assert.Equal("HOLD", await PropertyStatus(p3));
        var h3 = (await TenantScenario.Ok(sales2.Get($"/api/v1/sal/holds?status=ACTIVE&mine=true"), Ok)).Data.GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("transactionId").GetInt64() == tx3);
        Assert.True(h3.GetProperty("expiresAt").GetDateTime() > DateTime.UtcNow.AddHours(23));   // restarted for the policy's duration

        // ------------------------------------------------------------------ swap P2 → P4: discard, expiry of a draft, rejection
        var h2b = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p2, customerId = custA }), Created);
        var tx2b = h2b.Data.GetProperty("transactionId").GetInt64();
        var swapBody = new { fromTransactionId = tx2b, toPropertyId = p4, reason = "Khách muốn căn góc" };
        var w2 = await TenantScenario.Ok(sales.Post("/api/v1/sal/swaps", swapBody), Created);
        Assert.Equal("HOLD", await PropertyStatus(p4));
        Assert.Equal("CANCELLED", Status(await TenantScenario.Ok(sales.Post($"/api/v1/sal/swaps/{w2.Id}/discard",
            new { rowVersion = Rv(w2), reason = "Khách giữ căn cũ" }), Ok)));
        Assert.Equal("AVAILABLE", await PropertyStatus(p4));
        Assert.Equal("RELEASED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{w2.Data.GetProperty("toTransactionId").GetInt64()}"), Ok)));

        var w3 = await TenantScenario.Ok(sales.Post("/api/v1/sal/swaps", swapBody), Created);
        var tx4 = w3.Data.GetProperty("toTransactionId").GetInt64();
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync("""
            UPDATE sal.Hold SET HeldAt = DATEADD(HOUR, -30, SYSUTCDATETIME()), ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE TransactionId = @tx4;
            """, new { tx4 }));
        await using (var worker = Worker())
            Assert.Contains("expired=1", await worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync(HoldExpiryJob.JobId));
        Assert.Equal("CANCELLED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/swaps/{w3.Id}"), Ok)));
        Assert.Equal("EXPIRED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx4}"), Ok)));
        Assert.Equal("HOLD", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx2b}"), Ok)));   // the source is untouched

        var w4 = await TenantScenario.Ok(sales.Post("/api/v1/sal/swaps", swapBody), Created);
        var tx5 = w4.Data.GetProperty("toTransactionId").GetInt64();
        await AcceptedQuotation(sales, p4, custA, tx5);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/swaps/{w4.Id}/submit",
            new { rowVersion = Rv(await TenantScenario.Ok(sales.Get($"/api/v1/sal/swaps/{w4.Id}"), Ok)) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "UNIT_SWAP", w4.Id, "REJECT", "Không đủ điều kiện"), Ok);
        var w4Rejected = await TenantScenario.Ok(sales.Get($"/api/v1/sal/swaps/{w4.Id}"), Ok);
        Assert.Equal("REJECTED", Status(w4Rejected));
        Assert.Equal("RELEASED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx5}"), Ok)));
        Assert.Equal("AVAILABLE", await PropertyStatus(p4));
        Assert.Equal("HOLD", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx2b}"), Ok)));

        // ------------------------------------------------------------------ guards below the application
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Cancellation SET Status = 'DRAFT' WHERE Id = @Id", new { c2.Id }));
            Assert.Equal(51087, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Cancellation SET Reason = N'Lý do khác' WHERE Id = @Id", new { c2.Id }));
            Assert.Equal(51088, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Cancellation SET RefundAmount = 1 WHERE Id = @Id", new { c2.Id }));
            Assert.Equal(230, e.Number);   // money comes from collections only
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.UnitSwap SET Status = 'DRAFT' WHERE Id = @Id", new { w1.Id }));
            Assert.Equal(51089, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM sal.UnitSwap WHERE Id = @Id", new { w1.Id }));
            Assert.Equal(229, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.[Transaction] SET Status = 'CONTRACT_SIGNED' WHERE Id = @tx2b", new { tx2b }));
            Assert.Equal(51080, e.Number);
        }

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var events = (await sys.QueryAsync<string>("SELECT EventType FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType IN " +
            "('Transaction.Cancelled', 'UnitSwap.Completed')", new { tenantId })).ToList();
        Assert.Equal(1, events.Count(e => e == "Transaction.Cancelled"));
        Assert.Equal(1, events.Count(e => e == "UnitSwap.Completed"));
    }

    [SkippableFact]
    public async Task Deposit_money_is_recorded_confirmed_by_a_second_person_and_allocated_to_the_deposit_schedule()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, _, sales, sales2, maker, approver, _, tower, units, planId, custA, custB) = await ArrangeAsync(2);
        var (p1, p2) = (units[0], units[1]);
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");
        var accountingRole = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "sal.deposit.view", "col.schedule.view",
            "pay.receipt.view", "pay.receipt.create", "pay.receipt.confirm");
        var cashier = await UserWithRoleAsync(t, "cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "accountant", accountingRole);

        async Task<(long Tx, long Deposit)> BookedDeal(ApiUser who, long propertyId, long customerId)
        {
            var h = await TenantScenario.Ok(who.Post("/api/v1/sal/holds", new { propertyId, customerId }), Created);
            var tx = h.Data.GetProperty("transactionId").GetInt64();
            var q = await TenantScenario.Ok(who.Post("/api/v1/sal/quotations", new { propertyId, paymentPlanTemplateId = planId, customerId, transactionId = tx }),
                Created);
            var issued = await TenantScenario.Ok(who.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
            await TenantScenario.Ok(who.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
            await who.StepUp(TenantScenario.NewPassword);
            var d = await TenantScenario.Ok(who.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
                dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
            return (tx, d.Id);
        }
        async Task<JsonElement> Schedule(ApiUser who, long tx) => (await TenantScenario.Ok(who.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data[0];
        async Task<string> PropertyStatus(long p) =>
            (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p}"), Ok)).Data.GetProperty("statuses").GetProperty("sales").GetString()!;

        // ------------------------------------------------------------------ the deposit brings its schedule
        var (tx1, dep1) = await BookedDeal(sales, p1, custA);
        var s1 = await Schedule(sales, tx1);
        Assert.StartsWith("LT", s1.GetProperty("scheduleNo").GetString());
        Assert.Equal("DEPOSIT", s1.GetProperty("scheduleKind").GetString());
        Assert.Equal("ACTIVE", s1.GetProperty("status").GetString());
        var inst = s1.GetProperty("installments")[0];
        Assert.Equal("DEPOSIT", inst.GetProperty("component").GetString());
        Assert.Equal(dep1, inst.GetProperty("sourceDepositId").GetInt64());
        Assert.Equal(300_000_000m, inst.GetProperty("amountDue").GetDecimal());
        Assert.Equal("NOT_DUE", inst.GetProperty("status").GetString());

        // ------------------------------------------------------------------ recording money (pending), validations
        var transfer = new { transactionId = tx1, receiptChannel = "BANK_TRANSFER", receivedDate = Today, amount = 100_000_000m, bankReference = "FT26001",
            description = "Khách chuyển khoản đợt 1 tiền cọc" };
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/pay/receipts", transfer with { bankReference = "" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/pay/receipts",
            transfer with { receivedDate = BusinessToday.AddDays(1).ToString("yyyy-MM-dd") })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/pay/receipts", transfer with { receiptChannel = "OFFSET" })).ErrorCode);
        var r1 = await TenantScenario.Ok(sales.Post("/api/v1/pay/receipts", transfer), Created);
        Assert.Equal("PENDING_CONFIRMATION", Status(r1));
        Assert.StartsWith("PT", r1.Data.GetProperty("receiptNo").GetString());
        Assert.Equal(custA, r1.Data.GetProperty("payerCustomerId").GetInt64());   // the buyer unless stated
        Assert.Equal("PAY_RECEIPT_DUPLICATE", (await cashier.Post("/api/v1/pay/receipts", transfer)).ErrorCode);   // one bank reference, one receipt
        Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/pay/receipts/{r1.Id}/confirm")).ErrorCode);
        Assert.Equal(0m, (await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{dep1}"), Ok)).Data.GetProperty("paidAmount").GetDecimal());

        var r2 = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx1, receiptChannel = "CASH", receivedDate = Today,
            amount = 250_000_000m }), Created);
        Assert.Equal("STEP_UP_REQUIRED", (await cashier.Post($"/api/v1/pay/receipts/{r2.Id}/confirm")).ErrorCode);   // critical, human only
        await cashier.StepUp(TenantScenario.NewPassword);
        Assert.Equal("PAY_SELF_CONFIRM", (await cashier.Post($"/api/v1/pay/receipts/{r2.Id}/confirm")).ErrorCode);   // two people

        // ------------------------------------------------------------------ confirmation allocates; a fully paid deposit books the deal
        await accountant.StepUp(TenantScenario.NewPassword);
        var c1 = await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r1.Id}/confirm"), Ok);
        Assert.Equal("CONFIRMED", Status(c1));
        Assert.Equal(100_000_000m, c1.Data.GetProperty("allocatedAmount").GetDecimal());
        Assert.Single(c1.Data.GetProperty("allocations").EnumerateArray());
        var d1 = await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{dep1}"), Ok);
        Assert.Equal(100_000_000m, d1.Data.GetProperty("paidAmount").GetDecimal());
        Assert.Equal("PENDING_PAYMENT", Status(d1));
        Assert.Equal("BOOKED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx1}"), Ok)));
        Assert.Equal("NOT_DUE", (await Schedule(sales, tx1)).GetProperty("installments")[0].GetProperty("status").GetString());   // partly paid, not due yet

        var c3 = await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{r2.Id}/confirm"), Ok);
        Assert.Equal(200_000_000m, c3.Data.GetProperty("allocatedAmount").GetDecimal());
        Assert.Equal(50_000_000m, c3.Data.GetProperty("unallocated").GetDecimal());   // the rest stays on the receipt (BQ-103)
        var applied = c3.Data.GetProperty("deposits")[0];
        Assert.Equal("PAID", applied.GetProperty("depositStatus").GetString());
        Assert.Equal("DEPOSITED", applied.GetProperty("transactionStatus").GetString());
        var d1Paid = await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{dep1}"), Ok);
        Assert.Equal("PAID", Status(d1Paid));
        Assert.Equal(300_000_000m, d1Paid.Data.GetProperty("paidAmount").GetDecimal());
        Assert.Equal("DEPOSITED", Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx1}"), Ok)));
        Assert.Equal("DEPOSITED", await PropertyStatus(p1));
        var paidInst = (await Schedule(sales, tx1)).GetProperty("installments")[0];
        Assert.Equal("PAID", paidInst.GetProperty("status").GetString());
        Assert.Equal(0m, paidInst.GetProperty("outstanding").GetDecimal());
        Assert.Equal("INVALID_TRANSITION", (await accountant.Post($"/api/v1/pay/receipts/{r2.Id}/confirm")).ErrorCode);
        Assert.Equal("SAL_CANCELLATION_REQUIRES_COLLECTION", (await sales.Post("/api/v1/sal/cancellations",
            new { transactionId = tx1, cancelType = "CUSTOMER_REQUEST", reason = "Khách không thu xếp được tài chính" })).ErrorCode);

        // ------------------------------------------------------------------ a pending receipt can be dropped, with a reason
        var r3 = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx1, receiptChannel = "POS", receivedDate = Today,
            amount = 1_000_000m }), Created);
        Assert.Equal("VALIDATION_ERROR", (await cashier.Post($"/api/v1/pay/receipts/{r3.Id}/cancel", new { reason = "x" })).ErrorCode);
        var r3Cancelled = await TenantScenario.Ok(cashier.Post($"/api/v1/pay/receipts/{r3.Id}/cancel", new { reason = "Nhập trùng phiếu" }), Ok);
        Assert.Equal("CANCELLED", Status(r3Cancelled));
        Assert.Equal("INVALID_TRANSITION", (await accountant.Post($"/api/v1/pay/receipts/{r3.Id}/confirm")).ErrorCode);
        var list = await TenantScenario.Ok(accountant.Get($"/api/v1/pay/receipts?transactionId={tx1}&status=CONFIRMED"), Ok);
        Assert.Equal(2, list.Data.GetProperty("items").GetArrayLength());

        // ------------------------------------------------------------------ dates move installments: due, then overdue (Worker job)
        var (tx2, _) = await BookedDeal(sales2, p2, custB);
        var inst2 = (await Schedule(sales2, tx2)).GetProperty("installments")[0].GetProperty("id").GetInt64();
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(   // as if the deposit was due five days ago, one day of grace
            "UPDATE col.Installment SET DueDate = @d, GraceDays = 1 WHERE Id = @inst2", new { inst2, d = BusinessToday.AddDays(-5).ToDateTime(TimeOnly.MinValue) }));
        await using (var worker = Worker())
            Assert.Contains("overdue=1", await worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync(InstallmentStatusJob.JobId));
        Assert.Equal("OVERDUE", (await Schedule(sales2, tx2)).GetProperty("installments")[0].GetProperty("status").GetString());

        // ------------------------------------------------------------------ customer portal (ADR-043): own deals, schedule, confirmed money, tickets
        Assert.Equal("USER_TYPE_FORBIDDEN", (await sales.Get("/api/v1/customer/me/transactions")).ErrorCode);   // staff are not customers
        var portalUser = new { userType = "CUSTOMER", customerId = custA, userName = "khach.a", email = "khach.a@example.test", fullName = "Khách A",
            initialPassword = TenantScenario.Password, legalEntityIds = new[] { t.LegalEntityId } };
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/core/portal-users", portalUser)).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/core/portal-users", portalUser with { userType = "VENDOR" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await t.Admin.Post("/api/v1/core/portal-users", portalUser with { legalEntityIds = new[] { 999_999L } })).ErrorCode);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/portal-users", portalUser), Created);
        var khach = await t.SignInAsync(Api, "khach.a");
        var myDeals = (await TenantScenario.Ok(khach.Get("/api/v1/customer/me/transactions"), Ok)).Data;
        Assert.Equal(tx1, Assert.Single(myDeals.EnumerateArray()).GetProperty("id").GetInt64());   // not custB's deal
        Assert.Equal("BUYER", myDeals[0].GetProperty("partyRole").GetString());
        Assert.False(string.IsNullOrEmpty(myDeals[0].GetProperty("propertyCode").GetString()));
        var myInst = Assert.Single((await TenantScenario.Ok(khach.Get("/api/v1/customer/me/installments"), Ok)).Data.EnumerateArray());
        Assert.Equal("PAID", myInst.GetProperty("status").GetString());
        Assert.Equal(0m, myInst.GetProperty("outstanding").GetDecimal());
        var myReceipts = (await TenantScenario.Ok(khach.Get("/api/v1/customer/me/receipts"), Ok)).Data;
        Assert.Equal([r1.Id, r2.Id], myReceipts.EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Order());   // cancelled one not shown
        Assert.Empty((await TenantScenario.Ok(khach.Get("/api/v1/customer/me/handovers"), Ok)).Data.EnumerateArray());
        Assert.Equal("USER_TYPE_FORBIDDEN", (await khach.Get($"/api/v1/sal/transactions/{tx1}")).ErrorCode);   // no internal routes
        Assert.Equal("VALIDATION_ERROR", (await khach.Post("/api/v1/customer/me/tickets", new { category = "PAYMENT", subject = "", description = "x" })).ErrorCode);
        var ticket = await TenantScenario.Ok(khach.Post("/api/v1/customer/me/tickets", new { category = "PAYMENT", subject = "Xin hóa đơn đợt cọc",
            description = "Vui lòng gửi hóa đơn cho khoản đặt cọc." }), Created);
        Assert.Equal("NEW", Status(ticket));
        var commented = await TenantScenario.Ok(khach.Post($"/api/v1/customer/me/tickets/{ticket.Id}/comments", new { content = "Gửi qua email giúp tôi." }), Ok);
        var acts = commented.Data.GetProperty("activities").EnumerateArray().ToList();
        Assert.Equal(["CREATE", "COMMENT"], acts.Select(a => a.GetProperty("actionType").GetString()));
        Assert.True(acts[1].GetProperty("byCustomer").GetBoolean());
        Assert.Single((await TenantScenario.Ok(khach.Get("/api/v1/customer/me/tickets"), Ok)).Data.EnumerateArray());
        var ticketRow = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.QuerySingleAsync<(string Channel, long CustomerId)>(
            "SELECT Channel, CustomerId FROM cs.Ticket WHERE Id = @Id", new { ticket.Id }));
        Assert.Equal(("PORTAL", custA), ticketRow);

        // ------------------------------------------------------------------ guards below the application
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            var instId = paidInst.GetProperty("id").GetInt64();
            var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE pay.ReceiptVoucher SET Amount = 1 WHERE Id = @Id", new { r1.Id }));
            Assert.Equal(230, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE pay.ReceiptVoucher SET AllocatedAmount = 0 WHERE Id = @Id", new { r2.Id }));
            Assert.Equal(230, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE col.Installment SET AmountPaid = AmountDue WHERE Id = @inst2", new { inst2 }));
            Assert.Equal(230, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM pay.ReceiptVoucher WHERE Id = @Id", new { r3.Id }));
            Assert.Equal(229, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("""
                INSERT INTO col.InstallmentAllocation (TenantId, LegalEntityId, ReceiptVoucherId, InstallmentId, TransactionId, ProjectId, Amount, AllocatedAt)
                SELECT TenantId, LegalEntityId, @Id, @inst2, TransactionId, ProjectId, 1, SYSUTCDATETIME() FROM pay.ReceiptVoucher WHERE Id = @Id
                """, new { r2.Id, inst2 }));
            Assert.Equal(229, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE pay.ReceiptVoucher SET Description = N'Sửa sau khi xác nhận' WHERE Id = @Id",
                new { r1.Id }));   // a confirmed receipt is final
            Assert.Equal(51091, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE col.Installment SET Status = 'DUE' WHERE Id = @instId", new { instId }));
            Assert.Equal(51092, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(   // the receipt of deal 1 cannot pay deal 2
                "EXEC col.usp_AllocateReceipt @ReceiptId = @Id, @InstallmentId = @inst2, @Amount = 1, @UserId = 1, @At = '2026-01-01', @Today = '2026-01-01'",
                new { r2.Id, inst2 }));
            Assert.Equal(51093, e.Number);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE sal.Deposit SET PaidAmount = Amount WHERE Id = @dep1", new { dep1 }));
            Assert.Equal(230, e.Number);
        }

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var events = (await sys.QueryAsync<string>("SELECT EventType FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType IN " +
            "('Receipt.Confirmed', 'Deposit.Paid')", new { tenantId })).ToList();
        Assert.Equal(2, events.Count(e => e == "Receipt.Confirmed"));
        Assert.Equal(1, events.Count(e => e == "Deposit.Paid"));
    }
}
