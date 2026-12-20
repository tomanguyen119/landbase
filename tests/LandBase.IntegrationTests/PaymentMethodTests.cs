using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-089 – "phương thức thanh toán" (payment plan templates): every line carries its due term in words (suggested from the trigger, editable while
/// DRAFT, frozen with the approved version), and a method may reference an approved late-penalty policy of its legal entity (checked at submit and
/// again at approval). Quotations show the chosen method with its penalty terms; their schedule carries the wording.
/// </summary>
public sealed partial class SalesTests
{
    private const string OnHandoverTerm = "Khi Bên Mua nhận bàn giao căn hộ theo thông báo của Bên Bán";
    private const string OnCertificateTerm = "Khi Bên Bán thông báo đủ điều kiện cấp Giấy chứng nhận";

    /// <param name="Officer">Drafts and submits penalty policies.</param>
    /// <param name="Lead">Approves (workflow LATE_PENALTY_POLICY) and retires them; also previews penalties.</param>
    private sealed record PenaltyKit(ApiUser Officer, ApiUser Lead);

    private async Task<PenaltyKit> PenaltyKitAsync(TenantScenario t)
    {
        var officerRole = await RoleAsync(t, "PM_PEN_OFFICER", "prj.project.view", "sal.transaction.view", "col.schedule.view", "col.penalty.view",
            "col.penalty.policy.manage");
        var leadRole = await RoleAsync(t, "PM_PEN_LEAD", "prj.project.view", "sal.transaction.view", "col.schedule.view", "col.penalty.view",
            "col.penalty.policy.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "PM_PENALTY", workflowName = "Duyệt chính sách phạt",
            documentType = "LATE_PENALTY_POLICY", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Trưởng thu hồi nợ", approvalMode = "ANY", approverType = "ROLE", approverRoleId = leadRole } } }),
            Created);
        var officer = await UserWithRoleAsync(t, "penofficer", officerRole);
        var lead = await UserWithRoleAsync(t, "penlead", leadRole);
        await lead.StepUp(TenantScenario.NewPassword);
        return new PenaltyKit(officer, lead);
    }

    /// <summary>A penalty policy version drafted by the officer; approved by the lead unless <paramref name="approve"/> is false.</summary>
    /// <summary>ADR-095 (BQ-175): late interest on the deposit is off by default; legal counsel turns it on for a contract that has the clause.</summary>
    private static Task AllowDepositPenaltyAsync(ApiUser maker, ApiUser approver, TenantScenario t) =>
        ApproveRuleAsync(maker, approver, t, "COL_LATE_PENALTY_SETTINGS", new { basis = "INSTALLMENT_INC_VAT", allowDepositComponent = true,
            allowMaintenanceFeeComponent = false, rounding = "DOWN" });

    private static async Task<long> PenaltyPolicyAsync(PenaltyKit k, long? projectId, decimal ratePct, string effectiveFrom, bool approve = true,
        string components = "PRINCIPAL")
    {
        var p = await TenantScenario.Ok(k.Officer.Post("/api/v1/col/penalties/policies", new { projectId, policyName = $"Phạt {ratePct.ToString(System.Globalization.CultureInfo.InvariantCulture)}%/ngày",
            rateType = "PCT_PER_DAY", ratePct, graceDays = 5, graceSource = "POLICY", startRule = "AFTER_GRACE", capBasis = "PCT_OF_CONTRACT_VALUE",
            capPct = 8m, components = components.Split(','), effectiveFrom }), Created);
        if (!approve) return p.Id;
        await TenantScenario.Ok(k.Officer.Post($"/api/v1/col/penalties/policies/{p.Id}/submit"), Ok);
        await TenantScenario.Ok(ActAsync(k.Lead, "LATE_PENALTY_POLICY", p.Id, "APPROVE"), Ok);
        return p.Id;
    }

    /// <summary>A new version of a payment method with the given penalty policy and (optionally) one line's wording changed; submitted and approved.</summary>
    private static async Task<long> ApprovedMethodVersionAsync(ApiUser pm, ApiUser director, long fromId, long? penaltyPolicyId, short? seqNo = null,
        string? dueTermText = null)
    {
        var v = await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{fromId}/versions"), Created);
        var lines = v.Data.GetProperty("lines").EnumerateArray().Select(l => new
        {
            seqNo = l.GetProperty("seqNo").GetInt16(), lineName = l.GetProperty("lineName").GetString(), triggerType = l.GetProperty("triggerType").GetString(),
            daysOffset = l.GetProperty("daysOffset").ValueKind == JsonValueKind.Number ? l.GetProperty("daysOffset").GetInt32() : (int?)null,
            basisType = l.GetProperty("basisType").GetString(),
            pct = l.GetProperty("pct").ValueKind == JsonValueKind.Number ? l.GetProperty("pct").GetDecimal() : (decimal?)null,
            dueTermText = l.GetProperty("seqNo").GetInt16() == seqNo ? dueTermText : l.GetProperty("dueTermText").GetString(),
        }).ToArray();
        var d = v.Data;
        var updated = await TenantScenario.Ok(pm.Put($"/api/v1/prop/payment-plan-templates/{v.Id}", new { planName = d.GetProperty("planName").GetString(),
            planType = d.GetProperty("planType").GetString(), effectiveFrom = d.GetProperty("effectiveFrom").GetString(), lines, penaltyPolicyId,
            rowVersion = Rv(v) }), Ok);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{v.Id}/submit", new { rowVersion = Rv(updated) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "PAYMENT_PLAN_TEMPLATE", v.Id, "APPROVE"), Ok);
        return v.Id;
    }

    [SkippableFact]
    public async Task Payment_method_lines_carry_due_terms_in_words_frozen_with_the_version_and_reference_an_approved_penalty_policy()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, pm, director, sales, _, maker, approver, project, _, units, planId, custA, _) = await ArrangeAsync(1);
        var penalty = await PenaltyKitAsync(t);

        // ------------------------------------------------------------------ the arranged method was saved without wording: every line got the suggestion
        var std = await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/{planId}"), Ok);
        Assert.Equal(["Ngay khi ký Hợp đồng", "Trong vòng 60 ngày kể từ ngày ký Hợp đồng", OnHandoverTerm, OnCertificateTerm],
            std.Data.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("dueTermText").GetString()).ToArray());
        Assert.Equal(JsonValueKind.Null, std.Data.GetProperty("penaltyPolicyId").ValueKind);   // no policy: the general resolution applies (ADR-082)
        async Task<string> Suggest(string query) =>
            (await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/due-term-suggestion?projectId={project}&{query}"), Ok)).Data
            .GetProperty("text").GetString()!;
        Assert.Equal("Trước ngày 31/03/2027", await Suggest("triggerType=FIXED_DATE&fixedDate=2027-03-31"));
        Assert.Equal("Khi hoàn thành XONG_MONG", await Suggest("triggerType=MILESTONE&milestoneCode=xong_mong"));   // no milestone planned: the code
        Assert.Equal("VALIDATION_ERROR", (await pm.Get($"/api/v1/prop/payment-plan-templates/due-term-suggestion?projectId={project}&triggerType=X")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await penalty.Officer.Get(
            $"/api/v1/prop/payment-plan-templates/due-term-suggestion?projectId={project}&triggerType=ON_SIGNING")).ErrorCode);

        // ------------------------------------------------------------------ a penalty policy must be approved, effective and of the same legal entity
        var draftPolicy = await PenaltyPolicyAsync(penalty, null, 0.05m, Today, approve: false);
        object Line(short seq, string name, string trigger, string basis, decimal? pct = null, string? term = null) =>
            new { seqNo = seq, lineName = name, triggerType = trigger, basisType = basis, pct, dueTermText = term };
        var lines = new[]
        {
            Line(1, "Ký HĐMB", "ON_SIGNING", "PCT_OF_PRICE_EX_VAT", 30),
            Line(2, "Bàn giao", "ON_HANDOVER", "REMAINDER", term: "  Khi Bên Mua ký biên bản bàn giao căn hộ  "),
            Line(3, "Nhận sổ", "ON_CERTIFICATE", "PCT_OF_PRICE_EX_VAT", 5),
        };
        var fast = await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "FAST", planName = "Nhanh",
            planType = "FAST", effectiveFrom = Today, lines, penaltyPolicyId = draftPolicy }), Created);
        Assert.Equal(["Ngay khi ký Hợp đồng", "Khi Bên Mua ký biên bản bàn giao căn hộ", OnCertificateTerm],
            fast.Data.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("dueTermText").GetString()).ToArray());   // edited, trimmed
        Assert.Equal(("Phạt 0.05%/ngày", "DRAFT"), (fast.Data.GetProperty("penalty").GetProperty("policyName").GetString(),
            fast.Data.GetProperty("penalty").GetProperty("status").GetString()));
        Assert.Equal("PROP_PAYMENT_PLAN_PENALTY_NOT_APPROVED",
            (await pm.Post($"/api/v1/prop/payment-plan-templates/{fast.Id}/submit", new { rowVersion = Rv(fast) })).ErrorCode);

        // another legal entity's policy cannot be referenced (not even seen)
        var le2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        var foreignPolicy = await db.AsTenantAdminAsync(tenantId, [le2], c => c.ExecuteScalarAsync<long>("""
            INSERT col.PenaltyPolicy (TenantId, LegalEntityId, PolicyName, VersionNo, RateType, RatePct, StartRule, EffectiveFrom, Status)
            OUTPUT inserted.Id VALUES (@tenantId, @le2, N'Phạt LE2', 1, 'PCT_PER_DAY', 0.05, 'AFTER_DUE', '2026-01-01', 'DRAFT');
            """, new { tenantId, le2 }));
        Assert.Equal("PROP_PAYMENT_PLAN_PENALTY_INVALID", (await pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project,
            planCode = "LE2X", planName = "Sai pháp nhân", planType = "FAST", effectiveFrom = Today, lines, penaltyPolicyId = foreignPolicy })).ErrorCode);

        // approved ⇒ submit passes; the policy is checked again when the method is approved
        var leWide = await PenaltyPolicyAsync(penalty, null, 0.02m, Today);
        var withPolicy = await TenantScenario.Ok(pm.Put($"/api/v1/prop/payment-plan-templates/{fast.Id}", new { planName = "Nhanh", planType = "FAST",
            effectiveFrom = Today, lines, penaltyPolicyId = leWide, rowVersion = Rv(fast) }), Ok);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{fast.Id}/submit", new { rowVersion = Rv(withPolicy) }), Ok);
        await TenantScenario.Ok(ActAsync(director, "PAYMENT_PLAN_TEMPLATE", fast.Id, "APPROVE"), Ok);
        var approvedFast = await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/{fast.Id}"), Ok);
        Assert.Equal("APPROVED", Status(approvedFast));
        var terms = approvedFast.Data.GetProperty("penalty");
        Assert.Equal((leWide, "APPROVED", "PCT_PER_DAY", 0.02m, 5, "PCT_OF_CONTRACT_VALUE", 8m), (terms.GetProperty("policyId").GetInt64(),
            terms.GetProperty("status").GetString(), terms.GetProperty("rateType").GetString(), terms.GetProperty("ratePct").GetDecimal(),
            terms.GetProperty("graceDays").GetInt32(), terms.GetProperty("capBasis").GetString(), terms.GetProperty("capPct").GetDecimal()));

        var projectPolicy = await PenaltyPolicyAsync(penalty, project, 0.03m, Today);
        var slow = await TenantScenario.Ok(pm.Post("/api/v1/prop/payment-plan-templates", new { projectId = project, planCode = "SLOW", planName = "Chậm",
            planType = "CUSTOM", effectiveFrom = Today, lines, penaltyPolicyId = projectPolicy }), Created);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/payment-plan-templates/{slow.Id}/submit", new { rowVersion = Rv(slow) }), Ok);
        await TenantScenario.Ok(penalty.Lead.Post($"/api/v1/col/penalties/policies/{projectPolicy}/retire"), Ok);
        Assert.Equal("PROP_PAYMENT_PLAN_PENALTY_NOT_APPROVED", (await ActAsync(director, "PAYMENT_PLAN_TEMPLATE", slow.Id, "APPROVE")).ErrorCode);
        Assert.Equal("PENDING_APPROVAL", Status(await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/{slow.Id}"), Ok)));

        // ------------------------------------------------------------------ frozen with the version: API and database
        Assert.Equal("PROP_PAYMENT_PLAN_NOT_DRAFT", (await pm.Put($"/api/v1/prop/payment-plan-templates/{fast.Id}", new { planName = "Nhanh",
            planType = "FAST", effectiveFrom = Today, lines, rowVersion = Rv(approvedFast) })).ErrorCode);
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(
                "UPDATE prop.PaymentPlanTemplateLine SET DueTermText = N'Khi nào cũng được' WHERE TemplateId = @Id;", new { fast.Id }));
            Assert.Contains("PROP_PAYMENT_PLAN_NOT_DRAFT", e.Message);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(
                "UPDATE prop.PaymentPlanTemplate SET PenaltyPolicyId = NULL WHERE Id = @Id;", new { fast.Id }));
            Assert.Contains("PROP_PAYMENT_PLAN_IMMUTABLE", e.Message);
        }

        // ------------------------------------------------------------------ the quotation shows the method, its penalty terms and the wording
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = units[0], paymentPlanTemplateId = fast.Id,
            customerId = custA }), Created);
        var method = q.Data.GetProperty("paymentMethod");
        Assert.Equal(("FAST", "Nhanh", leWide, 0.02m), (method.GetProperty("planCode").GetString(), method.GetProperty("planName").GetString(),
            method.GetProperty("penalty").GetProperty("policyId").GetInt64(), method.GetProperty("penalty").GetProperty("ratePct").GetDecimal()));
        Assert.Equal(["Ngay khi ký Hợp đồng", "Khi Bên Mua ký biên bản bàn giao căn hộ", OnCertificateTerm],
            q.Data.GetProperty("schedule").EnumerateArray().Select(i => i.GetProperty("dueTermText").GetString()).ToArray());
        var preview = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations/calculate", new { propertyId = units[0], paymentPlanTemplateId = planId }), Ok);
        Assert.Equal(("Tiêu chuẩn", JsonValueKind.Null), (preview.Data.GetProperty("paymentMethod").GetProperty("planName").GetString(),
            preview.Data.GetProperty("paymentMethod").GetProperty("penalty").ValueKind));

        // a later version with other wording never changes the stored quotation
        var fast2 = await ApprovedMethodVersionAsync(pm, director, fast.Id, leWide, 2, "Khi Bên Bán gửi thông báo bàn giao");
        Assert.Equal("Khi Bên Bán gửi thông báo bàn giao", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/payment-plan-templates/{fast2}"), Ok)).Data
            .GetProperty("lines")[1].GetProperty("dueTermText").GetString());
        Assert.Equal("Khi Bên Mua ký biên bản bàn giao căn hộ", (await TenantScenario.Ok(sales.Get($"/api/v1/sal/quotations/{q.Id}"), Ok)).Data
            .GetProperty("schedule")[1].GetProperty("dueTermText").GetString());
    }
}
