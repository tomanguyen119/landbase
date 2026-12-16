using System.Text.Json;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Property;

public sealed record PlanLineRequest(short SeqNo, string? LineName, string? TriggerType, int? DaysOffset, DateOnly? FixedDate, string? MilestoneCode,
    string? BasisType, decimal? Pct, decimal? Amount, string? Component, short? GraceDays);
public sealed record PaymentPlanRequest(long? ProjectId, string? PlanCode, string? PlanName, string? PlanType, DateOnly? EffectiveFrom, DateOnly? EffectiveTo,
    string? Description, IReadOnlyList<PlanLineRequest>? Lines, string? RowVersion = null);
/// <summary>A what-if schedule for a template: a price (ex VAT), its VAT, the maintenance fee, deposits already paid and a signing date.</summary>
public sealed record SchedulePreviewRequest(decimal? NetPriceExVat, decimal? Vat, decimal? MaintenanceFee, decimal? DepositsPaid, DateOnly? SignDate);

public sealed record PaymentPlanDto(long Id, long LegalEntityId, long ProjectId, string PlanCode, string PlanName, string PlanType, int VersionNo,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Description, JsonElement? CapCheck, string Status, long? SubmittedBy, DateTime? SubmittedAt,
    long? ApprovedBy, DateTime? ApprovedAt, long? RetiredBy, DateTime? RetiredAt, string? RetireReason, long? CreatedBy, DateTime CreatedAt,
    string RowVersion)
{
    public IReadOnlyList<PlanLine>? Lines { get; init; }
}

public sealed record SchedulePreviewDto(decimal NetPriceExVat, decimal Vat, decimal MaintenanceFee, decimal DepositsPaid, DateOnly SignDate,
    IReadOnlyList<ScheduleItem> Items, CapCheckResult Caps, int CapRuleVersionNo);

/// <summary>
/// M06 payment plan templates (03 §2.6, 06 §3.7): versioned per (project, code), lines edited only in DRAFT (V107). Submitting checks the
/// template against the approved COL_PAYMENT_CAPS of the project at its effective date on a sample price (1 tỷ ex VAT, VAT 0, no fee, no
/// deposit – BQ-85): a template that already exceeds a legal ceiling is refused (PROP_PAYMENT_PLAN_CAP_EXCEEDED); the result and the rule
/// version are frozen with the version. The check is repeated on the real numbers of each contract in E2 (03 §2.6.2).
/// </summary>
public sealed class PaymentPlanService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IBusinessRules rules, IWorkflowEngine workflow, IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "prop.PaymentPlanTemplate";
    public const string CapsRuleCode = "COL_PAYMENT_CAPS";
    public const decimal SampleNetPrice = 1_000_000_000m;
    public static readonly string[] PlanTypes = ["STANDARD", "FAST", "BANK_LOAN", "CUSTOM"];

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
        return row.ToDto() with { Lines = await LinesAsync(id) };
    }

    public async Task<PaymentPlanDto> CreateAsync(PaymentPlanRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.PaymentPlanManage);
        var projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Bắt buộc.");
        var project = await ProjectAsync(projectId, PropertyPermissions.PaymentPlanManage, ct);
        var code = Input.Code(r.PlanCode, "planCode");
        var f = Fields(r);
        var lines = Lines(r.Lines);
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM prop.PaymentPlanTemplate WHERE ProjectId = @projectId AND PlanCode = @code AND IsDeleted = 0;",
                    new { projectId, code }) > 0)
                throw new ConflictException($"Mã mẫu lịch '{code}' đã có trong dự án; tạo phiên bản mới từ phiên bản hiện có.", "PROP_CODE_DUPLICATE");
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
        if (r.PlanCode is not null && Input.Code(r.PlanCode, "planCode") != before.PlanCode) throw ValidationException.For("planCode", "Không đổi mã mẫu lịch.");
        var f = Fields(r);
        var lines = r.Lines is null ? null : Lines(r.Lines);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE prop.PaymentPlanTemplate SET PlanName = @Name, PlanType = @Type, EffectiveFrom = @From, EffectiveTo = @To, Description = @Description,
                        CapCheckJson = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND IsDeleted = 0 AND RowVersion = @rowVersion;
                    """, new { f.Name, f.Type, f.From, f.To, f.Description, me.UserId, id, rowVersion }) == 0)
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
                throw new BusinessRuleException("PROP_PAYMENT_PLAN_CONFLICT", "Mẫu lịch này đang có một phiên bản nháp hoặc chờ duyệt.");
            var no = versions.Max(v => v.VersionNo) + 1;
            var created = await InsertAsync(src.LegalEntityId, src.ProjectId, src.PlanCode,
                no, new PlanFields(src.PlanName, src.PlanType, src.EffectiveFrom, src.EffectiveTo, src.Description));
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
        var (preview, capRule, roundingRule) = await ScheduleAsync(t, lines, new SchedulePreviewRequest(SampleNetPrice, 0, 0, 0, t.EffectiveFrom), ct);
        var context = JsonSerializer.Serialize(new { t.PlanCode, t.VersionNo, sample = new { netPriceExVat = SampleNetPrice, vat = 0, maintenanceFee = 0, deposits = 0 } });
        var capJson = JsonSerializer.Serialize(new
        {
            sample = new { netPriceExVat = SampleNetPrice, vat = 0, maintenanceFee = 0, depositsPaid = 0 },
            rule = new { capRule.RuleCode, capRule.VersionId, capRule.VersionNo }, preview.Caps.Basis, preview.Caps.BasisAmount, preview.Caps.Limits,
            preview.Caps.Passed,
        }, JsonOptions);
        if (!preview.Caps.Passed)
            throw new BusinessRuleException("PROP_PAYMENT_PLAN_CAP_EXCEEDED", "Mẫu lịch vượt trần thu tiền theo quy định (COL_PAYMENT_CAPS).",
                preview.Caps.Limits.Where(l => !l.Passed).ToDictionary(l => l.Code,
                    l => new[] { $"{l.Pct.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}% > {l.MaxPct}%" }));
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM prop.PaymentPlanTemplate WITH (UPDLOCK, HOLDLOCK)
                    WHERE ProjectId = @ProjectId AND PlanCode = @PlanCode AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                    """, new { t.ProjectId, t.PlanCode }) > 0)
                throw new BusinessRuleException("PROP_PAYMENT_PLAN_CONFLICT", "Mẫu lịch này đang có một phiên bản chờ duyệt.");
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
            await audit.WriteAsync("SUBMIT", Entity, id, after: new { t.PlanCode, t.VersionNo, caps = preview.Caps.Limits }, legalEntityId: t.LegalEntityId, ct: ct);
            await workflow.SubmitAsync(new WorkflowSubmission(PaymentPlanWorkflowHandler.Type, id,
                $"Mẫu lịch thanh toán {t.PlanCode} – {t.PlanName} (phiên bản {t.VersionNo}, {lines.Count} đợt)", $"{t.PlanCode}-V{t.VersionNo}", null,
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
               SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, RetiredBy, RetiredAt, RetireReason, CreatedBy, CreatedAt, RowVersion
        FROM prop.PaymentPlanTemplate
        """;

    private sealed record PlanFields(string Name, string Type, DateOnly From, DateOnly? To, string? Description);

    private static PlanFields Fields(PaymentPlanRequest r)
    {
        var from = r.EffectiveFrom ?? throw ValidationException.For("effectiveFrom", "Bắt buộc.");
        Input.Period(from, r.EffectiveTo);
        return new PlanFields(Input.Text(r.PlanName, "planName", 255), Input.OneOf(r.PlanType, "planType", PlanTypes), from, r.EffectiveTo,
            Input.Optional(r.Description, "description", 2000));
    }

    private static IReadOnlyList<PlanLine> Lines(IReadOnlyList<PlanLineRequest>? input)
    {
        if (input is null) throw ValidationException.For("lines", "Bắt buộc.");
        var lines = input.Select(l => new PlanLine(l.SeqNo, (l.LineName ?? "").Trim(), (l.TriggerType ?? "").Trim().ToUpperInvariant(), l.DaysOffset,
            l.FixedDate, string.IsNullOrWhiteSpace(l.MilestoneCode) ? null : l.MilestoneCode.Trim().ToUpperInvariant(), (l.BasisType ?? "").Trim().ToUpperInvariant(),
            l.Pct, l.Amount, string.IsNullOrWhiteSpace(l.Component) ? "PRINCIPAL" : l.Component.Trim().ToUpperInvariant(), l.GraceDays ?? 0)).ToList();
        PaymentScheduleCalculator.Validate(lines);
        return lines;
    }

    private async Task<long> InsertAsync(long legalEntityId, long projectId, string code, int versionNo, PlanFields f)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT prop.PaymentPlanTemplate (TenantId, LegalEntityId, ProjectId, PlanCode, PlanName, PlanType, VersionNo, EffectiveFrom, EffectiveTo,
                    Description, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @legalEntityId, @projectId, @code, @Name, @Type, @versionNo, @From, @To, @Description, @UserId);
                """, new { me.TenantId, legalEntityId, projectId, code, f.Name, f.Type, versionNo, f.From, f.To, f.Description, me.UserId });
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Phiên bản mẫu lịch đã tồn tại.", "PROP_PAYMENT_PLAN_CONFLICT");
        }
    }

    private async Task InsertLinesAsync(long templateId, IEnumerable<PlanLine> lines)
    {
        foreach (var l in lines)
            await ExecAsync("""
                INSERT prop.PaymentPlanTemplateLine (TenantId, TemplateId, SeqNo, LineName, TriggerType, DaysOffset, FixedDate, MilestoneCode, BasisType, Pct,
                    Amount, Component, GraceDays, CreatedBy)
                VALUES (@TenantId, @templateId, @SeqNo, @LineName, @TriggerType, @DaysOffset, @FixedDate, @MilestoneCode, @BasisType, @Pct, @Amount,
                    @Component, @GraceDays, @UserId);
                """, new
            {
                me.TenantId, templateId, l.SeqNo, l.LineName, l.TriggerType, l.DaysOffset, l.FixedDate, l.MilestoneCode, l.BasisType, l.Pct, l.Amount,
                l.Component, l.GraceDays, me.UserId,
            });
    }

    private async Task<IReadOnlyList<PlanLine>> LinesAsync(long id) =>
        (await QueryAsync<PlanLine>("""
            SELECT SeqNo, LineName, TriggerType, DaysOffset, FixedDate, MilestoneCode, BasisType, Pct, Amount, Component, GraceDays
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
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Mẫu lịch thanh toán", id);
        return row;
    }

    internal sealed record Row(long Id, long LegalEntityId, long ProjectId, string PlanCode, string PlanName, string PlanType, int VersionNo,
        DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Description, string? CapCheckJson, string Status, long? SubmittedBy, DateTime? SubmittedAt,
        long? ApprovedBy, DateTime? ApprovedAt, long? RetiredBy, DateTime? RetiredAt, string? RetireReason, long? CreatedBy, DateTime CreatedAt,
        byte[] RowVersion)
    {
        public PaymentPlanDto ToDto() => new(Id, LegalEntityId, ProjectId, PlanCode, PlanName, PlanType, VersionNo, EffectiveFrom, EffectiveTo, Description,
            CapCheckJson is null ? null : Parse(CapCheckJson), Status, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, RetiredBy, RetiredAt, RetireReason,
            CreatedBy, CreatedAt, Convert.ToBase64String(RowVersion));

        private static JsonElement Parse(string s)
        {
            using var d = JsonDocument.Parse(s);
            return d.RootElement.Clone();
        }
    }
}
