using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Construction.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Property;

/// <param name="DueTermText">The due term printed on the contract (ADR-089); blank = the suggestion for the trigger.</param>
public sealed record PlanLineRequest(short SeqNo, string? LineName, string? TriggerType, int? DaysOffset, DateOnly? FixedDate, string? MilestoneCode,
    string? BasisType, decimal? Pct, decimal? Amount, string? Component, short? GraceDays, string? DueTermText = null);
/// <param name="PenaltyPolicyId">The late-penalty policy of the payment method (ADR-089): an approved col.PenaltyPolicy of the same legal entity,
/// entity-wide or of this project; null = none (the general policy of the legal entity / project applies, if any).</param>
/// <param name="PriceFormulaCode">The price formula of the payment method (ADR-092): a formula of group PRICE_BY_PAYMENT_METHOD visible to the legal
/// entity / project; null = the quotation calculator alone prices the method (unchanged behaviour).</param>
public sealed record PaymentPlanRequest(long? ProjectId, string? PlanCode, string? PlanName, string? PlanType, DateOnly? EffectiveFrom, DateOnly? EffectiveTo,
    string? Description, IReadOnlyList<PlanLineRequest>? Lines, string? RowVersion = null, long? PenaltyPolicyId = null, string? PriceFormulaCode = null);
/// <summary>A what-if schedule for a template: a price (ex VAT), its VAT, the maintenance fee, deposits already paid and a signing date.</summary>
public sealed record SchedulePreviewRequest(decimal? NetPriceExVat, decimal? Vat, decimal? MaintenanceFee, decimal? DepositsPaid, DateOnly? SignDate);

public sealed record PaymentPlanDto(long Id, long LegalEntityId, long ProjectId, string PlanCode, string PlanName, string PlanType, int VersionNo,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Description, JsonElement? CapCheck, string Status, long? SubmittedBy, DateTime? SubmittedAt,
    long? ApprovedBy, DateTime? ApprovedAt, long? RetiredBy, DateTime? RetiredAt, string? RetireReason, long? CreatedBy, DateTime CreatedAt,
    string RowVersion, long? PenaltyPolicyId = null, string? PriceFormulaCode = null)
{
    public IReadOnlyList<PlanLine>? Lines { get; init; }
    /// <summary>The referenced price formula (ADR-092) with the version approved today for the scope, for display.</summary>
    public FormulaReference? PriceFormula { get; init; }
    /// <summary>The terms of the referenced late-penalty policy (ADR-089), for display.</summary>
    public PaymentPenaltyTerms? Penalty { get; init; }
}

/// <summary>A due-term phrase of the tenant (BQ-185): <see cref="IsDefault"/> = the built-in wording is used.</summary>
public sealed record DueTermTemplateDto(string TriggerType, string Template, string DefaultTemplate, bool IsDefault, long? CatalogueItemId,
    string? RowVersion, int SortOrder = 0);
/// <summary>Payment method settings in force for a project (BQ-185 / BQ-186).</summary>
public sealed record PaymentMethodSettingsDto(bool RequirePenaltyPolicy, int? RuleVersionNo, DateOnly? RuleEffectiveFrom,
    IReadOnlyList<DueTermTemplateDto> DueTermTemplates);

public sealed record SchedulePreviewDto(decimal NetPriceExVat, decimal Vat, decimal MaintenanceFee, decimal DepositsPaid, DateOnly SignDate,
    IReadOnlyList<ScheduleItem> Items, CapCheckResult Caps, int CapRuleVersionNo);

/// <summary>
/// M06 payment methods – "phương thức thanh toán", stored as payment plan templates (03 §2.6, 06 §3.7, ADR-089). Each line has a due term in words
/// (suggested from its trigger, editable while DRAFT) and the method may reference an approved late-penalty policy of its legal entity: checked
/// (approved, effective, same legal entity, entity-wide or this project) at submit and again at approval.
/// Payment plan templates (03 §2.6, 06 §3.7): versioned per (project, code), lines edited only in DRAFT (V107). Submitting checks the
/// template against the approved COL_PAYMENT_CAPS of the project at its effective date on a sample price (1 tỷ ex VAT, VAT 0, no fee, no
/// deposit – BQ-85): a template that already exceeds a legal ceiling is refused (PROP_PAYMENT_PLAN_CAP_EXCEEDED); the result and the rule
/// version are frozen with the version. The check is repeated on the real numbers of each contract in E2 (03 §2.6.2).
/// </summary>
public sealed class PaymentPlanService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IBusinessRules rules, IWorkflowEngine workflow, IAuditLog audit, IClock clock, IPenaltyPolicyDirectory penalties, IMilestoneDirectory milestones,
    ICatalogue catalogue, IFormulaDirectory formulas) : RepositoryBase(db)
{
    public const string Entity = "prop.PaymentPlanTemplate";
    public const string CapsRuleCode = "COL_PAYMENT_CAPS";
    /// <summary>BQ-186: per tenant (legal entity / project) settings of payment methods – {"requirePenaltyPolicy": bool}. Not configured ⇒ not required.</summary>
    public const string SettingsRuleCode = "PROP_PAYMENT_METHOD_SETTINGS";
    public const string SettingsSchema =
        """{"type":"object","required":["requirePenaltyPolicy"],"properties":{"requirePenaltyPolicy":{"type":"boolean"}}}""";
    public const decimal SampleNetPrice = 1_000_000_000m;
    public static readonly string[] PlanTypes = ["STANDARD", "FAST", "BANK_LOAN", "CUSTOM"];
    /// <summary>ADR-091 formula group whose formulas price a payment method (ADR-092).</summary>
    public const string PriceFormulaGroup = "PRICE_BY_PAYMENT_METHOD";

    public async Task<IReadOnlyList<PaymentPlanDto>> ListAsync(long projectId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanView);
        await ProjectAsync(projectId, PropertyPermissions.PaymentPlanView, ct);
        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant();
        return (await QueryAsync<Row>($"""
            {Select} WHERE ProjectId = @projectId AND IsDeleted = 0 AND (@status IS NULL OR Status = @status) ORDER BY PlanCode, VersionNo DESC;
            """, new { projectId, status })).Select(r => r.ToDto()).ToList();
    }

    public async Task<PaymentPlanDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanView);
        var row = await LoadAsync(id, PropertyPermissions.PaymentPlanView, ct);
        return row.ToDto() with
        {
            Lines = await LinesAsync(id), Penalty = await PenaltyTermsAsync(penalties, row.PenaltyPolicyId, ct),
            PriceFormula = row.PriceFormulaCode is { } fc ? await formulas.FindAsync(fc, row.LegalEntityId, row.ProjectId, Max(clock.BusinessToday, row.EffectiveFrom), ct) : null,
        };
    }

    /// <summary>Price formulas a payment method of the project may reference (ADR-092): active formulas of group PRICE_BY_PAYMENT_METHOD visible to
    /// the project, with the version approved today.</summary>
    public async Task<IReadOnlyList<FormulaReference>> PriceFormulasAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanView);
        var p = await ProjectAsync(projectId, PropertyPermissions.PaymentPlanView, ct);
        return (await formulas.ListAsync(PriceFormulaGroup, p.LegalEntityId, projectId, clock.BusinessToday, ct)).Where(f => f.ResultType == "DECIMAL").ToList();
    }

    /// <summary>
    /// The price formula a payment method may reference (ADR-092): a formula of group PRICE_BY_PAYMENT_METHOD with a DECIMAL result, visible to the
    /// legal entity / project (PROP_PAYMENT_PLAN_FORMULA_INVALID). With <paramref name="requireApprovedOn"/> (submit / approval) it must be active
    /// and have an approved version effective that day for the scope (PROP_PAYMENT_PLAN_FORMULA_NOT_APPROVED). Null code ⇒ nothing to check.
    /// </summary>
    internal static async Task<FormulaReference?> CheckPriceFormulaAsync(IFormulaDirectory formulas, string? code, long legalEntityId, long projectId,
        DateOnly asOf, bool requireApprovedOn, CancellationToken ct)
    {
        if (code is null) return null;
        var f = await formulas.FindAsync(code, legalEntityId, projectId, asOf, ct);
        if (f is null || f.GroupCode != PriceFormulaGroup || f.ResultType != "DECIMAL")
            throw new BusinessRuleException("PROP_PAYMENT_PLAN_FORMULA_INVALID",
                $"Công thức giá '{code}' không có trong nhóm \"Giá theo phương thức thanh toán\" (kết quả là số) của pháp nhân / dự án này.",
                new Dictionary<string, string[]> { ["priceFormulaCode"] = [code] });
        if (requireApprovedOn && (!f.IsActive || f.ApprovedVersionNo is null))
            throw new BusinessRuleException("PROP_PAYMENT_PLAN_FORMULA_NOT_APPROVED",
                $"Công thức giá '{f.Code}' chưa có phiên bản đã duyệt có hiệu lực ngày {asOf:dd/MM/yyyy} cho pháp nhân / dự án này (hoặc đã ngừng dùng).",
                new Dictionary<string, string[]> { ["priceFormulaCode"] = [f.Code] });
        return f;
    }

    /// <summary>The due term suggested for a line (ADR-089) – the milestone name of the project for MILESTONE. Nothing is stored.</summary>
    public async Task<string> SuggestDueTermAsync(long projectId, string? triggerType, int? daysOffset, DateOnly? fixedDate, string? milestoneCode,
        CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanView);
        await ProjectAsync(projectId, PropertyPermissions.PaymentPlanView, ct);
        var trigger = Input.OneOf(triggerType, "triggerType", [.. PaymentScheduleCalculator.Triggers]);
        var code = string.IsNullOrWhiteSpace(milestoneCode) ? null : milestoneCode.Trim().ToUpperInvariant();
        var name = code is null ? null : (await milestones.NamesAsync(projectId, [code], ct)).GetValueOrDefault(code) ?? code;
        return DueTerms.Render((await DueTermTemplatesAsync(ct)).GetValueOrDefault(trigger), trigger, daysOffset, fixedDate, name);
    }

    /// <summary>The payment method settings in force for a project (BQ-185 / BQ-186), read-only.</summary>
    public async Task<PaymentMethodSettingsDto> SettingsAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanView);
        var p = await ProjectAsync(projectId, PropertyPermissions.PaymentPlanView, ct);
        var rule = await rules.ResolveAsync(SettingsRuleCode, new RuleScope(p.LegalEntityId, projectId), clock.BusinessToday, ct);
        var templates = await catalogue.ItemsAsync(DueTerms.CatalogueType, ct: ct);
        return new PaymentMethodSettingsDto(rule is not null && RequiresPenalty(rule.ValueJson), rule?.VersionNo, rule?.EffectiveFrom,
            DueTerms.DefaultTemplates.Select(d =>
            {
                var item = templates.FirstOrDefault(i => i.Code == d.Key);
                return new DueTermTemplateDto(d.Key, item?.Label ?? d.Value, d.Value, item is null || item.Label.Trim() == d.Value, item?.Id, item?.RowVersion, item?.SortOrder ?? 0);
            }).ToList());
    }

    /// <summary>The tenant's due-term phrases (catalogue PROP_DUE_TERM_TEMPLATE, BQ-185) by trigger.</summary>
    private async Task<IReadOnlyDictionary<string, string>> DueTermTemplatesAsync(CancellationToken ct) =>
        (await catalogue.ItemsAsync(DueTerms.CatalogueType, ct: ct)).GroupBy(i => i.Code).ToDictionary(g => g.Key, g => g.First().Label, StringComparer.Ordinal);

    internal static bool RequiresPenalty(string valueJson)
    {
        using var d = JsonDocument.Parse(valueJson);
        return d.RootElement.TryGetProperty("requirePenaltyPolicy", out var v) && v.ValueKind == JsonValueKind.True;
    }

    /// <summary>
    /// BQ-186: when PROP_PAYMENT_METHOD_SETTINGS of the legal entity / project says so, a payment method without a late-penalty policy is not
    /// submitted or approved (PROP_PAYMENT_PLAN_PENALTY_REQUIRED). Not configured ⇒ not required. The rule is recorded when it decided.
    /// </summary>
    internal static async Task RequirePenaltyIfConfiguredAsync(IBusinessRules rules, string entity, long planId, long? penaltyPolicyId, long legalEntityId,
        long projectId, DateOnly day, CancellationToken ct)
    {
        if (penaltyPolicyId is not null) return;
        var rule = await rules.ResolveAsync(SettingsRuleCode, new RuleScope(legalEntityId, projectId), day, ct);
        if (rule is null || !RequiresPenalty(rule.ValueJson)) return;
        throw new BusinessRuleException("PROP_PAYMENT_PLAN_PENALTY_REQUIRED",
            "Doanh nghiệp yêu cầu phương thức thanh toán phải có chính sách phạt chậm thanh toán (PROP_PAYMENT_METHOD_SETTINGS): chọn chính sách phạt trước khi trình / duyệt.");
    }

    internal static async Task<PaymentPenaltyTerms?> PenaltyTermsAsync(IPenaltyPolicyDirectory penalties, long? policyId, CancellationToken ct) =>
        policyId is { } pid && await penalties.GetAsync(pid, ct) is { } p
            ? new PaymentPenaltyTerms(p.Id, p.PolicyName, p.VersionNo, p.Status, p.RateType, p.RatePct, p.FixedAmountPerDay, p.GraceDays, p.GraceSource,
                p.StartRule, p.CapBasis, p.CapPct, p.EffectiveFrom, p.EffectiveTo)
            : null;

    public async Task<PaymentPlanDto> CreateAsync(PaymentPlanRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanManage);
        var projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Bắt buộc.");
        var project = await ProjectAsync(projectId, PropertyPermissions.PaymentPlanManage, ct);
        var code = Input.Code(r.PlanCode, "planCode");
        var f = Fields(r);
        var lines = await WithDueTermsAsync(projectId, Lines(r.Lines), ct);
        await PenaltyPolicyAsync(f.PenaltyPolicyId, project.LegalEntityId, projectId, null, ct);
        await CheckPriceFormulaAsync(formulas, f.PriceFormulaCode, project.LegalEntityId, projectId, Max(clock.BusinessToday, f.From), false, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM prop.PaymentPlanTemplate WHERE ProjectId = @projectId AND PlanCode = @code AND IsDeleted = 0;",
                    new { projectId, code }) > 0)
                throw new ConflictException($"Mã phương thức thanh toán '{code}' đã có trong dự án; tạo phiên bản mới từ phiên bản hiện có.", "PROP_CODE_DUPLICATE");
            var newId = await InsertAsync(project.LegalEntityId, projectId, code, 1, f);
            await InsertLinesAsync(newId, lines);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { projectId, code, f, lines }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Updates a DRAFT; the lines given replace all lines (omit them to keep the current ones).</summary>
    public async Task<PaymentPlanDto> UpdateAsync(long id, PaymentPlanRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanManage);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var before = await LoadAsync(id, PropertyPermissions.PaymentPlanManage, ct);
        RequireDraft(before.Status);
        if (r.PlanCode is not null && Input.Code(r.PlanCode, "planCode") != before.PlanCode) throw ValidationException.For("planCode", "Không đổi mã phương thức thanh toán.");
        var f = Fields(r);
        var lines = r.Lines is null ? null : await WithDueTermsAsync(before.ProjectId, Lines(r.Lines), ct);
        await PenaltyPolicyAsync(f.PenaltyPolicyId, before.LegalEntityId, before.ProjectId, null, ct);
        await CheckPriceFormulaAsync(formulas, f.PriceFormulaCode, before.LegalEntityId, before.ProjectId, Max(clock.BusinessToday, f.From), false, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE prop.PaymentPlanTemplate SET PlanName = @Name, PlanType = @Type, EffectiveFrom = @From, EffectiveTo = @To, Description = @Description,
                        PenaltyPolicyId = @PenaltyPolicyId, PriceFormulaCode = @PriceFormulaCode, CapCheckJson = NULL, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND IsDeleted = 0 AND RowVersion = @rowVersion;
                    """, new { f.Name, f.Type, f.From, f.To, f.Description, f.PenaltyPolicyId, f.PriceFormulaCode, me.UserId, id, rowVersion }) == 0)
                throw new ConcurrencyConflictException();
            if (lines is not null)
            {
                await ExecAsync("DELETE FROM prop.PaymentPlanTemplateLine WHERE TemplateId = @id;", new { id });
                await InsertLinesAsync(id, lines);
            }
            await audit.WriteAsync("UPDATE", Entity, id, before: before.ToDto() with { Lines = await LinesAsync(id) }, after: new { f, lines },
                legalEntityId: before.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<PaymentPlanDto> NewVersionAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanManage);
        var src = await LoadAsync(id, PropertyPermissions.PaymentPlanManage, ct);
        var lines = await LinesAsync(id);
        var newId = await Db.InTransactionAsync(async () =>
        {
            var versions = (await QueryAsync<(int VersionNo, string Status)>("""
                SELECT VersionNo, Status FROM prop.PaymentPlanTemplate WITH (UPDLOCK, HOLDLOCK)
                WHERE ProjectId = @ProjectId AND PlanCode = @PlanCode AND IsDeleted = 0;
                """, new { src.ProjectId, src.PlanCode })).ToList();
            if (versions.Any(v => v.Status is "DRAFT" or "PENDING_APPROVAL"))
                throw new BusinessRuleException("PROP_PAYMENT_PLAN_CONFLICT", "Phương thức thanh toán này đang có một phiên bản nháp hoặc chờ duyệt.");
            var no = versions.Max(v => v.VersionNo) + 1;
            var created = await InsertAsync(src.LegalEntityId, src.ProjectId, src.PlanCode,
                no, new PlanFields(src.PlanName, src.PlanType, src.EffectiveFrom, src.EffectiveTo, src.Description, src.PenaltyPolicyId,
                    src.PriceFormulaCode));
            await InsertLinesAsync(created, lines);
            await audit.WriteAsync("CREATE_VERSION", Entity, created, after: new { fromId = id, src.PlanCode, versionNo = no }, legalEntityId: src.LegalEntityId, ct: ct);
            return created;
        }, ct: ct);
        return await GetAsync(newId, ct);
    }

    /// <summary>Cap check on the sample price, then workflow PAYMENT_PLAN_TEMPLATE. No COL_PAYMENT_CAPS ⇒ RULE_NOT_CONFIGURED (never a default).</summary>
    public async Task<PaymentPlanDto> SubmitAsync(long id, CatalogActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanManage);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var t = await LoadAsync(id, PropertyPermissions.PaymentPlanManage, ct);
        RequireDraft(t.Status);
        if (!t.RowVersion.AsSpan().SequenceEqual(rowVersion)) throw new ConcurrencyConflictException();
        var lines = await LinesAsync(id);
        PaymentScheduleCalculator.Validate(lines);
        var penalty = await PenaltyPolicyAsync(t.PenaltyPolicyId, t.LegalEntityId, t.ProjectId, Max(clock.BusinessToday, t.EffectiveFrom), ct);
        await RequirePenaltyIfConfiguredAsync(rules, Entity, id, t.PenaltyPolicyId, t.LegalEntityId, t.ProjectId, Max(clock.BusinessToday, t.EffectiveFrom), ct);
        var formula = await CheckPriceFormulaAsync(formulas, t.PriceFormulaCode, t.LegalEntityId, t.ProjectId, Max(clock.BusinessToday, t.EffectiveFrom), true, ct);
        var (preview, capRule, roundingRule) = await ScheduleAsync(t, lines, new SchedulePreviewRequest(SampleNetPrice, 0, 0, 0, t.EffectiveFrom), ct);
        var context = JsonSerializer.Serialize(new { t.PlanCode, t.VersionNo, sample = new { netPriceExVat = SampleNetPrice, vat = 0, maintenanceFee = 0, deposits = 0 } });
        var capJson = JsonSerializer.Serialize(new
        {
            sample = new { netPriceExVat = SampleNetPrice, vat = 0, maintenanceFee = 0, depositsPaid = 0 },
            rule = new { capRule.RuleCode, capRule.VersionId, capRule.VersionNo }, preview.Caps.Basis, preview.Caps.BasisAmount, preview.Caps.Limits,
            preview.Caps.Passed,
        }, JsonOptions);
        if (!preview.Caps.Passed)
            throw new BusinessRuleException("PROP_PAYMENT_PLAN_CAP_EXCEEDED", "Phương thức thanh toán vượt trần thu tiền theo quy định (COL_PAYMENT_CAPS).",
                preview.Caps.Limits.Where(l => !l.Passed).ToDictionary(l => l.Code,
                    l => new[] { $"{l.Pct.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}% > {l.MaxPct}%" }));
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM prop.PaymentPlanTemplate WITH (UPDLOCK, HOLDLOCK)
                    WHERE ProjectId = @ProjectId AND PlanCode = @PlanCode AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                    """, new { t.ProjectId, t.PlanCode }) > 0)
                throw new BusinessRuleException("PROP_PAYMENT_PLAN_CONFLICT", "Phương thức thanh toán này đang có một phiên bản chờ duyệt.");
            // CapCheckJson is written while still DRAFT (frozen by V107 from the status change on).
            if (await ExecAsync("""
                    UPDATE prop.PaymentPlanTemplate SET CapCheckJson = @capJson, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rowVersion;
                    """, new { capJson, me.UserId, id, rowVersion }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("""
                UPDATE prop.PaymentPlanTemplate SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(),
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'DRAFT';
                """, new { me.UserId, id });
            await rules.RecordEvaluationAsync(capRule, Entity, id, context, capJson, ct);
            await rules.RecordEvaluationAsync(roundingRule, Entity, id, context, JsonSerializer.Serialize(new { result = "SCHEDULED" }), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, after: new { t.PlanCode, t.VersionNo, caps = preview.Caps.Limits,
                penaltyPolicy = penalty is null ? null : new { penalty.Id, penalty.VersionNo },
                priceFormula = formula is null ? null : new { formula.Code, formula.ApprovedVersionNo } }, legalEntityId: t.LegalEntityId, ct: ct);
            await workflow.SubmitAsync(new WorkflowSubmission(PaymentPlanWorkflowHandler.Type, id,
                $"Phương thức thanh toán {t.PlanCode} – {t.PlanName} (phiên bản {t.VersionNo}, {lines.Count} đợt)", $"{t.PlanCode}-V{t.VersionNo}", null,
                t.LegalEntityId, ExcludedApproverIds: t.CreatedBy is { } c ? [c] : null), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<PaymentPlanDto> RetireAsync(long id, CatalogActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanApprove);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var reason = Input.Text(r.Reason, "reason", 1000);
        var t = await LoadAsync(id, PropertyPermissions.PaymentPlanApprove, ct);
        if (t.Status != "APPROVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ngừng áp dụng được phiên bản đã duyệt.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE prop.PaymentPlanTemplate SET Status = 'RETIRED', RetiredBy = @UserId, RetiredAt = SYSUTCDATETIME(), RetireReason = @reason,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'APPROVED' AND RowVersion = @rowVersion;
                    """, new { me.UserId, reason, id, rowVersion }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("RETIRE", Entity, id, before: new { t.Status }, after: new { Status = "RETIRED", reason }, legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Schedule and cap check of a template on given numbers (nothing stored). Defaults: the sample price, signing on the effective date.</summary>
    public async Task<SchedulePreviewDto> PreviewAsync(long id, SchedulePreviewRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanView);
        var t = await LoadAsync(id, PropertyPermissions.PaymentPlanView, ct);
        var lines = await LinesAsync(id);
        PaymentScheduleCalculator.Validate(lines);
        return (await ScheduleAsync(t, lines, r, ct)).Preview;
    }

    private async Task<(SchedulePreviewDto Preview, ResolvedRule Caps, ResolvedRule Rounding)> ScheduleAsync(Row t, IReadOnlyList<PlanLine> lines,
        SchedulePreviewRequest r, CancellationToken ct)
    {
        var sign = r.SignDate ?? t.EffectiveFrom;
        var n = r.NetPriceExVat ?? SampleNetPrice;
        decimal v = r.Vat ?? 0, m = r.MaintenanceFee ?? 0, d = r.DepositsPaid ?? 0;
        var capRule = await rules.RequireAsync(CapsRuleCode, new RuleScope(t.LegalEntityId, t.ProjectId), sign, ct);
        var roundingRule = await rules.RequireAsync(RulePricer.RoundingRuleCode, new RuleScope(t.LegalEntityId), sign, ct);
        var caps = PaymentScheduleCalculator.ParseCaps(capRule.ValueJson);
        var items = PaymentScheduleCalculator.Generate(lines, n, v, m, d, sign, PriceCalculator.ParseRounding(roundingRule.ValueJson));
        var check = PaymentScheduleCalculator.CheckCaps(items, caps, n, v, d);
        return (new SchedulePreviewDto(n, v, m, d, sign, items, check, capRule.VersionNo), capRule, roundingRule);
    }

    // ------------------------------------------------------------------ helpers

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string Select = """
        SELECT Id, LegalEntityId, ProjectId, PlanCode, PlanName, PlanType, VersionNo, EffectiveFrom, EffectiveTo, Description, CapCheckJson, Status,
               SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, RetiredBy, RetiredAt, RetireReason, CreatedBy, CreatedAt, RowVersion, PenaltyPolicyId,
               PriceFormulaCode
        FROM prop.PaymentPlanTemplate
        """;

    private sealed record PlanFields(string Name, string Type, DateOnly From, DateOnly? To, string? Description, long? PenaltyPolicyId,
        string? PriceFormulaCode);

    private static PlanFields Fields(PaymentPlanRequest r)
    {
        var from = r.EffectiveFrom ?? throw ValidationException.For("effectiveFrom", "Bắt buộc.");
        Input.Period(from, r.EffectiveTo);
        return new PlanFields(Input.Text(r.PlanName, "planName", 255), Input.OneOf(r.PlanType, "planType", PlanTypes), from, r.EffectiveTo,
            Input.Optional(r.Description, "description", 2000), r.PenaltyPolicyId,
            string.IsNullOrWhiteSpace(r.PriceFormulaCode) ? null : Input.Code(r.PriceFormulaCode, "priceFormulaCode"));
    }

    private static IReadOnlyList<PlanLine> Lines(IReadOnlyList<PlanLineRequest>? input)
    {
        if (input is null) throw ValidationException.For("lines", "Bắt buộc.");
        var lines = input.Select(l => new PlanLine(l.SeqNo, (l.LineName ?? "").Trim(), (l.TriggerType ?? "").Trim().ToUpperInvariant(), l.DaysOffset,
            l.FixedDate, string.IsNullOrWhiteSpace(l.MilestoneCode) ? null : l.MilestoneCode.Trim().ToUpperInvariant(), (l.BasisType ?? "").Trim().ToUpperInvariant(),
            l.Pct, l.Amount, string.IsNullOrWhiteSpace(l.Component) ? "PRINCIPAL" : l.Component.Trim().ToUpperInvariant(), l.GraceDays ?? 0,
            string.IsNullOrWhiteSpace(l.DueTermText) ? null : l.DueTermText.Trim())).ToList();
        PaymentScheduleCalculator.Validate(lines);
        return lines;
    }

    /// <summary>Blank due terms get the suggestion for their trigger (milestone names of the project), so every stored line has its wording.</summary>
    private async Task<IReadOnlyList<PlanLine>> WithDueTermsAsync(long projectId, IReadOnlyList<PlanLine> lines, CancellationToken ct)
    {
        var codes = lines.Where(l => l.DueTermText is null && l.MilestoneCode is not null).Select(l => l.MilestoneCode!).Distinct().ToList();
        var names = codes.Count == 0 ? new Dictionary<string, string>() : await milestones.NamesAsync(projectId, codes, ct);
        var templates = lines.Any(l => l.DueTermText is null) ? await DueTermTemplatesAsync(ct) : new Dictionary<string, string>();
        return lines.Select(l => l.DueTermText is not null ? l
            : l with { DueTermText = DueTerms.Render(templates.GetValueOrDefault(l.TriggerType), l.TriggerType, l.DaysOffset, l.FixedDate,
                l.MilestoneCode is { } c ? names.GetValueOrDefault(c) ?? c : null) })
            .ToList();
    }

    /// <summary>
    /// The penalty policy a payment method may reference (ADR-089): same legal entity, entity-wide or this project; when <paramref name="effectiveOn"/>
    /// is given (submit / approval) also APPROVED and effective on that day. Null id ⇒ nothing to check.
    /// </summary>
    internal static async Task<PenaltyPolicyInfo?> CheckPenaltyPolicyAsync(IPenaltyPolicyDirectory penalties, long? policyId, long legalEntityId,
        long projectId, DateOnly? effectiveOn, CancellationToken ct)
    {
        if (policyId is not { } pid) return null;
        var p = await penalties.GetAsync(pid, ct);
        if (p is null || p.LegalEntityId != legalEntityId || p.ProjectId is { } pp && pp != projectId)
            throw new BusinessRuleException("PROP_PAYMENT_PLAN_PENALTY_INVALID",
                "Chính sách phạt chậm thanh toán phải cùng pháp nhân, áp dụng toàn pháp nhân hoặc đúng dự án của phương thức thanh toán.");
        if (effectiveOn is { } day && (p.Status != "APPROVED" || !p.EffectiveOn(day)))
            throw new BusinessRuleException("PROP_PAYMENT_PLAN_PENALTY_NOT_APPROVED",
                $"Chính sách phạt '{p.PolicyName}' (phiên bản {p.VersionNo}) phải đã duyệt và đang hiệu lực ngày {day:dd/MM/yyyy}.");
        return p;
    }

    private Task<PenaltyPolicyInfo?> PenaltyPolicyAsync(long? policyId, long legalEntityId, long projectId, DateOnly? effectiveOn, CancellationToken ct) =>
        CheckPenaltyPolicyAsync(penalties, policyId, legalEntityId, projectId, effectiveOn, ct);

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private async Task<long> InsertAsync(long legalEntityId, long projectId, string code, int versionNo, PlanFields f)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT prop.PaymentPlanTemplate (TenantId, LegalEntityId, ProjectId, PlanCode, PlanName, PlanType, VersionNo, EffectiveFrom, EffectiveTo,
                    Description, PenaltyPolicyId, PriceFormulaCode, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @legalEntityId, @projectId, @code, @Name, @Type, @versionNo, @From, @To, @Description, @PenaltyPolicyId, @PriceFormulaCode,
                    @UserId);
                """, new { me.TenantId, legalEntityId, projectId, code, f.Name, f.Type, versionNo, f.From, f.To, f.Description, f.PenaltyPolicyId,
                    f.PriceFormulaCode, me.UserId });
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Phiên bản phương thức thanh toán đã tồn tại.", "PROP_PAYMENT_PLAN_CONFLICT");
        }
    }

    private async Task InsertLinesAsync(long templateId, IEnumerable<PlanLine> lines)
    {
        foreach (var l in lines)
            await ExecAsync("""
                INSERT prop.PaymentPlanTemplateLine (TenantId, TemplateId, SeqNo, LineName, TriggerType, DaysOffset, FixedDate, MilestoneCode, BasisType, Pct,
                    Amount, Component, GraceDays, DueTermText, CreatedBy)
                VALUES (@TenantId, @templateId, @SeqNo, @LineName, @TriggerType, @DaysOffset, @FixedDate, @MilestoneCode, @BasisType, @Pct, @Amount,
                    @Component, @GraceDays, @DueTermText, @UserId);
                """, new
            {
                me.TenantId, templateId, l.SeqNo, l.LineName, l.TriggerType, l.DaysOffset, l.FixedDate, l.MilestoneCode, l.BasisType, l.Pct, l.Amount,
                l.Component, l.GraceDays, l.DueTermText, me.UserId,
            });
    }

    private async Task<IReadOnlyList<PlanLine>> LinesAsync(long id) =>
        (await QueryAsync<PlanLine>("""
            SELECT SeqNo, LineName, TriggerType, DaysOffset, FixedDate, MilestoneCode, BasisType, Pct, Amount, Component, GraceDays, DueTermText
            FROM prop.PaymentPlanTemplateLine WHERE TemplateId = @id ORDER BY SeqNo;
            """, new { id })).ToList();

    private static void RequireDraft(string status)
    {
        if (status != "DRAFT")
            throw new BusinessRuleException("PROP_PAYMENT_PLAN_NOT_DRAFT", "Chỉ sửa được phiên bản nháp; phiên bản đã trình/duyệt không đổi.");
    }

    private async Task<ProjectInfo> ProjectAsync(long projectId, string permission, CancellationToken ct)
    {
        var p = await projects.GetProjectAsync(projectId, ct);
        if (p is null || !(await access.ForPermissionAsync(permission, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        return p;
    }

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var row = await FirstAsync<Row>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Phương thức thanh toán", id);
        return row;
    }

    internal sealed record Row(long Id, long LegalEntityId, long ProjectId, string PlanCode, string PlanName, string PlanType, int VersionNo,
        DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Description, string? CapCheckJson, string Status, long? SubmittedBy, DateTime? SubmittedAt,
        long? ApprovedBy, DateTime? ApprovedAt, long? RetiredBy, DateTime? RetiredAt, string? RetireReason, long? CreatedBy, DateTime CreatedAt,
        byte[] RowVersion, long? PenaltyPolicyId, string? PriceFormulaCode)
    {
        public PaymentPlanDto ToDto() => new(Id, LegalEntityId, ProjectId, PlanCode, PlanName, PlanType, VersionNo, EffectiveFrom, EffectiveTo, Description,
            CapCheckJson is null ? null : Parse(CapCheckJson), Status, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, RetiredBy, RetiredAt, RetireReason,
            CreatedBy, CreatedAt, Convert.ToBase64String(RowVersion), PenaltyPolicyId, PriceFormulaCode);

        private static JsonElement Parse(string s)
        {
            using var d = JsonDocument.Parse(s);
            return d.RootElement.Clone();
        }
    }
}
