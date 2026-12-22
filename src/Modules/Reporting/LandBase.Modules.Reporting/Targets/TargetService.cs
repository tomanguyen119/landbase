using System.Globalization;
using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting.Targets;

public sealed record TargetLineInput(string? MetricCode, long? ProjectId, long? DepartmentId, long? AgencyPartnerId, string? Period, decimal? TargetValue,
    string? ProjectCode = null);
public sealed record TargetPlanRequest(long? LegalEntityId, string? PlanCode, string? Title, string? PeriodType, string? Note,
    IReadOnlyList<TargetLineInput>? Lines, string? RowVersion = null);
public sealed record TargetAction(string? RowVersion, string? Reason = null);
public sealed record TargetLineDto(long Id, string MetricCode, string MetricName, string Unit, long? ProjectId, long? DepartmentId, long? AgencyPartnerId,
    string Period, DateOnly PeriodStart, DateOnly PeriodEnd, decimal TargetValue);
public sealed record TargetPlanDto(long Id, long LegalEntityId, string PlanCode, short VersionNo, string Title, string PeriodType, string? Note, string Status,
    long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason,
    string RowVersion, int LineCount, IReadOnlyList<TargetLineDto> Lines);
public sealed record TargetMetricDto(string Code, string Group, string Name, string Definition, string Unit, string? Dataset);
public sealed record TargetImportError(int Line, string Code, string Message);
public sealed record TargetImportDto(IReadOnlyList<TargetLineInput> Lines, IReadOnlyList<TargetImportError> Errors);

/// <summary>
/// Plan vs actual of one figure (ADR-102). Status: OK (Target, Achievement = actual / target × 100, Variance = actual − target); NO_TARGET (no
/// approved target for this metric / scope overlaps the range); PERIOD_MISMATCH (a target period sticks out of the range – no pro-rating);
/// PARTIAL_PERIOD (targets cover only part of the range); PARTIAL_SCOPE (a legal entity of the view has no target, or the viewer sees only some
/// projects while the target is for the whole legal entity); NO_DATE_RANGE (the view has no from–to); NO_ACTUAL (actual not available).
/// </summary>
public sealed record TargetComparisonDto(string Status, string MetricCode, decimal? Target = null, decimal? Actual = null, decimal? AchievementPct = null,
    decimal? Variance = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>
/// Plans and targets (ADR-102): versioned plans per legal entity (plan code + version), lines = dictionary metric × scope (whole legal entity, a
/// project, optionally a sales department or agency) × period (month / quarter / year of the plan) × value. Lifecycle DRAFT → workflow TARGET_PLAN →
/// APPROVED (never by the author); approving a new version supersedes the previous approved one of the same code. Only approved targets are used
/// for "vs target". Two approved plans never give overlapping targets for the same metric and scope (checked at submission and approval).
/// </summary>
public sealed class TargetService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects, IUserAudience audience,
    IAgencyDirectory agencies, IWorkflowEngine workflow, IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "rpt.TargetPlan";
    public const int MaxLines = 5000;
    public static readonly string[] PeriodTypes = ["MONTH", "QUARTER", "YEAR"];

    /// <summary>
    /// Metrics that can have a target: dictionary figures summed or counted over a period (07 – not as-of stocks, not ratios), with the studio
    /// dataset whose KPI widget may be compared with them (ADR-077 widgets).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> Targetable = new Dictionary<string, string>
    {
        ["SAL_CONTRACT_VALUE"] = "CONTRACTS", ["SAL_UNITS_SOLD"] = "CONTRACTS", ["SAL_DEPOSITS"] = "SALES_EVENTS", ["SAL_HOLDS_CREATED"] = "SALES_EVENTS",
        ["CRM_LEADS_NEW"] = "LEADS", ["COL_CASH_IN"] = "RECEIPTS", ["COL_CASH_IN_TOTAL"] = "RECEIPTS", ["HDO_HANDED_OVER"] = "HANDOVER_ITEMS",
    };

    internal static Metric MetricOf(string code) => DashboardService.Catalogue.First(m => m.Code == code);

    public IReadOnlyList<TargetMetricDto> Metrics()
    {
        permissions.Ensure(ReportingPermissions.TargetView);
        return Targetable.Select(kv => MetricOf(kv.Key)).Select(m => new TargetMetricDto(m.Code, m.Group, m.Name, m.Definition, m.Unit, Targetable[m.Code])).ToList();
    }

    // ---------------------------------------------------------------------------------------------------------------- read

    public async Task<IReadOnlyList<TargetPlanDto>> ListAsync(string? status, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetView);
        var rows = await QueryAsync<Row>(Select + """
             WHERE p.IsDeleted = 0 AND (@status IS NULL OR p.Status = @status) ORDER BY p.PlanCode, p.VersionNo DESC;
            """, new { status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant() });
        return rows.Select(r => r.ToDto([])).ToList();
    }

    public async Task<TargetPlanDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetView);
        var r = await FirstAsync<Row>(Select + " WHERE p.Id = @id AND p.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Kế hoạch chỉ tiêu", id);
        var lines = (await QueryAsync<LineRow>("""
            SELECT Id, MetricCode, ProjectId, DepartmentId, AgencyPartnerId, CAST(PeriodStart AS datetime2) AS PeriodStart, CAST(PeriodEnd AS datetime2) AS PeriodEnd,
                   TargetValue
            FROM rpt.TargetLine WHERE PlanId = @id ORDER BY MetricCode, PeriodStart, ProjectId, DepartmentId, AgencyPartnerId;
            """, new { id })).Select(l => l.ToDto(r.PeriodType)).ToList();
        return r.ToDto(lines);
    }

    private const string Select = """
        SELECT p.Id, p.LegalEntityId, p.PlanCode, p.VersionNo, p.Title, p.PeriodType, p.Note, p.Status, p.CreatedBy, p.CreatedAt, p.SubmittedBy, p.SubmittedAt,
               p.ApprovedBy, p.ApprovedAt, p.StatusReason, CONVERT(varchar(20), CAST(p.RowVersion AS bigint)) AS RowVersion,
               (SELECT COUNT(*) FROM rpt.TargetLine l WHERE l.PlanId = p.Id) AS LineCount
        FROM rpt.TargetPlan p
        """;

    private sealed record Row(long Id, long LegalEntityId, string PlanCode, short VersionNo, string Title, string PeriodType, string? Note, string Status,
        long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason,
        string RowVersion, int LineCount)
    {
        public TargetPlanDto ToDto(IReadOnlyList<TargetLineDto> lines) => new(Id, LegalEntityId, PlanCode, VersionNo, Title, PeriodType, Note, Status, CreatedBy,
            CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, StatusReason, RowVersion, LineCount, lines);
    }

    private sealed record LineRow(long Id, string MetricCode, long? ProjectId, long? DepartmentId, long? AgencyPartnerId, DateTime PeriodStart, DateTime PeriodEnd,
        decimal TargetValue)
    {
        public TargetLineDto ToDto(string periodType)
        {
            var m = MetricOf(MetricCode);
            var start = DateOnly.FromDateTime(PeriodStart);
            return new TargetLineDto(Id, MetricCode, m.Name, m.Unit, ProjectId, DepartmentId, AgencyPartnerId, TargetPeriods.Label(periodType, start), start,
                DateOnly.FromDateTime(PeriodEnd), TargetValue);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- write

    public async Task<TargetPlanDto> CreateAsync(TargetPlanRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetManage);
        var le = r.LegalEntityId is { } x
            ? me.LegalEntityIds.Contains(x) ? x : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
            : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
        var code = Input.Code(r.PlanCode, "planCode");
        var periodType = Input.OneOf(r.PeriodType, "periodType", PeriodTypes);
        var title = Input.Text(r.Title, "title", 255);
        var lines = await ValidateLinesAsync(le, periodType, r.Lines ?? [], ct);
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM rpt.TargetPlan WHERE LegalEntityId = @le AND PlanCode = @code AND IsDeleted = 0;", new { le, code }) > 0)
            throw new ConflictException("Mã kế hoạch đã có – tạo phiên bản mới từ kế hoạch đã duyệt.", "RPT_TARGET_PLAN_EXISTS");
        var id = await Db.InTransactionAsync(async () =>
        {
            var newId = await ScalarAsync<long>("""
                INSERT INTO rpt.TargetPlan (TenantId, LegalEntityId, PlanCode, VersionNo, Title, PeriodType, Note, Status, CreatedBy)
                VALUES (@TenantId, @le, @code, 1, @title, @periodType, @note, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, le, code, title, periodType, note = Input.Optional(r.Note, "note", 2000), me.UserId });
            await InsertLinesAsync(newId, lines);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { code, version = 1, periodType, lines = lines.Count }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<TargetPlanDto> UpdateAsync(long id, TargetPlanRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetManage);
        var rv = RowVersion(r.RowVersion);
        var p = await GetAsync(id, ct);
        if (p.Status != "DRAFT") throw new BusinessRuleException("RPT_TARGET_LOCKED", "Chỉ sửa kế hoạch nháp; kế hoạch đã duyệt sửa bằng phiên bản mới.");
        var title = Input.Text(r.Title, "title", 255);
        var lines = await ValidateLinesAsync(p.LegalEntityId, p.PeriodType, r.Lines ?? [], ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE rpt.TargetPlan SET Title = @title, Note = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { title, note = Input.Optional(r.Note, "note", 2000), me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM rpt.TargetLine WHERE PlanId = @id;", new { id });
            await InsertLinesAsync(id, lines);
            await audit.WriteAsync("UPDATE", Entity, id, before: new { p.Title, lines = p.LineCount, total = p.Lines.Sum(l => l.TargetValue) },
                after: new { title, lines = lines.Count, total = lines.Sum(l => l.Value) }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<TargetPlanDto> SubmitAsync(long id, TargetAction r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetManage);
        var rv = RowVersion(r.RowVersion);
        var p = await GetAsync(id, ct);
        if (p.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình kế hoạch nháp.");
        if (p.Lines.Count == 0) throw new BusinessRuleException("RPT_TARGET_EMPTY", "Kế hoạch chưa có dòng chỉ tiêu.");
        await EnsureNoOverlapAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE rpt.TargetPlan SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), StatusReason = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(TargetWorkflowHandler.Type, id, $"Kế hoạch chỉ tiêu {p.PlanCode} v{p.VersionNo} – {p.Title}",
                $"{p.PlanCode}-v{p.VersionNo}", null, p.LegalEntityId, TargetWorkflowHandler.Standard,
                new[] { p.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { p.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<TargetPlanDto> CancelAsync(long id, TargetAction r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetManage);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var p = await GetAsync(id, ct);
        if (p.Status is not ("DRAFT" or "PENDING_APPROVAL")) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy kế hoạch nháp hoặc chờ duyệt.");
        await Db.InTransactionAsync(async () =>
        {
            if (p.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(TargetWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE rpt.TargetPlan SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, p.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", Entity, id, before: new { p.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A new DRAFT version copied from the approved one (the approved version stays in force until the new one is approved).</summary>
    public async Task<TargetPlanDto> NewVersionAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetManage);
        var p = await GetAsync(id, ct);
        if (p.Status != "APPROVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ tạo phiên bản mới từ kế hoạch đang hiệu lực (đã duyệt).");
        if (await ScalarAsync<int>("""
                SELECT COUNT(*) FROM rpt.TargetPlan WHERE LegalEntityId = @LegalEntityId AND PlanCode = @PlanCode AND IsDeleted = 0
                AND Status IN ('DRAFT', 'PENDING_APPROVAL');
                """, new { p.LegalEntityId, p.PlanCode }) > 0)
            throw new BusinessRuleException("RPT_TARGET_VERSION_OPEN", "Đã có phiên bản nháp / chờ duyệt của kế hoạch này.");
        var newId = await Db.InTransactionAsync(async () =>
        {
            var version = await ScalarAsync<short>("SELECT CAST(MAX(VersionNo) + 1 AS smallint) FROM rpt.TargetPlan WHERE LegalEntityId = @LegalEntityId AND PlanCode = @PlanCode;",
                new { p.LegalEntityId, p.PlanCode });
            var nid = await ScalarAsync<long>("""
                INSERT INTO rpt.TargetPlan (TenantId, LegalEntityId, PlanCode, VersionNo, Title, PeriodType, Note, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @PlanCode, @version, @Title, @PeriodType, @Note, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, p.LegalEntityId, p.PlanCode, version, p.Title, p.PeriodType, p.Note, me.UserId });
            await ExecAsync("""
                INSERT INTO rpt.TargetLine (TenantId, PlanId, MetricCode, ProjectId, DepartmentId, AgencyPartnerId, PeriodStart, PeriodEnd, TargetValue, CreatedBy)
                SELECT TenantId, @nid, MetricCode, ProjectId, DepartmentId, AgencyPartnerId, PeriodStart, PeriodEnd, TargetValue, @UserId
                FROM rpt.TargetLine WHERE PlanId = @id;
                """, new { nid, id, me.UserId });
            await audit.WriteAsync("NEW_VERSION", Entity, nid, after: new { p.PlanCode, version, fromPlanId = id }, legalEntityId: p.LegalEntityId, ct: ct);
            return nid;
        }, ct: ct);
        return await GetAsync(newId, ct);
    }

    /// <summary>Reads an uploaded plan (Excel / CSV) into lines for the grid; nothing is stored.</summary>
    public async Task<TargetImportDto> ParseImportAsync(long? legalEntityId, string? periodType, string fileName, byte[] content, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.TargetManage);
        var pt = Input.OneOf(periodType, "periodType", PeriodTypes);
        var le = legalEntityId ?? (me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân."));
        if (!me.LegalEntityIds.Contains(le)) throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.");
        var (lines, errors) = TargetFile.Read(fileName, content, pt);
        var resolved = new List<TargetLineInput>();
        var all = errors.ToList();
        foreach (var (line, input) in lines)
        {
            if (input.ProjectCode is { } pc)
            {
                var p = await projects.FindProjectByCodeAsync(le, pc, ct);
                if (p is null) { all.Add(new TargetImportError(line, "PROJECT", $"Không có dự án mã {pc} trong pháp nhân.")); continue; }
                resolved.Add(input with { ProjectId = p.Id });
            }
            else resolved.Add(input);
        }
        return new TargetImportDto(resolved, all);
    }

    private sealed record ValidLine(string Metric, long? ProjectId, long? DepartmentId, long? AgencyPartnerId, DateOnly Start, DateOnly End, decimal Value);

    private async Task<List<ValidLine>> ValidateLinesAsync(long le, string periodType, IReadOnlyList<TargetLineInput> lines, CancellationToken ct)
    {
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng.");
        var result = new List<ValidLine>();
        var keys = new HashSet<(string, long?, long?, long?, DateOnly)>();
        var departments = lines.Any(l => l.DepartmentId is not null) ? (await audience.DepartmentsAsync(ct)).Select(d => d.Id).ToHashSet() : [];
        var partnerIds = lines.Where(l => l.AgencyPartnerId is not null).Select(l => l.AgencyPartnerId!.Value).Distinct().ToList();
        var partners = partnerIds.Count == 0 ? new Dictionary<long, string>() : await agencies.NamesAsync(partnerIds, ct);
        var projectOk = new Dictionary<long, bool>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var f = $"lines[{i}]";
            var metric = (l.MetricCode ?? "").Trim().ToUpperInvariant();
            if (!Targetable.ContainsKey(metric)) throw ValidationException.For($"{f}.metricCode", $"Chỉ số đặt chỉ tiêu được: {string.Join(", ", Targetable.Keys)}.");
            var (start, end) = TargetPeriods.Parse(periodType, l.Period) ?? throw ValidationException.For($"{f}.period",
                periodType switch { "MONTH" => "Kỳ tháng dạng yyyy-MM.", "QUARTER" => "Kỳ quý dạng yyyy-Qn.", _ => "Kỳ năm dạng yyyy." });
            var value = Input.Required(l.TargetValue, $"{f}.targetValue");
            if (value < 0) throw ValidationException.For($"{f}.targetValue", "Giá trị chỉ tiêu không âm.");
            if (MetricOf(metric).Unit == "COUNT" && value != Math.Round(value)) throw ValidationException.For($"{f}.targetValue", "Chỉ tiêu đếm là số nguyên.");
            if (l.DepartmentId is not null && l.AgencyPartnerId is not null)
                throw ValidationException.For($"{f}.agencyPartnerId", "Một dòng theo phòng ban HOẶC đại lý, không cả hai.");
            if (l.ProjectId is { } pid)
            {
                if (!projectOk.TryGetValue(pid, out var ok)) projectOk[pid] = ok = (await projects.GetProjectAsync(pid, ct))?.LegalEntityId == le;
                if (!ok) throw new BusinessRuleException("RPT_TARGET_PROJECT_INVALID", "Dự án không thuộc pháp nhân của kế hoạch.");
            }
            if (l.DepartmentId is { } did && !departments.Contains(did)) throw ValidationException.For($"{f}.departmentId", "Phòng ban không tồn tại / đã ngừng.");
            if (l.AgencyPartnerId is { } aid && !partners.ContainsKey(aid)) throw ValidationException.For($"{f}.agencyPartnerId", "Đại lý không tồn tại.");
            if (!keys.Add((metric, l.ProjectId, l.DepartmentId, l.AgencyPartnerId, start)))
                throw ValidationException.For($"{f}.period", "Trùng chỉ số / phạm vi / kỳ trong kế hoạch.");
            result.Add(new ValidLine(metric, l.ProjectId, l.DepartmentId, l.AgencyPartnerId, start, end, Math.Round(value, 0)));
        }
        return result;
    }

    private async Task InsertLinesAsync(long planId, IReadOnlyList<ValidLine> lines)
    {
        foreach (var l in lines)
            await ExecAsync("""
                INSERT INTO rpt.TargetLine (TenantId, PlanId, MetricCode, ProjectId, DepartmentId, AgencyPartnerId, PeriodStart, PeriodEnd, TargetValue, CreatedBy)
                VALUES (@TenantId, @planId, @Metric, @ProjectId, @DepartmentId, @AgencyPartnerId, @Start, @End, @Value, @UserId);
                """, new { me.TenantId, planId, l.Metric, l.ProjectId, l.DepartmentId, l.AgencyPartnerId, l.Start, l.End, l.Value, me.UserId });
    }

    internal Task EnsureNoOverlapAsync(long planId) => new TargetOverlapCheck(Db).EnsureAsync(planId);

    internal static long RowVersion(string? value) =>
        string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");
}

/// <summary>Overlap guard shared by <see cref="TargetService"/> (submit) and <see cref="TargetWorkflowHandler"/> (approve). A separate class so the
/// workflow handler does not depend on TargetService (which depends on IWorkflowEngine, which resolves every handler – a DI cycle).</summary>
public sealed class TargetOverlapCheck(IDbSession db) : RepositoryBase(db)
{
    /// <summary>Refuses a plan whose lines overlap an APPROVED target of another plan code for the same metric and scope (same code = superseded).</summary>
    public async Task EnsureAsync(long planId)
    {
        var clash = await FirstAsync<(string MetricCode, string PlanCode, short VersionNo)>("""
            SELECT TOP (1) l.MetricCode, o.PlanCode, o.VersionNo
            FROM rpt.TargetLine l JOIN rpt.TargetPlan p ON p.Id = l.PlanId
            JOIN rpt.TargetPlan o ON o.LegalEntityId = p.LegalEntityId AND o.PlanCode <> p.PlanCode AND o.Status = 'APPROVED' AND o.IsDeleted = 0
            JOIN rpt.TargetLine x ON x.PlanId = o.Id AND x.MetricCode = l.MetricCode
                AND ISNULL(x.ProjectId, 0) = ISNULL(l.ProjectId, 0) AND ISNULL(x.DepartmentId, 0) = ISNULL(l.DepartmentId, 0)
                AND ISNULL(x.AgencyPartnerId, 0) = ISNULL(l.AgencyPartnerId, 0)
                AND x.PeriodStart <= l.PeriodEnd AND l.PeriodStart <= x.PeriodEnd
            WHERE l.PlanId = @planId;
            """, new { planId });
        if (clash != default)
            throw new BusinessRuleException("RPT_TARGET_OVERLAP",
                $"Chỉ tiêu {clash.MetricCode} trùng kỳ / phạm vi với kế hoạch đã duyệt {clash.PlanCode} v{clash.VersionNo} – sửa kế hoạch đó bằng phiên bản mới.");
    }
}

/// <summary>Approval of a target plan (workflow TARGET_PLAN): approved → APPROVED (previous approved version of the code → SUPERSEDED), never by its
/// author; rejected / returned / withdrawn → DRAFT.</summary>
public sealed class TargetWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "TARGET_PLAN";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt kế hoạch chỉ tiêu", "M19", ReportingPermissions.TargetApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập kế hoạch không tự duyệt.", p.CreatedBy);   // ADR-129
        await new TargetOverlapCheck(Db).EnsureAsync(p.Id);
        var superseded = await ScalarAsync<long?>("""
            DECLARE @s TABLE (Id bigint);  -- OUTPUT ... INTO: rpt.TargetPlan has a trigger
            UPDATE rpt.TargetPlan SET Status = 'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            OUTPUT inserted.Id INTO @s
            WHERE LegalEntityId = @LegalEntityId AND PlanCode = @PlanCode AND Status = 'APPROVED' AND IsDeleted = 0;
            SELECT TOP (1) Id FROM @s;
            """, new { o.ActorUserId, p.LegalEntityId, p.PlanCode });
        await SetAsync(o, p, "APPROVED", "APPROVE", true, ct, superseded, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private sealed record Plan(long Id, long LegalEntityId, string PlanCode, string Status, long? CreatedBy);

    private async Task<Plan> LoadAsync(long id)
    {
        var p = await FirstAsync<Plan>("SELECT Id, LegalEntityId, PlanCode, Status, CreatedBy FROM rpt.TargetPlan WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;",
            new { id }) ?? throw new NotFoundException("Kế hoạch chỉ tiêu", id);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Kế hoạch không ở trạng thái chờ duyệt.");
        return p;
    }

    private async Task SetAsync(WorkflowOutcome o, Plan p, string to, string action, bool approve, CancellationToken ct, long? superseded = null, bool self = false)
    {
        await ExecAsync("""
            UPDATE rpt.TargetPlan SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, StatusReason = CASE WHEN @approve = 1 THEN NULL ELSE @Comment END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, o.Comment, p.Id });
        await audit.WriteAsync(action, TargetService.Entity, p.Id, before: new { p.Status },
            after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId, supersededPlanId = superseded }, legalEntityId: p.LegalEntityId, ct: ct);
    }
}
