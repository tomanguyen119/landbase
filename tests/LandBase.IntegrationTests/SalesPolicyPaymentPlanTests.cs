using System.Net;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 8 end-to-end: sales policies (DSL validated on save, preview with drafts, approval through workflow SALES_POLICY, frozen once
/// submitted, versions, retirement) and payment plan templates (checked against the approved COL_PAYMENT_CAPS at submission – no rule, no
/// submission; a template over a ceiling is refused – approved through workflow PAYMENT_PLAN_TEMPLATE, lines frozen by the database).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class SalesPolicyPaymentPlanTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");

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

    [SkippableFact]
    public async Task Policies_and_payment_plans_are_validated_checked_against_caps_and_approved_by_someone_else()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;
        var salesRole = await RoleAsync(t, "SALES_ADMIN", "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view",
            "prop.property.manage", "prop.propertytype.manage", "prop.salespolicy.view", "prop.salespolicy.manage", "prop.paymentplan.view",
            "prop.paymentplan.manage");
        var directorRole = await RoleAsync(t, "SALES_DIRECTOR", "prj.project.view", "prop.salespolicy.view", "prop.salespolicy.approve",
            "prop.paymentplan.view", "prop.paymentplan.approve");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_COL", (string?)"COLLECTION", "BUSINESS_RULE", t.ApproverRoleId), ("POLICY", null, "SALES_POLICY", directorRole),
                     ("PLAN", null, "PAYMENT_PLAN_TEMPLATE", directorRole),
                 })
            await TenantScenario.Ok(admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var sales = await UserWithRoleAsync(t, "sales", salesRole);
        var director = await UserWithRoleAsync(t, "director", directorRole);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);

        var project = (await TenantScenario.Ok(sales.Post("/api/v1/prj/projects", new { projectCode = "POL", projectName = "Dự án chính sách",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var zone = (await TenantScenario.Ok(sales.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "Z1",
            subdivisionName = "Khu 1", subdivisionType = "ZONE" }), Created)).Id;
        var tower = (await TenantScenario.Ok(sales.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER", parentSubdivisionId = zone }), Created)).Id;
        var type = (await TenantScenario.Ok(sales.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var p1 = (await TenantScenario.Ok(sales.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
            propertyCode = "A-1201", floorNo = "12", unitNo = "01", netAreaM2 = 75.5m }), Created)).Id;

        // ---------------------------------------------------------------- sales policies
        var badDsl = await sales.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "BAD", policyName = "Sai", policyType = "DISCOUNT",
            effectiveFrom = Today, condition = new { v = 1, fact = "customer.shoeSize", op = "eq", value = "42" },
            calculation = new { v = 1, effect = "PRICE_REDUCTION", type = "PCT_OF_BASE", @base = "LIST_PRICE_EX_VAT", pct = 5 } });
        Assert.Equal("VALIDATION_ERROR", badDsl.ErrorCode);

        var early = await TenantScenario.Ok(sales.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "EARLY",
            policyName = "Thanh toán nhanh", policyType = "PAYMENT_METHOD", effectiveFrom = Today, priority = 10, stackable = true, maxValuePct = 10,
            condition = new { v = 1, all = new object[] { new { fact = "plan.type", op = "in", value = new[] { "FAST" } },
                new { fact = "property.subdivisionPath", op = "containsAny", value = new[] { "Z1" } } } },
            calculation = new { v = 1, effect = "PRICE_REDUCTION", type = "PCT_OF_BASE", @base = "LIST_PRICE_EX_VAT", pct = 5 } }), Created);
        var vip = await TenantScenario.Ok(sales.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "VIP",
            policyName = "Khách VIP", policyType = "LOYALTY", effectiveFrom = Today, priority = 20, stackable = true,
            condition = new { v = 1, fact = "customer.segment", op = "eq", value = "VIP" },
            calculation = new { v = 1, effect = "PRICE_REDUCTION", type = "FIXED_AMOUNT", amount = 50_000_000 } }), Created);
        Assert.Equal("PROP_CODE_DUPLICATE", (await sales.Post("/api/v1/prop/sales-policies", new { projectId = project, policyCode = "EARLY",
            policyName = "x", policyType = "OTHER", effectiveFrom = Today, condition = new { v = 1 },
            calculation = new { v = 1, effect = "PAYMENT_TERM" } })).ErrorCode);

        // Preview: rounding rule required; property facts come from the property (path Z1 > T1); only approved policies unless drafts are named.
        var previewBody = new { propertyId = p1, listPriceExVat = 3_775_000_000m, facts = new Dictionary<string, object> { ["plan.type"] = "FAST",
            ["customer.segment"] = "VIP" }, draftPolicyIds = Array.Empty<long>() };
        Assert.Equal("RULE_NOT_CONFIGURED", (await sales.Post("/api/v1/prop/sales-policies/preview", previewBody)).ErrorCode);
        await ApproveRuleAsync(maker, approver, t, "PRICE_ROUNDING", new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" });
        var none = await TenantScenario.Ok(sales.Post("/api/v1/prop/sales-policies/preview", previewBody), Ok);
        Assert.Equal(0m, none.Data.GetProperty("result").GetProperty("discountTotal").GetDecimal());
        var withDrafts = await TenantScenario.Ok(sales.Post("/api/v1/prop/sales-policies/preview", previewBody with { draftPolicyIds = new[] { early.Id, vip.Id } }), Ok);
        Assert.Equal(238_750_000m, withDrafts.Data.GetProperty("result").GetProperty("discountTotal").GetDecimal());
        Assert.Equal(["Z1", "T1"], withDrafts.Data.GetProperty("facts").GetProperty("property.subdivisionPath").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/prop/sales-policies/preview", new { propertyId = p1, listPriceExVat = 1m,
            facts = new Dictionary<string, object> { ["property.floorNo"] = "99" } })).ErrorCode);

        // Submit EARLY: frozen; the director approves (the maker may not – not an approver anyway; WF_SELF_APPROVAL is covered by the handler).
        var submitted = await TenantScenario.Ok(sales.Post($"/api/v1/prop/sales-policies/{early.Id}/submit", new { rowVersion = Rv(early) }), Ok);
        Assert.Equal("PENDING_APPROVAL", submitted.Data.GetProperty("status").GetString());
        Assert.Equal("PROP_POLICY_NOT_DRAFT", (await sales.Put($"/api/v1/prop/sales-policies/{early.Id}", new { policyName = "Đổi", policyType = "OTHER",
            effectiveFrom = Today, condition = new { v = 1 }, calculation = new { v = 1, effect = "PAYMENT_TERM" }, rowVersion = Rv(submitted) })).ErrorCode);
        Assert.Equal("PROP_POLICY_CONFLICT", (await sales.Post($"/api/v1/prop/sales-policies/{early.Id}/versions")).ErrorCode);
        Assert.Equal("STEP_UP_REQUIRED", (await ActAsync(director, "SALES_POLICY", early.Id, "APPROVE")).ErrorCode);   // critical, human only
        await director.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(ActAsync(director, "SALES_POLICY", early.Id, "APPROVE", "Đồng ý"), Ok);
        var approvedEarly = await TenantScenario.Ok(sales.Get($"/api/v1/prop/sales-policies/{early.Id}"), Ok);
        Assert.Equal("APPROVED", approvedEarly.Data.GetProperty("status").GetString());
        var onlyEarly = await TenantScenario.Ok(sales.Post("/api/v1/prop/sales-policies/preview", previewBody), Ok);
        Assert.Equal(188_750_000m, onlyEarly.Data.GetProperty("result").GetProperty("discountTotal").GetDecimal());
        Assert.Equal(5m, onlyEarly.Data.GetProperty("result").GetProperty("discountPctOfList").GetDecimal());

        // A new version is a draft copy; while it exists no second one.
        var v2 = await TenantScenario.Ok(sales.Post($"/api/v1/prop/sales-policies/{early.Id}/versions"), Created);
        Assert.Equal(2, v2.Data.GetProperty("versionNo").GetInt32());
        Assert.Equal("DRAFT", v2.Data.GetProperty("status").GetString());
        Assert.Equal("PROP_POLICY_CONFLICT", (await sales.Post($"/api/v1/prop/sales-policies/{early.Id}/versions")).ErrorCode);

        // Retirement needs the approve permission (step-up) and a reason; a retired policy is no longer applied.
        Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/prop/sales-policies/{early.Id}/retire", new { rowVersion = Rv(approvedEarly), reason = "x" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await director.Post($"/api/v1/prop/sales-policies/{early.Id}/retire",
            new { rowVersion = Rv(approvedEarly) })).ErrorCode);
        var retired = await TenantScenario.Ok(director.Post($"/api/v1/prop/sales-policies/{early.Id}/retire",
            new { rowVersion = Rv(approvedEarly), reason = "Hết đợt" }), Ok);
        Assert.Equal("RETIRED", retired.Data.GetProperty("status").GetString());
        Assert.Equal(0m, (await TenantScenario.Ok(sales.Post("/api/v1/prop/sales-policies/preview", previewBody), Ok))
            .Data.GetProperty("result").GetProperty("discountTotal").GetDecimal());

        // ---------------------------------------------------------------- payment plan templates
        object Line(short seq, string name, string trigger, string basis, decimal? pct = null, int? days = null) =>
            new { seqNo = seq, lineName = name, triggerType = trigger, basisType = basis, pct, daysOffset = days };
        var goodLines = new[]
        {
            Line(1, "Ký HĐMB", "ON_SIGNING", "PCT_OF_PRICE_EX_VAT", 30), Line(2, "Sau 60 ngày", "DAYS_AFTER_SIGNING", "PCT_OF_PRICE_EX_VAT", 40, 60),
            Line(3, "Bàn giao", "ON_HANDOVER", "REMAINDER"), Line(4, "Nhận sổ", "ON_CERTIFICATE", "PCT_OF_PRICE_EX_VAT", 5),
        };
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "NOREM",
            planName = "Thiếu đợt cuối", planType = "STANDARD", effectiveFrom = Today,
            lines = new[] { Line(1, "Ký", "ON_SIGNING", "PCT_OF_PRICE_EX_VAT", 30) } })).ErrorCode);
        var std = await TenantScenario.Ok(sales.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "STD",
            planName = "Tiêu chuẩn", planType = "STANDARD", effectiveFrom = Today, lines = goodLines }), Created);
        Assert.Equal(4, std.Data.GetProperty("lines").GetArrayLength());
        var greedy = await TenantScenario.Ok(sales.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "GREEDY",
            planName = "Thu sớm", planType = "FAST", effectiveFrom = Today,
            lines = new[] { Line(1, "Ký", "ON_SIGNING", "PCT_OF_PRICE_EX_VAT", 35), Line(2, "Bàn giao", "ON_HANDOVER", "REMAINDER") } }), Created);

        Assert.Equal("RULE_NOT_CONFIGURED", (await sales.Post($"/api/v1/prop/payment-plan-templates/{std.Id}/submit", new { rowVersion = Rv(std) })).ErrorCode);
        await ApproveRuleAsync(maker, approver, t, "COL_PAYMENT_CAPS", new { firstPaymentMaxPct = 30, beforeHandoverMaxPct = 70,
            beforeCertificateMaxPct = 95, depositCountsInFirst = true, maintenanceFeeExcluded = true, basis = "PRICE_EX_VAT" });
        var exceeded = await sales.Post($"/api/v1/prop/payment-plan-templates/{greedy.Id}/submit", new { rowVersion = Rv(greedy) });
        Assert.Equal("PROP_PAYMENT_PLAN_CAP_EXCEEDED", exceeded.ErrorCode);

        // What-if on real numbers (nothing stored): a 100 tr deposit is part of the first 30%, not on top of it.
        var whatIf = await TenantScenario.Ok(sales.Post($"/api/v1/prop/payment-plan-templates/{std.Id}/cap-check", new { netPriceExVat = 3_000_000_000m,
            vat = 300_000_000m, maintenanceFee = 60_000_000m, depositsPaid = 100_000_000m, signDate = Today }), Ok);
        Assert.Equal(4, whatIf.Data.GetProperty("items").GetArrayLength());
        Assert.True(whatIf.Data.GetProperty("caps").GetProperty("passed").GetBoolean());
        var first = whatIf.Data.GetProperty("caps").GetProperty("limits").EnumerateArray().Single(l => l.GetProperty("code").GetString() == "FIRST");
        Assert.Equal(30m, first.GetProperty("pct").GetDecimal());   // the deposit is deducted from the first installment, then counted: still 30%

        var stdSubmitted = await TenantScenario.Ok(sales.Post($"/api/v1/prop/payment-plan-templates/{std.Id}/submit", new { rowVersion = Rv(std) }), Ok);
        Assert.Equal("PENDING_APPROVAL", stdSubmitted.Data.GetProperty("status").GetString());
        Assert.True(stdSubmitted.Data.GetProperty("capCheck").GetProperty("passed").GetBoolean());
        Assert.Equal("PROP_PAYMENT_PLAN_NOT_DRAFT", (await sales.Put($"/api/v1/prop/payment-plan-templates/{std.Id}", new { planName = "x",
            planType = "STANDARD", effectiveFrom = Today, rowVersion = Rv(stdSubmitted) })).ErrorCode);
        await TenantScenario.Ok(ActAsync(director, "PAYMENT_PLAN_TEMPLATE", std.Id, "APPROVE"), Ok);
        Assert.Equal("APPROVED", (await TenantScenario.Ok(sales.Get($"/api/v1/prop/payment-plan-templates/{std.Id}"), Ok)).Data.GetProperty("status").GetString());

        // The database refuses changes to submitted documents, whatever the application does.
        long tenantId;
        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        tenantId = await sys.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(
                "UPDATE prop.SalesPolicy SET CalculationJson = N'{\"effect\":\"PAYMENT_TERM\"}' WHERE Id = @Id;", new { early.Id }));
            Assert.Contains("PROP_POLICY_IMMUTABLE", e.Message);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE prop.SalesPolicy SET Status = 'APPROVED' WHERE Id = @Id;", new { early.Id }));
            Assert.Contains("PROP_POLICY_TRANSITION", e.Message);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM prop.PaymentPlanTemplateLine WHERE TemplateId = @Id;", new { std.Id }));
            Assert.Contains("PROP_PAYMENT_PLAN_NOT_DRAFT", e.Message);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM prop.SalesPolicy WHERE Id = @Id;", new { vip.Id }));
            Assert.Contains("DELETE", e.Message);
        }
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'SalesPolicy.Approved'", new { tenantId }));
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'PaymentPlanTemplate.Approved'", new { tenantId }));
        Assert.Equal(2, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.BusinessRuleEvaluation WHERE EntityType = 'prop.PaymentPlanTemplate' AND EntityId = @Id", new { std.Id }));
    }
}
