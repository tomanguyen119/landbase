using System.Data;
using System.Text.RegularExpressions;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

public sealed record PenaltyPolicyRequest(long? LegalEntityId, long? ProjectId, string? PolicyName, string? RateType, decimal? RatePct,
    decimal? FixedAmountPerDay, int? GraceDays, string? GraceSource, string? StartRule, string? CapBasis, decimal? CapPct, IReadOnlyList<string>? Components,
    string? ContractTemplateCode, string? ClauseReference, string? LegalReference, DateOnly? EffectiveFrom, DateOnly? EffectiveTo, string? Note,
    decimal? ContractPenaltyPct = null);

public sealed record PenaltyPolicyDto(long Id, long LegalEntityId, long? ProjectId, string PolicyName, int VersionNo, string RateType, decimal? RatePct,
    decimal? FixedAmountPerDay, short GraceDays, string GraceSource, string StartRule, string CapBasis, decimal? CapPct, string Components,
    string? ContractTemplateCode, string? ClauseReference, string? LegalReference, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Status,
    long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? Note,
    decimal? ContractPenaltyPct);

/// <summary>A national legal limit as shown next to the policy form (ADR-095).</summary>
public sealed record LegalLimitDto(string LimitCode, string LimitName, decimal ValuePct, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string LegalReference);
public sealed record PenaltyLimitsDto(LegalLimitDto? LateInterestMax, LegalLimitDto? LateInterestUnagreed, LegalLimitDto? CommercialPenaltyMax,
    LatePenaltySettings Settings);

/// <summary>
/// Late-payment penalty policies (ADR-082, BQ-18 open). There is NO default policy: without an approved one nothing is calculated. A version is
/// drafted per legal entity (optionally one project), submitted to workflow LATE_PENALTY_POLICY and approved by someone other than its author;
/// once submitted its terms are frozen (trigger V145). A later approved version of the same scope closes an older open-ended one the day before
/// it starts; any other overlap is refused. Compounding cannot be configured: the basis is always the installment's overdue principal.
/// ADR-095 (BQ-175): late interest (RateType; NONE = none) and a one-time contract penalty (ContractPenaltyPct, % of the obligation still unpaid at
/// the end of the grace) are two separate parts of a policy. Late interest above the legal ceiling in force over the policy's validity
/// (core.LegalLimit LATE_INTEREST_AGREED_MAX_PCT_YEAR, 20 %/year today) is refused at drafting, submission and approval; a fixed amount per day
/// is limited day by day by the calculator. A contract penalty above the commercial limit (8 %) is only flagged. Components DEPOSIT /
/// MAINTENANCE_FEE need COL_LATE_PENALTY_SETTINGS to allow them (default: not allowed).
/// </summary>
public sealed partial class PenaltyPolicyService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects,
    IProjectAccess access, IWorkflowEngine workflow, IAuditLog audit, IBusinessRules rules, ILegalLimits limits, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "col.PenaltyPolicy";
    public static readonly string[] RateTypes = ["PCT_PER_DAY", "PCT_PER_YEAR_ACT365", "FIXED_PER_DAY", "NONE"];
    public static readonly string[] GraceSources = ["POLICY", "INSTALLMENT"];
    public static readonly string[] StartRules = ["AFTER_DUE", "AFTER_GRACE"];
    public static readonly string[] CapBases = ["NONE", "PCT_OF_OVERDUE", "PCT_OF_CONTRACT_VALUE"];
    /// <summary>Installment components a policy may cover. LATE_INTEREST never (no penalty on penalty).</summary>
    public static readonly string[] Components = ["DEPOSIT", "PRINCIPAL", "MAINTENANCE_FEE", "CERTIFICATE_FEE", "OTHER"];

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.\\-]{0,49}$")] private static partial Regex CodePattern();

    internal const string Select = """
        SELECT Id, LegalEntityId, ProjectId, PolicyName, VersionNo, RateType, RatePct, FixedAmountPerDay, GraceDays, GraceSource, StartRule, CapBasis, CapPct,
               Components, ContractTemplateCode, ClauseReference, LegalReference, EffectiveFrom, EffectiveTo, Status, CreatedBy, CreatedAt, SubmittedBy,
               SubmittedAt, ApprovedBy, ApprovedAt, Note, ContractPenaltyPct
        FROM col.PenaltyPolicy
        """;

    public async Task<IReadOnlyList<PenaltyPolicyDto>> ListAsync(long? projectId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyView);
        var scope = await access.ForPermissionAsync(CollectionPermissions.PenaltyView, ct);
        return (await QueryAsync<PenaltyPolicyDto>($"""
            {Select}
            WHERE IsDeleted = 0 AND (@projectId IS NULL OR ProjectId = @projectId OR ProjectId IS NULL)
              AND (@status IS NULL OR Status = @status) AND (ProjectId IS NULL OR @all = 1 OR ProjectId IN @ids)
            ORDER BY LegalEntityId, ProjectId, VersionNo DESC;
            """, new { projectId, status = Input.OptionalOneOf(status, "status", ["DRAFT", "PENDING_APPROVAL", "APPROVED", "REJECTED", "RETIRED"]),
                all = scope.All, ids = scope.ProjectIds.DefaultIfEmpty(-1).ToArray() })).ToList();
    }

    public async Task<PenaltyPolicyDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyView);
        return await LoadAsync(id, CollectionPermissions.PenaltyView, ct);
    }

    public async Task<PenaltyPolicyDto> CreateDraftAsync(PenaltyPolicyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyPolicyManage);
        long le;
        if (r.ProjectId is { } projectId)
        {
            var project = await projects.GetProjectAsync(projectId, ct);
            if (project is null || !(await access.ForPermissionAsync(CollectionPermissions.PenaltyPolicyManage, ct)).Allows(projectId))
                throw new NotFoundException("Dự án", projectId);
            le = project.LegalEntityId;
        }
        else if (r.LegalEntityId is { } requested)
            le = me.LegalEntityIds.Contains(requested) ? requested : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.");
        else le = me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn dự án hoặc pháp nhân.");

        var name = Input.Text(r.PolicyName, "policyName", 200);
        var rateType = Input.OneOf(r.RateType, "rateType", RateTypes);
        decimal? rate = null, fixedAmount = null;
        decimal? contractPenalty = null;
        if (r.ContractPenaltyPct is { } cp)
            contractPenalty = cp is > 0 and <= 100 && decimal.Round(cp, 4) == cp ? cp
                : throw ValidationException.For("contractPenaltyPct", "Tỷ lệ phạt vi phạm (%) lớn hơn 0, tối đa 100, tối đa 4 chữ số thập phân.");
        if (rateType == "NONE")
        {
            if (contractPenalty is null)
                throw ValidationException.For("contractPenaltyPct", "Không tính lãi chậm trả thì phải có phạt vi phạm hợp đồng.");
        }
        else if (rateType == "FIXED_PER_DAY")
            fixedAmount = r.FixedAmountPerDay is > 0 and < 1_000_000_000_000m ? Math.Round(r.FixedAmountPerDay.Value, 0)
                : throw ValidationException.For("fixedAmountPerDay", "Số tiền mỗi ngày phải lớn hơn 0.");
        else
            rate = r.RatePct is > 0 and <= 100 && decimal.Round(r.RatePct.Value, 4) == r.RatePct.Value ? r.RatePct
                : throw ValidationException.For("ratePct", "Tỷ lệ (%) lớn hơn 0, tối đa 100, tối đa 4 chữ số thập phân.");
        var grace = r.GraceDays ?? 0;
        if (grace is < 0 or > 365) throw ValidationException.For("graceDays", "Từ 0 đến 365 ngày.");
        // ADR-095: grace comes from the installment (the contract) by default; the policy's days are the default when the schedule is built.
        var graceSource = string.IsNullOrWhiteSpace(r.GraceSource) ? "INSTALLMENT" : Input.OneOf(r.GraceSource, "graceSource", GraceSources);
        var startRule = Input.OneOf(r.StartRule, "startRule", StartRules);
        var capBasis = string.IsNullOrWhiteSpace(r.CapBasis) ? "NONE" : Input.OneOf(r.CapBasis, "capBasis", CapBases);
        decimal? capPct = null;
        if (capBasis != "NONE")
            capPct = r.CapPct is > 0 and <= 100 ? r.CapPct : throw ValidationException.For("capPct", "Trần (%) lớn hơn 0, tối đa 100.");
        var components = (r.Components is { Count: > 0 } c ? c : ["PRINCIPAL"]).Select(x => Input.OneOf(x, "components", Components)).Distinct().OrderBy(x => x).ToList();
        string? template = null;
        if (!string.IsNullOrWhiteSpace(r.ContractTemplateCode))
        {
            template = r.ContractTemplateCode.Trim().ToUpperInvariant();
            if (!CodePattern().IsMatch(template)) throw ValidationException.For("contractTemplateCode", "Mã mẫu hợp đồng không hợp lệ.");
        }
        var from = r.EffectiveFrom ?? throw ValidationException.For("effectiveFrom", "Bắt buộc nhập ngày hiệu lực.");
        if (r.EffectiveTo is { } to && to < from) throw ValidationException.For("effectiveTo", "Ngày hết hiệu lực phải ≥ ngày hiệu lực.");
        var clause = Input.Optional(r.ClauseReference, "clauseReference", 500);
        var legal = Input.Optional(r.LegalReference, "legalReference", 500);
        var note = Input.Optional(r.Note, "note", 1000);
        var legalCap = await EnsureWithinLegalCapAsync(rateType, rate, from, r.EffectiveTo, ct);
        await EnsureComponentsAllowedAsync(components, le, r.ProjectId, ct);

        var id = await Db.InTransactionAsync(async () =>
        {
            var versionNo = await ScalarAsync<int>("""
                SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM col.PenaltyPolicy WITH (UPDLOCK, HOLDLOCK)
                WHERE LegalEntityId = @le AND ((ProjectId IS NULL AND @ProjectId IS NULL) OR ProjectId = @ProjectId);
                """, new { le, r.ProjectId });
            var newId = await ScalarAsync<long>("""
                DECLARE @ids TABLE (Id bigint);
                INSERT INTO col.PenaltyPolicy (TenantId, LegalEntityId, ProjectId, PolicyName, VersionNo, RateType, RatePct, FixedAmountPerDay, GraceDays,
                    GraceSource, StartRule, CapBasis, CapPct, Components, ContractTemplateCode, ClauseReference, LegalReference, EffectiveFrom, EffectiveTo,
                    Status, Note, CreatedBy, ContractPenaltyPct)
                OUTPUT inserted.Id INTO @ids
                VALUES (@TenantId, @le, @ProjectId, @name, @versionNo, @rateType, @rate, @fixedAmount, @grace, @graceSource, @startRule, @capBasis, @capPct,
                    @components, @template, @clause, @legal, @from, @EffectiveTo, 'DRAFT', @note, @UserId, @contractPenalty);
                SELECT Id FROM @ids;
                """, new { me.TenantId, le, r.ProjectId, name, versionNo, rateType, rate, fixedAmount, grace, graceSource, startRule, capBasis, capPct,
                    components = string.Join(',', components), template, clause, legal, from, r.EffectiveTo, note, me.UserId, contractPenalty });
            await audit.WriteAsync("CREATE", Entity, newId, after: new { name, versionNo, rateType, rate, fixedAmount, grace, graceSource, startRule, capBasis,
                capPct, components, template, from, r.EffectiveTo, contractPenalty,
                legalCap = legalCap is null ? null : new { legalCap.LimitCode, legalCap.ValuePct, legalCap.EffectiveFrom, legalCap.LegalReference } },
                legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await LoadAsync(id, CollectionPermissions.PenaltyView, ct);
    }

    /// <summary>DRAFT → PENDING_APPROVAL and workflow LATE_PENALTY_POLICY (the author is excluded from approving). No workflow ⇒ WF_NOT_CONFIGURED.</summary>
    public async Task<PenaltyPolicyDto> SubmitAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyPolicyManage);
        var p = await LoadAsync(id, CollectionPermissions.PenaltyPolicyManage, ct);
        if (p.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ gửi duyệt được chính sách ở trạng thái Nháp.");
        await EnsureWithinLegalCapAsync(p.RateType, p.RatePct, p.EffectiveFrom, p.EffectiveTo, ct);
        await EnsureComponentsAllowedAsync(p.Components.Split(','), p.LegalEntityId, p.ProjectId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE col.PenaltyPolicy SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                           UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND IsDeleted = 0;
                    """, new { me.UserId, id }) == 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ gửi duyệt được chính sách ở trạng thái Nháp.");
            await workflow.SubmitAsync(new WorkflowSubmission(PenaltyPolicyWorkflow.Type, id, $"Chính sách phạt chậm thanh toán {p.PolicyName} – phiên bản {p.VersionNo}",
                $"PHAT#{p.VersionNo}", null, p.LegalEntityId, PenaltyPolicyWorkflow.Standard, p.CreatedBy is { } c ? [c] : []), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { p.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadAsync(id, CollectionPermissions.PenaltyView, ct);
    }

    /// <summary>APPROVED → RETIRED (stops applying to installments whose accrual has not started under it). A decision of an approver.</summary>
    public async Task<PenaltyPolicyDto> RetireAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyPolicyApprove);
        var p = await LoadAsync(id, CollectionPermissions.PenaltyPolicyApprove, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE col.PenaltyPolicy SET Status = 'RETIRED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'APPROVED' AND IsDeleted = 0;
                    """, new { me.UserId, id }) == 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ngưng được chính sách đã duyệt.");
            await audit.WriteAsync("RETIRE", Entity, id, before: new { p.Status }, after: new { Status = "RETIRED" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadAsync(id, CollectionPermissions.PenaltyView, ct);
    }

    /// <summary>The legal limits and the business's late-penalty settings in force today (shown beside the policy form and the preview).</summary>
    public async Task<PenaltyLimitsDto> LimitsAsync(long? projectId, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyView);
        var today = clock.BusinessToday;
        long? le = me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : null;
        if (projectId is { } pid)
        {
            var project = await projects.GetProjectAsync(pid, ct);
            if (project is null || !(await access.ForPermissionAsync(CollectionPermissions.PenaltyView, ct)).Allows(pid)) throw new NotFoundException("Dự án", pid);
            le = project.LegalEntityId;
        }
        static LegalLimitDto? Dto(LegalLimitValue? v) => v is null ? null : new(v.LimitCode, v.LimitName, v.ValuePct, v.EffectiveFrom, v.EffectiveTo, v.LegalReference);
        var settings = le is null ? LatePenaltySettings.Default
            : LatePenaltySettings.From(await rules.ResolveAsync(LatePenaltySettings.RuleCode, new RuleScope(le, projectId), today, ct));
        return new PenaltyLimitsDto(Dto(await limits.OnAsync(LegalLimitCodes.LateInterestAgreedMaxPctYear, today, ct)),
            Dto(await limits.OnAsync(LegalLimitCodes.LateInterestUnagreedPctYear, today, ct)),
            Dto(await limits.OnAsync(LegalLimitCodes.CommercialPenaltyMaxPct, today, ct)), settings);
    }

    /// <summary>ADR-095: late interest per year must not exceed the legal ceiling of any limit version overlapping the policy's validity.</summary>
    internal static async Task<LegalLimitValue?> EnsureWithinLegalCapAsync(ILegalLimits limits, string rateType, decimal? ratePct, DateOnly from, DateOnly? to,
        CancellationToken ct)
    {
        var annual = PenaltyCalculator.AnnualPct(rateType, ratePct);
        var caps = await limits.OverlappingAsync(LegalLimitCodes.LateInterestAgreedMaxPctYear, from, to, ct);
        if (caps.Count == 0) return null;
        var lowest = caps.MinBy(c => c.ValuePct)!;
        if (annual is { } a && a > lowest.ValuePct)
            throw new BusinessRuleException("COL_LATE_INTEREST_ABOVE_LEGAL_CAP",
                $"Lãi chậm trả quy đổi {a:0.####}%/năm vượt trần {lowest.ValuePct:0.####}%/năm ({lowest.LegalReference}, hiệu lực từ " +
                $"{lowest.EffectiveFrom:dd/MM/yyyy}). Giảm tỷ lệ hoặc tách phần vượt thành phạt vi phạm hợp đồng.");
        return lowest;
    }

    private Task<LegalLimitValue?> EnsureWithinLegalCapAsync(string rateType, decimal? ratePct, DateOnly from, DateOnly? to, CancellationToken ct) =>
        EnsureWithinLegalCapAsync(limits, rateType, ratePct, from, to, ct);

    /// <summary>ADR-095: DEPOSIT / MAINTENANCE_FEE only when COL_LATE_PENALTY_SETTINGS allows them (default: not allowed).</summary>
    private async Task EnsureComponentsAllowedAsync(IEnumerable<string> components, long le, long? projectId, CancellationToken ct)
    {
        var settings = LatePenaltySettings.From(await rules.ResolveAsync(LatePenaltySettings.RuleCode, new RuleScope(le, projectId), clock.BusinessToday, ct));
        var list = components.ToList();
        if (list.Contains("DEPOSIT") && !settings.AllowDepositComponent)
            throw new BusinessRuleException("COL_PENALTY_COMPONENT_NOT_ALLOWED",
                "Doanh nghiệp chưa cho tính lãi / phạt trên tiền cọc (COL_LATE_PENALTY_SETTINGS.allowDepositComponent) – pháp chế bật khi hợp đồng có điều khoản.");
        if (list.Contains("MAINTENANCE_FEE") && !settings.AllowMaintenanceFeeComponent)
            throw new BusinessRuleException("COL_PENALTY_COMPONENT_NOT_ALLOWED",
                "Doanh nghiệp chưa cho tính lãi / phạt trên kinh phí bảo trì (COL_LATE_PENALTY_SETTINGS.allowMaintenanceFeeComponent).");
    }

    private async Task<PenaltyPolicyDto> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var p = await FirstAsync<PenaltyPolicyDto>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (p is null || p.ProjectId is { } pid && !(await access.ForPermissionAsync(permission, ct)).Allows(pid)) throw new NotFoundException("Chính sách phạt", id);
        return p;
    }
}

/// <summary>Effect of workflow LATE_PENALTY_POLICY (inside the engine's transaction). Approved by someone other than the author (also a CHECK).</summary>
public sealed class PenaltyPolicyWorkflow(IDbSession db, IAuditLog audit, ILegalLimits limits) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "LATE_PENALTY_POLICY";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration =>
        new(Type, "Duyệt chính sách phạt chậm thanh toán", CollectionModule.Code, CollectionPermissions.PenaltyPolicyApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await FirstAsync<PenaltyPolicyDto>($"{PenaltyPolicyService.Select} WITH (UPDLOCK) WHERE Id = @DocumentId AND IsDeleted = 0;", new { o.DocumentId })
                ?? throw new NotFoundException("Chính sách phạt", o.DocumentId);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Chính sách không ở trạng thái chờ duyệt.");
        var self = WorkflowSelfApproval.Check(o, "SELF_APPROVAL_FORBIDDEN", "Người duyệt phải khác người lập chính sách.", p.CreatedBy);   // ADR-129
        await PenaltyPolicyService.EnsureWithinLegalCapAsync(limits, p.RateType, p.RatePct, p.EffectiveFrom, p.EffectiveTo, ct);   // ADR-095
        var others = (await QueryAsync<PenaltyPolicyDto>($"""
            {PenaltyPolicyService.Select} WITH (UPDLOCK, HOLDLOCK)
            WHERE LegalEntityId = @LegalEntityId AND ((ProjectId IS NULL AND @ProjectId IS NULL) OR ProjectId = @ProjectId)
              AND Status = 'APPROVED' AND IsDeleted = 0 AND Id <> @Id;
            """, new { p.LegalEntityId, p.ProjectId, p.Id })).ToList();
        foreach (var other in others)
        {
            var overlaps = other.EffectiveFrom <= (p.EffectiveTo ?? DateOnly.MaxValue) && p.EffectiveFrom <= (other.EffectiveTo ?? DateOnly.MaxValue);
            if (!overlaps) continue;
            if (other.EffectiveTo is null && other.EffectiveFrom < p.EffectiveFrom)
            {
                await ExecAsync("UPDATE col.PenaltyPolicy SET EffectiveTo = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId WHERE Id = @Id;",
                    new { to = p.EffectiveFrom.AddDays(-1), o.ActorUserId, other.Id });
                continue;
            }
            throw new ConflictException($"Phiên bản {other.VersionNo} cùng phạm vi đang có hiệu lực từ {other.EffectiveFrom:dd/MM/yyyy}; hãy ngưng phiên bản đó trước.",
                "COL_PENALTY_POLICY_OVERLAP");
        }
        await ExecAsync("""
            UPDATE col.PenaltyPolicy SET Status = 'APPROVED', ApprovedBy = @ActorUserId, SelfApproved = @self, ApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                   UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, self, p.Id });
        await audit.WriteAsync("APPROVE", PenaltyPolicyService.Entity, p.Id, before: new { p.Status },
            after: new { Status = "APPROVED", WorkflowInstanceId = o.InstanceId }, legalEntityId: p.LegalEntityId, ct: ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "RETURN", "DRAFT", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "WITHDRAW", "DRAFT", ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, CancellationToken ct)
    {
        if (await ExecAsync("""
                UPDATE col.PenaltyPolicy SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Chính sách không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, PenaltyPolicyService.Entity, o.DocumentId, before: new { Status = "PENDING_APPROVAL" },
            after: new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, ct: ct);
    }
}
