using System.Text.Json;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Legal;

public sealed record CheckPrepareRequest(string? Status, long? LegalDocumentId, string? Note, string? RowVersion);
public sealed record CheckConfirmRequest(string? RowVersion);
public sealed record GateDecisionRequest(long? SubdivisionId, string? ToLevel, string? Reason);

public sealed record GateCheckDto(long Id, string GateLevel, string RequirementCode, string RequirementName, bool Required, string Status,
    long? LegalDocumentId, string? DocumentNo, string? DocumentStatus, DateOnly? DocumentExpiryDate, long? PreparedBy, DateTime? PreparedAt,
    long? ConfirmedBy, DateTime? ConfirmedAt, string? Note, string? Problem, string RowVersion, string? RequirementKind = null,
    bool NotApplicableAllowed = false);
/// <summary>ADR-115: Kind LEGAL_MANDATORY | INTERNAL; ProjectTypes empty = every project type.</summary>
public sealed record GateRequirementDto(string GateLevel, string Code, string Name, long? CheckId, string Kind = SalesGateRules.KindLegalMandatory,
    bool AllowNotApplicable = false, IReadOnlyList<string>? ProjectTypes = null);
public sealed record GateDecisionDto(long Id, long ProjectId, long SubdivisionId, string FromLevel, string ToLevel, string Status, long? RuleVersionId,
    string Reason, long? CreatedBy, DateTime CreatedAt, long? DecidedBy, DateTime? DecidedAt, string? DecisionComment);
public sealed record GateLevelReadiness(string Level, bool Ready, IReadOnlyList<GateGap> Gaps);
public sealed record SalesGateView(long SubdivisionId, long ProjectId, string SubdivisionCode, string SubdivisionName, string CurrentLevel,
    bool RuleConfigured, long? RuleVersionId, string? RuleProblem, string ReadyLevel, IReadOnlyList<GateLevelReadiness> Levels,
    IReadOnlyList<GateRequirementDto> Requirements, IReadOnlyList<GateCheckDto> Checks, GateDecisionDto? PendingDecision,
    IReadOnlyList<GateDecisionDto> Decisions, IReadOnlyList<string> Warnings, string? EffectiveLevel = null, string? ProjectType = null);

/// <summary>
/// The sales gate of a subdivision (02 §4, 03 §2.1 P-A, §3.10). The checklist comes from the approved rule SAL_GATE_REQUIREMENTS (no default:
/// unconfigured ⇒ the gate cannot open). Each item is prepared by one person (linking a VERIFIED legal document, or NOT_APPLICABLE with a note)
/// and confirmed by another. A decision to move the gate is submitted to workflow SALES_GATE and applied only when approved – by
/// <see cref="SalesGateWorkflowHandler"/>, which re-evaluates the checklist first. Nobody, AI included, can move the gate any other way (V105/V106).
/// </summary>
public sealed class SalesGateService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IBusinessRules rules, IWorkflowEngine workflow, IAuditLog audit, IClock clock, SalesGateEligibilityService eligibility) : RepositoryBase(db)
{
    public const string CheckEntity = "lgl.SalesGateCheck";
    public const string DecisionEntity = "lgl.SalesGateDecision";

    public async Task<SalesGateView> GetAsync(long subdivisionId, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGateView);
        var s = await SubdivisionAsync(subdivisionId, LegalPermissions.SalesGateView, ct);
        var today = clock.BusinessToday;
        var (rule, ruleProblem) = await TryRuleAsync(s, today, ct);
        var projectType = await ProjectTypeAsync(s, ct);
        var requirements = rule is null ? [] : SalesGateRules.Applicable(SalesGateRules.ParseRequirements(rule.ValueJson), projectType);
        var rows = await CheckRowsAsync(subdivisionId);
        var states = rows.Select(r => r.ToState()).ToList();
        var levels = SalesGateRules.CheckLevels.Select(l =>
        {
            var gaps = rule is null ? [new GateGap(l, "*", "RULE_NOT_CONFIGURED")] : SalesGateRules.Gaps(l, requirements, states, today);
            return new GateLevelReadiness(l, gaps.Count == 0, gaps);
        }).ToList();
        var checks = rows.Select(r =>
        {
            var q = requirements.FirstOrDefault(q => q.GateLevel == r.GateLevel && q.Code == r.RequirementCode);
            return r.ToDto(q is not null, SalesGateRules.ItemProblem(r.ToState(), q, today), q);
        }).ToList();
        var warnings = new List<string>();
        foreach (var r in rows.Where(r => r.LegalDocumentId is not null && r.DocumentExpiryDate is { } e && r.Status == "SATISFIED"))
        {
            var days = r.DocumentExpiryDate!.Value.DayNumber - today.DayNumber;
            if (days < 0) warnings.Add($"{r.GateLevel}/{r.RequirementCode}: giấy tờ {r.DocumentNo} đã hết hạn.");
            else if (days <= 30) warnings.Add($"{r.GateLevel}/{r.RequirementCode}: giấy tờ {r.DocumentNo} hết hạn sau {days} ngày.");
        }
        foreach (var r in rows.Where(r => r.Status == "SATISFIED" && r.DocumentStatus is not null and not "VERIFIED"))
            warnings.Add($"{r.GateLevel}/{r.RequirementCode}: giấy tờ {r.DocumentNo} đang ở trạng thái {r.DocumentStatus}.");
        var readyLevel = rule is null ? "CLOSED" : SalesGateRules.ReadyLevel(requirements, states, today);
        if (SalesGateRules.Rank(s.SalesGateLevel) > SalesGateRules.Rank(readyLevel))
            warnings.Add("Cổng đang mở cao hơn mức hồ sơ hiện đáp ứng – cân nhắc trình quyết định thu hẹp/đóng cổng.");
        var decisions = await DecisionsAsync(subdivisionId);
        return new SalesGateView(s.Id, s.ProjectId, s.SubdivisionCode, s.SubdivisionName, s.SalesGateLevel, rule is not null, rule?.VersionId, ruleProblem,
            readyLevel, levels,
            requirements.Select(q => new GateRequirementDto(q.GateLevel, q.Code, q.Name,
                rows.FirstOrDefault(r => r.GateLevel == q.GateLevel && r.RequirementCode == q.Code)?.Id, q.Kind, q.AllowNotApplicable, q.ProjectTypes)).ToList(),
            checks, decisions.FirstOrDefault(d => d.Status == "PENDING_APPROVAL"), decisions, warnings,
            (await eligibility.EvaluateAsync(s, ct)).EffectiveLevel, projectType);
    }

    /// <summary>ADR-115: effective eligibility of a subdivision for the screen (lgl.salesgate.view, project scope).</summary>
    public async Task<SalesEligibility> EligibilityAsync(long subdivisionId, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGateView);
        var s = await SubdivisionAsync(subdivisionId, LegalPermissions.SalesGateView, ct);
        return await eligibility.EvaluateAsync(s, ct);
    }

    /// <summary>Creates the PENDING items the rule asks for and the subdivision does not have yet (idempotent). Nothing is removed.</summary>
    public async Task<SalesGateView> SyncAsync(long subdivisionId, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGatePrepare);
        var s = await SubdivisionAsync(subdivisionId, LegalPermissions.SalesGatePrepare, ct);
        var rule = await rules.RequireAsync(LegalCodes.SalesGateRequirementsRule, new RuleScope(s.LegalEntityId, s.ProjectId), clock.BusinessToday, ct);
        var requirements = SalesGateRules.Applicable(SalesGateRules.ParseRequirements(rule.ValueJson), await ProjectTypeAsync(s, ct));
        await Db.InTransactionAsync(async () =>
        {
            var existing = (await CheckRowsAsync(subdivisionId)).Select(r => (r.GateLevel, r.RequirementCode)).ToHashSet();
            var added = new List<string>();
            foreach (var q in requirements.Where(q => !existing.Contains((q.GateLevel, q.Code))))
            {
                await ExecAsync("""
                    INSERT lgl.SalesGateCheck (TenantId, LegalEntityId, ProjectId, SubdivisionId, GateLevel, RequirementCode, RequirementName, CreatedBy)
                    VALUES (@TenantId, @LegalEntityId, @ProjectId, @SubdivisionId, @GateLevel, @Code, @Name, @UserId);
                    """, new { me.TenantId, s.LegalEntityId, s.ProjectId, SubdivisionId = s.Id, q.GateLevel, q.Code, q.Name, me.UserId });
                added.Add($"{q.GateLevel}/{q.Code}");
            }
            if (added.Count > 0)
                await audit.WriteAsync("SYNC", CheckEntity, subdivisionId, after: new { added, ruleVersionId = rule.VersionId }, legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(subdivisionId, ct);
    }

    /// <summary>The preparer records the outcome of one item. Any change clears an earlier confirmation (it must be confirmed again).</summary>
    public async Task<GateCheckDto> PrepareAsync(long checkId, CheckPrepareRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGatePrepare);
        var rowVersion = LegalText.RowVersion(r.RowVersion);
        var before = await CheckAsync(checkId, LegalPermissions.SalesGatePrepare, ct);
        var status = (r.Status ?? "").Trim().ToUpperInvariant();
        if (!SalesGateRules.CheckStatuses.Contains(status)) throw ValidationException.For("status", "PENDING, SATISFIED, NOT_APPLICABLE hoặc REJECTED.");
        var note = LegalText.Optional(r.Note, "note", 2000);
        long? documentId = null;
        if (status == "SATISFIED")
        {
            documentId = r.LegalDocumentId ?? throw ValidationException.For("legalDocumentId", "Đạt yêu cầu phải gắn giấy tờ pháp lý đã xác minh.");
            var d = await FirstAsync<(long ProjectId, long? SubdivisionId, string Status, DateOnly? ExpiryDate)>("""
                SELECT ProjectId, SubdivisionId, Status, ExpiryDate FROM lgl.LegalDocument WHERE Id = @documentId AND IsDeleted = 0;
                """, new { documentId });
            if (d == default || d.ProjectId != before.ProjectId || (d.SubdivisionId is { } ds && ds != before.SubdivisionId))
                throw ValidationException.For("legalDocumentId", "Giấy tờ không thuộc dự án/phân khu này.");
            if (d.Status != "VERIFIED")
                throw new BusinessRuleException("LGL_DOCUMENT_NOT_VERIFIED", "Giấy tờ chưa được xác minh (hoặc đã bị thu hồi/thay thế).");
            if (d.ExpiryDate is { } e && e < clock.BusinessToday)
                throw new BusinessRuleException("LGL_DOCUMENT_EXPIRED", "Giấy tờ đã hết hiệu lực.");
        }
        else if (status == "NOT_APPLICABLE" && note is null)
            throw ValidationException.For("note", "Không áp dụng phải ghi rõ lý do.");
        else if (status == "NOT_APPLICABLE" && await RequirementOfAsync(before, ct) is { NotApplicableAllowed: false })
            throw new BusinessRuleException("LGL_GATE_MANDATORY_NOT_APPLICABLE",
                "Điều kiện pháp lý bắt buộc không được đánh dấu 'Không áp dụng'; cần giấy tờ đã xác minh (hoặc pháp chế sửa danh mục cho loại dự án này).");
        else if (status == "REJECTED" && note is null)
            throw ValidationException.For("note", "Không đạt phải ghi rõ lý do.");
        return await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE lgl.SalesGateCheck
                SET Status = @status, LegalDocumentId = @documentId, Note = @note,
                    PreparedBy = CASE WHEN @status = 'PENDING' THEN NULL ELSE @UserId END,
                    PreparedAt = CASE WHEN @status = 'PENDING' THEN NULL ELSE SYSUTCDATETIME() END,
                    ConfirmedBy = NULL, ConfirmedAt = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @checkId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new { status, documentId, note, me.UserId, checkId, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("PREPARE", CheckEntity, checkId, before: new { before.Status, before.LegalDocumentId, before.ConfirmedBy },
                after: new { status, documentId, note }, legalEntityId: before.LegalEntityId, ct: ct);
            var row = await CheckByIdAsync(checkId);
            var q = await RequirementOfAsync(row, ct);
            return row.ToDto(true, SalesGateRules.ItemProblem(row.ToState(), q, clock.BusinessToday), q);
        }, ct: ct);
    }

    /// <summary>A second person confirms a prepared item (four-eyes; a person, never AI).</summary>
    public async Task<GateCheckDto> ConfirmAsync(long checkId, CheckConfirmRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGateConfirm);
        var rowVersion = LegalText.RowVersion(r.RowVersion);
        var before = await CheckAsync(checkId, LegalPermissions.SalesGateConfirm, ct);
        if (before.Status == "PENDING") throw new BusinessRuleException("INVALID_TRANSITION", "Mục chưa được chuẩn bị.");
        if (before.ConfirmedBy is not null) throw new BusinessRuleException("INVALID_TRANSITION", "Mục đã được xác nhận.");
        if (before.PreparedBy == me.UserId)
            throw new BusinessRuleException("LGL_GATE_SAME_CONFIRMER", "Người chuẩn bị không tự xác nhận; cần người thứ hai.");
        if (before.Status == "NOT_APPLICABLE" && await RequirementOfAsync(before, ct) is { NotApplicableAllowed: false })
            throw new BusinessRuleException("LGL_GATE_MANDATORY_NOT_APPLICABLE", "Điều kiện pháp lý bắt buộc không được xác nhận là 'Không áp dụng'.");
        if (before.Status == "SATISFIED" && (before.DocumentStatus != "VERIFIED" || before.DocumentExpiryDate is { } e && e < clock.BusinessToday))
            throw new BusinessRuleException("LGL_DOCUMENT_NOT_VERIFIED", "Giấy tờ gắn với mục không còn hiệu lực/đã bị thu hồi.");
        return await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE lgl.SalesGateCheck SET ConfirmedBy = @UserId, ConfirmedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @checkId AND IsDeleted = 0 AND ConfirmedBy IS NULL AND RowVersion = @rowVersion;
                """, new { me.UserId, checkId, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("CONFIRM", CheckEntity, checkId, after: new { before.Status, before.LegalDocumentId }, legalEntityId: before.LegalEntityId, ct: ct);
            var row = await CheckByIdAsync(checkId);
            var q = await RequirementOfAsync(row, ct);
            return row.ToDto(true, SalesGateRules.ItemProblem(row.ToState(), q, clock.BusinessToday), q);
        }, ct: ct);
    }

    /// <summary>
    /// Submits a decision to move the gate. Opening (to a higher level) needs the whole checklist up to that level complete; closing or
    /// narrowing never waits for paperwork. The evidence is frozen in the decision and checked again on approval.
    /// </summary>
    public async Task<GateDecisionDto> SubmitDecisionAsync(GateDecisionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGateSubmit);
        var subdivisionId = r.SubdivisionId ?? throw ValidationException.For("subdivisionId", "Bắt buộc.");
        var s = await SubdivisionAsync(subdivisionId, LegalPermissions.SalesGateSubmit, ct);
        var to = (r.ToLevel ?? "").Trim().ToUpperInvariant();
        if (SalesGateRules.Rank(to) < 0) throw ValidationException.For("toLevel", "CLOSED, HOLD, DEPOSIT hoặc CONTRACT.");
        if (to == s.SalesGateLevel) throw ValidationException.For("toLevel", "Cổng đã ở mức này.");
        var reason = LegalText.Text(r.Reason, "reason", 2000);
        var opening = SalesGateRules.Rank(to) > SalesGateRules.Rank(s.SalesGateLevel);
        var today = clock.BusinessToday;
        return await Db.InTransactionAsync(async () =>
        {
            // Serialise decisions of one subdivision (the filtered unique index is the last line of defence).
            await ExecAsync("SELECT Id FROM lgl.SalesGateDecision WITH (UPDLOCK, HOLDLOCK) WHERE SubdivisionId = @subdivisionId AND Status = 'PENDING_APPROVAL';",
                new { subdivisionId });
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM lgl.SalesGateDecision WHERE SubdivisionId = @subdivisionId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;",
                    new { subdivisionId }) > 0)
                throw new ConflictException("Phân khu đang có quyết định cổng bán hàng chờ duyệt.", "LGL_GATE_DECISION_PENDING");
            ResolvedRule? rule;
            string? snapshot = null;
            var confirmers = new List<long>();
            if (opening)
            {
                rule = await rules.RequireAsync(LegalCodes.SalesGateRequirementsRule, new RuleScope(s.LegalEntityId, s.ProjectId), today, ct);
                var requirements = SalesGateRules.Applicable(SalesGateRules.ParseRequirements(rule.ValueJson), await ProjectTypeAsync(s, ct));
                if (requirements.All(q => SalesGateRules.Rank(q.GateLevel) > SalesGateRules.Rank(to)))
                    throw new BusinessRuleException("LGL_GATE_RULE_INVALID", $"Quy tắc chưa có danh mục hồ sơ nào cho mức {to}.");
                var states = (await CheckRowsAsync(subdivisionId)).Select(c => c.ToState()).ToList();
                var gaps = SalesGateRules.Gaps(to, requirements, states, today);
                if (gaps.Count > 0)
                    throw new BusinessRuleException("LGL_GATE_REQUIREMENTS_UNMET", "Hồ sơ mở cổng chưa đầy đủ.",
                        gaps.GroupBy(g => $"{g.GateLevel}/{g.RequirementCode}").ToDictionary(g => g.Key, g => g.Select(x => x.Reason).ToArray()));
                snapshot = SalesGateRules.Snapshot(to, requirements, states);
                confirmers.AddRange(states.Where(c => c.ConfirmedBy is not null).Select(c => c.ConfirmedBy!.Value).Distinct());
            }
            else rule = await rules.ResolveAsync(LegalCodes.SalesGateRequirementsRule, new RuleScope(s.LegalEntityId, s.ProjectId), today, ct);

            long id;
            try
            {
                id = await ScalarAsync<long>("""
                    INSERT lgl.SalesGateDecision (TenantId, LegalEntityId, ProjectId, SubdivisionId, FromLevel, ToLevel, RuleVersionId, ChecksSnapshotJson,
                        Reason, CreatedBy)
                    OUTPUT inserted.Id
                    VALUES (@TenantId, @LegalEntityId, @ProjectId, @SubdivisionId, @From, @to, @RuleVersionId, @snapshot, @reason, @UserId);
                    """, new
                {
                    me.TenantId, s.LegalEntityId, s.ProjectId, SubdivisionId = s.Id, From = s.SalesGateLevel, to, RuleVersionId = rule?.VersionId,
                    snapshot, reason, me.UserId,
                });
            }
            catch (SqlException e) when (LegalText.IsUniqueViolation(e))
            {
                throw new ConflictException("Phân khu đang có quyết định cổng bán hàng chờ duyệt.", "LGL_GATE_DECISION_PENDING");
            }
            if (rule is not null && opening)
                await rules.RecordEvaluationAsync(rule, DecisionEntity, id, JsonSerializer.Serialize(new { subdivisionId, from = s.SalesGateLevel, to }),
                    JsonSerializer.Serialize(new { result = "REQUIREMENTS_MET" }), ct);
            await audit.WriteAsync("SUBMIT", DecisionEntity, id, after: new { subdivisionId, from = s.SalesGateLevel, to, reason, ruleVersionId = rule?.VersionId },
                legalEntityId: s.LegalEntityId, ct: ct);
            await workflow.SubmitAsync(new WorkflowSubmission(LegalCodes.SalesGateWorkflow, id,
                $"Cổng bán hàng {s.SubdivisionCode}: {s.SalesGateLevel} → {to}", $"SG-{id}", null, s.LegalEntityId, opening ? "OPEN" : "CLOSE",
                confirmers), ct);
            return (await DecisionByIdAsync(id))!;
        }, ct: ct);
    }

    /// <summary>The submitter withdraws a pending decision (the workflow handler marks it CANCELLED).</summary>
    public async Task<GateDecisionDto> CancelDecisionAsync(long decisionId, string? reason, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGateSubmit);
        var d = await DecisionByIdAsync(decisionId) ?? throw new NotFoundException("Quyết định cổng bán hàng", decisionId);
        var sub = await SubdivisionAsync(d.SubdivisionId, LegalPermissions.SalesGateSubmit, ct);
        if (d.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Quyết định không ở trạng thái chờ duyệt.");
        if (d.CreatedBy != me.UserId) throw new ForbiddenException("Chỉ người trình được rút quyết định.");
        var text = LegalText.Text(reason, "reason", 1000);
        await Db.InTransactionAsync(async () =>
        {
            // WithdrawAsync does not call the handler: the decision is closed here, in the same transaction.
            if (await ExecAsync("""
                    UPDATE lgl.SalesGateDecision SET Status = 'CANCELLED', DecisionComment = @text, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @decisionId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                    """, new { text, me.UserId, decisionId }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.WithdrawAsync(LegalCodes.SalesGateWorkflow, decisionId, text, ct);
            await audit.WriteAsync("WITHDRAW", DecisionEntity, decisionId, before: new { d.Status }, after: new { Status = "CANCELLED", reason = text },
                legalEntityId: sub.LegalEntityId, ct: ct);
        }, ct: ct);
        return (await DecisionByIdAsync(decisionId))!;
    }

    public async Task<IReadOnlyList<GateDecisionDto>> ListDecisionsAsync(long? projectId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.SalesGateView);
        var scope = await access.ForPermissionAsync(LegalPermissions.SalesGateView, ct);
        if (scope.IsEmpty) return [];
        return (await QueryAsync<GateDecisionDto>($"""
            SELECT TOP (500) {DecisionColumns} FROM lgl.SalesGateDecision
            WHERE IsDeleted = 0 AND (@All = 1 OR ProjectId IN @Ids) AND (@projectId IS NULL OR ProjectId = @projectId)
              AND (@status IS NULL OR Status = @status)
            ORDER BY Id DESC;
            """, new { All = scope.All, Ids = scope.ProjectIds.DefaultIfEmpty(0).ToArray(), projectId, status = status?.Trim().ToUpperInvariant() })).ToList();
    }

    // ------------------------------------------------------------------ helpers

    internal const string DecisionColumns = """
        Id, ProjectId, SubdivisionId, FromLevel, ToLevel, Status, RuleVersionId, Reason, CreatedBy, CreatedAt, DecidedBy, DecidedAt, DecisionComment
        """;

    internal const string CheckSelect = """
        SELECT c.Id, c.LegalEntityId, c.ProjectId, c.SubdivisionId, c.GateLevel, c.RequirementCode, c.RequirementName, c.Status, c.LegalDocumentId,
               d.DocumentNo, d.Status AS DocumentStatus, d.ExpiryDate AS DocumentExpiryDate, c.PreparedBy, c.PreparedAt, c.ConfirmedBy, c.ConfirmedAt,
               c.Note, c.RowVersion
        FROM lgl.SalesGateCheck c LEFT JOIN lgl.LegalDocument d ON d.Id = c.LegalDocumentId AND d.IsDeleted = 0
        """;

    private async Task<(ResolvedRule? Rule, string? Problem)> TryRuleAsync(SubdivisionInfo s, DateOnly today, CancellationToken ct)
    {
        var rule = await rules.ResolveAsync(LegalCodes.SalesGateRequirementsRule, new RuleScope(s.LegalEntityId, s.ProjectId), today, ct);
        if (rule is null) return (null, "RULE_NOT_CONFIGURED");
        try
        {
            SalesGateRules.ParseRequirements(rule.ValueJson);
            return (rule, null);
        }
        catch (BusinessRuleException e) { return (null, e.Code); }
    }

    private async Task<string?> ProjectTypeAsync(SubdivisionInfo s, CancellationToken ct) => (await projects.GetProjectAsync(s.ProjectId, ct))?.ProjectType;

    /// <summary>The requirement (from the rule in force today) a checklist item stands for; null when the rule is missing/invalid or no longer lists it.</summary>
    private async Task<GateRequirement?> RequirementOfAsync(CheckRow row, CancellationToken ct)
    {
        var rule = await rules.ResolveAsync(LegalCodes.SalesGateRequirementsRule, new RuleScope(row.LegalEntityId, row.ProjectId), clock.BusinessToday, ct);
        if (rule is null) return null;
        try
        {
            return SalesGateRules.ParseRequirements(rule.ValueJson).FirstOrDefault(q => q.GateLevel == row.GateLevel && q.Code == row.RequirementCode);
        }
        catch (BusinessRuleException) { return null; }
    }

    private async Task<SubdivisionInfo> SubdivisionAsync(long subdivisionId, string permission, CancellationToken ct)
    {
        var s = await projects.GetSubdivisionAsync(subdivisionId, ct);
        if (s is null || !(await access.ForPermissionAsync(permission, ct)).Allows(s.ProjectId)) throw new NotFoundException("Phân khu", subdivisionId);
        return s;
    }

    private async Task<CheckRow> CheckAsync(long checkId, string permission, CancellationToken ct)
    {
        var row = await FirstAsync<CheckRow>($"{CheckSelect} WHERE c.Id = @checkId AND c.IsDeleted = 0;", new { checkId });
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Mục hồ sơ mở bán", checkId);
        return row;
    }

    private async Task<CheckRow> CheckByIdAsync(long checkId) =>
        await FirstAsync<CheckRow>($"{CheckSelect} WHERE c.Id = @checkId;", new { checkId }) ?? throw new NotFoundException("Mục hồ sơ mở bán", checkId);

    internal async Task<List<CheckRow>> CheckRowsAsync(long subdivisionId) =>
        (await QueryAsync<CheckRow>($"{CheckSelect} WHERE c.SubdivisionId = @subdivisionId AND c.IsDeleted = 0 ORDER BY c.GateLevel, c.RequirementCode;",
            new { subdivisionId })).ToList();

    private async Task<List<GateDecisionDto>> DecisionsAsync(long subdivisionId) =>
        (await QueryAsync<GateDecisionDto>($"""
            SELECT TOP (50) {DecisionColumns} FROM lgl.SalesGateDecision WHERE SubdivisionId = @subdivisionId AND IsDeleted = 0 ORDER BY Id DESC;
            """, new { subdivisionId })).ToList();

    private Task<GateDecisionDto?> DecisionByIdAsync(long id) =>
        FirstAsync<GateDecisionDto>($"SELECT {DecisionColumns} FROM lgl.SalesGateDecision WHERE Id = @id AND IsDeleted = 0;", new { id });

    internal sealed record CheckRow(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, string GateLevel, string RequirementCode,
        string RequirementName, string Status, long? LegalDocumentId, string? DocumentNo, string? DocumentStatus, DateOnly? DocumentExpiryDate,
        long? PreparedBy, DateTime? PreparedAt, long? ConfirmedBy, DateTime? ConfirmedAt, string? Note, byte[] RowVersion)
    {
        public GateCheckState ToState() => new(Id, GateLevel, RequirementCode, Status, LegalDocumentId, PreparedBy, ConfirmedBy, DocumentStatus,
            DocumentExpiryDate);

        public GateCheckDto ToDto(bool required, string? problem, GateRequirement? requirement = null) => new(Id, GateLevel, RequirementCode,
            RequirementName, required, Status, LegalDocumentId, DocumentNo, DocumentStatus, DocumentExpiryDate, PreparedBy, PreparedAt, ConfirmedBy,
            ConfirmedAt, Note, problem, Convert.ToBase64String(RowVersion), requirement?.Kind, requirement?.NotApplicableAllowed ?? false);
    }
}

/// <summary>
/// Effect of workflow SALES_GATE. Approved: for an opening decision the checklist is evaluated again with the rule in force today and must give
/// exactly the frozen evidence (otherwise LGL_GATE_SNAPSHOT_STALE: reject and submit again); then the gate moves through M04's writer (which
/// re-checks the level it moves from). Rejected: REJECTED. Withdrawn/returned: CANCELLED (a decision is not edited – submit a new one).
/// </summary>
public sealed class SalesGateWorkflowHandler(IDbSession db, IProjectDirectory projects, ISubdivisionSalesGateWriter gate, IBusinessRules rules,
    IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public string DocumentType => LegalCodes.SalesGateWorkflow;

    public static WorkflowDocumentType Registration =>
        new(LegalCodes.SalesGateWorkflow, "Quyết định cổng bán hàng (mở/thu hẹp/đóng bán)", LegalModule.Code, LegalPermissions.SalesGateApprove,
            ["OPEN", "CLOSE"], SupportsReturn: false);

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var d = await FirstAsync<DecisionRow>("""
            SELECT Id, LegalEntityId, ProjectId, SubdivisionId, FromLevel, ToLevel, Status, ChecksSnapshotJson, CreatedBy
            FROM lgl.SalesGateDecision WITH (UPDLOCK, ROWLOCK) WHERE Id = @DocumentId AND IsDeleted = 0;
            """, new { o.DocumentId }) ?? throw new NotFoundException("Quyết định cổng bán hàng", o.DocumentId);
        if (d.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Quyết định không ở trạng thái chờ duyệt.");
        var self = WorkflowSelfApproval.Check(o, "Người trình không tự duyệt.", d.CreatedBy);   // ADR-129
        var opening = SalesGateRules.Rank(d.ToLevel) > SalesGateRules.Rank(d.FromLevel);
        if (opening)
        {
            var s = await projects.GetSubdivisionAsync(d.SubdivisionId, ct) ?? throw new NotFoundException("Phân khu", d.SubdivisionId);
            var today = clock.BusinessToday;
            var rule = await rules.RequireAsync(LegalCodes.SalesGateRequirementsRule, new RuleScope(s.LegalEntityId, s.ProjectId), today, ct);
            var requirements = SalesGateRules.Applicable(SalesGateRules.ParseRequirements(rule.ValueJson),
                (await projects.GetProjectAsync(s.ProjectId, ct))?.ProjectType);
            var states = (await QueryAsync<SalesGateService.CheckRow>(
                    $"{SalesGateService.CheckSelect} WHERE c.SubdivisionId = @SubdivisionId AND c.IsDeleted = 0 ORDER BY c.GateLevel, c.RequirementCode;",
                    new { d.SubdivisionId }))
                .Select(c => c.ToState()).ToList();
            var gaps = SalesGateRules.Gaps(d.ToLevel, requirements, states, today);
            if (gaps.Count > 0 || SalesGateRules.Snapshot(d.ToLevel, requirements, states) != d.ChecksSnapshotJson)
                throw new ConflictException("Hồ sơ mở cổng đã thay đổi kể từ khi trình (giấy tờ, xác nhận hoặc quy tắc). Từ chối và trình lại.",
                    "LGL_GATE_SNAPSHOT_STALE");
        }
        await gate.SetAsync(d.SubdivisionId, d.FromLevel, d.ToLevel, d.Id, o.ActorUserId, ct);
        await ExecAsync("""
            UPDATE lgl.SalesGateDecision SET Status = 'APPROVED', DecidedBy = @ActorUserId, SelfApproved = @self, DecidedAt = SYSUTCDATETIME(), DecisionComment = @Comment,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, self, Comment = Truncate(o.Comment), d.Id });
        await audit.WriteAsync("APPROVE", SalesGateService.DecisionEntity, d.Id, before: new { d.Status },
            after: new { Status = "APPROVED", d.FromLevel, d.ToLevel, WorkflowInstanceId = o.InstanceId }, legalEntityId: d.LegalEntityId, ct: ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "REJECT", "REJECTED", decided: true, ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "RETURN", "CANCELLED", decided: false, ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "WITHDRAW", "CANCELLED", decided: false, ct);

    private async Task CloseAsync(WorkflowOutcome o, string action, string status, bool decided, CancellationToken ct)
    {
        var le = await FirstAsync<long?>("SELECT LegalEntityId FROM lgl.SalesGateDecision WHERE Id = @DocumentId;", new { o.DocumentId });
        if (await ExecAsync("""
                UPDATE lgl.SalesGateDecision
                SET Status = @status,
                    DecidedBy = CASE WHEN @decided = 1 THEN @ActorUserId END, DecidedAt = CASE WHEN @decided = 1 THEN SYSUTCDATETIME() END,
                    -- ADR-129: the maker may reject their own request only where the workflow allows self-approval (CK_lgl_SalesGateDecision_2)
                    SelfApproved = CASE WHEN @decided = 1 AND @SelfApprovalAllowed = 1 AND CreatedBy = @ActorUserId THEN 1 ELSE 0 END,
                    DecisionComment = @Comment, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, decided, o.ActorUserId, o.SelfApprovalAllowed, Comment = Truncate(o.Comment), o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Quyết định không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, SalesGateService.DecisionEntity, o.DocumentId, before: new { Status = "PENDING_APPROVAL" },
            after: new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: le, ct: ct);
    }

    private static string? Truncate(string? s) => s is null ? null : s.Length <= 2000 ? s : s[..2000];

    private sealed record DecisionRow(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, string FromLevel, string ToLevel, string Status,
        string? ChecksSnapshotJson, long? CreatedBy);
}
