using LandBase.Modules.Budget.Contracts;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Budget;

public sealed record BudgetLineInput(string? CostCode, string? Description, decimal? Amount);
public sealed record BudgetInput(long? ProjectId, string? Title, string? Note, IReadOnlyList<BudgetLineInput>? Lines, string? RowVersion = null);
public sealed record BudgetActionRequest(string? RowVersion, string? Reason = null);

public sealed record BudgetLineDto(long Id, short Seq, string CostCode, string Description, decimal Amount);
public sealed record BudgetDto(long Id, long LegalEntityId, string BudgetNo, long ProjectId, short VersionNo, string Title, string? Note, decimal TotalAmount,
    string Status, long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason,
    string RowVersion, IReadOnlyList<BudgetLineDto> Lines);
/// <summary>LD-020 measures of a project (<see cref="BudgetMeasures"/>): Budget (approved version), Committed, Actual, Paid, Remaining =
/// Budget − max(Committed, Actual); OverBudget = Remaining below zero. CommittedPercent = Committed / Budget. OrderCount = orders and contractor
/// contracts counted in Committed.</summary>
public sealed record BudgetComparison(long ProjectId, long? BudgetId, short? VersionNo, decimal BudgetAmount, decimal CommittedAmount, decimal ActualAmount,
    decimal PaidAmount, decimal ReceivedAmount, decimal RemainingAmount, decimal? CommittedPercent, int OrderCount, bool OverBudget,
    IReadOnlyList<CostCodeComparison> Lines);

/// <summary>One cost code: the same LD-020 measures (ADR-040). InBudget = false: committed / actual under a code the approved budget does not have;
/// CostCode null: items without a code.</summary>
public sealed record CostCodeComparison(string? CostCode, string? Description, decimal BudgetAmount, decimal CommittedAmount, decimal ActualAmount,
    decimal PaidAmount, decimal ReceivedAmount, decimal RemainingAmount, bool InBudget, bool OverBudget);

/// <summary>
/// Budget versions of a project (M18 slice 1, ADR-032). Lines carry company-declared cost codes (no default list, BQ-142). A version is approved
/// through workflow BUDGET, never by its author; approving it supersedes the version in force. One open (draft / pending) version per project.
/// The comparison is project-level and per cost code (ADR-040) and shows the LD-020 measures of <see cref="IBudgetMeasures"/> (views of V178) – never
/// a definition of its own.
/// </summary>
public sealed class BudgetService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IBudgetMeasures measures, IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "bud.Budget";
    public const int MaxLines = 300;

    public async Task<BudgetDto> CreateAsync(BudgetInput r, CancellationToken ct = default)
    {
        permissions.Ensure(BudgetPermissions.BudgetManage);
        var projectId = Input.Required(r.ProjectId, "projectId");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(BudgetPermissions.BudgetManage, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        var (title, note, lines) = (Input.Text(r.Title, "title", 255), Input.Optional(r.Note, "note", 2000), Lines(r.Lines));
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM bud.Budget WITH (UPDLOCK, HOLDLOCK)
                    WHERE ProjectId = @projectId AND Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0;
                    """, new { projectId }) > 0)
                throw new BusinessRuleException("BUD_OPEN_VERSION", "Dự án đang có phiên bản ngân sách nháp hoặc chờ duyệt.");
            var version = (short)(await ScalarAsync<int>("SELECT ISNULL(MAX(VersionNo), 0) FROM bud.Budget WHERE ProjectId = @projectId;", new { projectId }) + 1);
            var no = $"NS{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR bud.DocNo;"):D5}";
            var total = lines.Sum(l => l.Amount);
            var newId = await ScalarAsync<long>("""
                INSERT INTO bud.Budget (TenantId, LegalEntityId, BudgetNo, ProjectId, VersionNo, Title, Note, TotalAmount, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @projectId, @version, @title, @note, @total, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, project.LegalEntityId, no, projectId, version, title, note, total, me.UserId });
            await InsertLinesAsync(newId, lines);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, projectId, version, title, total }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<BudgetDto> UpdateAsync(long id, BudgetInput r, CancellationToken ct = default)
    {
        permissions.Ensure(BudgetPermissions.BudgetManage);
        var rv = RowVersion(r.RowVersion);
        var b = await LoadAsync(id, BudgetPermissions.BudgetManage, ct);
        if (b.Status != "DRAFT") throw new BusinessRuleException("BUD_LOCKED", "Chỉ sửa ngân sách nháp.");
        var (title, note, lines) = (Input.Text(r.Title, "title", 255), Input.Optional(r.Note, "note", 2000), Lines(r.Lines));
        var total = lines.Sum(l => l.Amount);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE bud.Budget SET Title = @title, Note = @note, TotalAmount = @total, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { title, note, total, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM bud.BudgetLine WHERE BudgetId = @id;", new { id });
            await InsertLinesAsync(id, lines);
            await audit.WriteAsync("UPDATE", Entity, id, before: new { b.Title, b.TotalAmount }, after: new { title, total }, legalEntityId: b.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → PENDING_APPROVAL (workflow BUDGET, amount = total; the author never approves).</summary>
    public async Task<BudgetDto> SubmitAsync(long id, BudgetActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(BudgetPermissions.BudgetManage);
        var rv = RowVersion(r.RowVersion);
        var b = await LoadAsync(id, BudgetPermissions.BudgetManage, ct);
        if (b.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình ngân sách nháp.");
        if (b.Lines.Count == 0 || b.TotalAmount <= 0) throw new BusinessRuleException("BUD_EMPTY", "Ngân sách cần ít nhất một dòng có giá trị.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE bud.Budget SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), StatusReason = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(BudgetWorkflowHandler.Type, id, $"Ngân sách {b.BudgetNo} v{b.VersionNo} – {b.Title}", b.BudgetNo,
                b.TotalAmount, b.LegalEntityId, BudgetWorkflowHandler.Standard, new[] { b.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { b.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: b.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT / PENDING_APPROVAL (approval withdrawn) → CANCELLED with a reason. An approved version is replaced by approving a new one.</summary>
    public async Task<BudgetDto> CancelAsync(long id, BudgetActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(BudgetPermissions.BudgetManage);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var b = await LoadAsync(id, BudgetPermissions.BudgetManage, ct);
        if (b.Status is not ("DRAFT" or "PENDING_APPROVAL")) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy ngân sách nháp hoặc chờ duyệt.");
        await Db.InTransactionAsync(async () =>
        {
            if (b.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(BudgetWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE bud.Budget SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, b.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", Entity, id, before: new { b.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: b.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public Task<BudgetDto> GetAsync(long id, CancellationToken ct = default) => LoadAsync(id, BudgetPermissions.BudgetView, ct);

    public async Task<IReadOnlyList<BudgetDto>> ListAsync(long? projectId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(BudgetPermissions.BudgetView);
        var scope = await access.ForPermissionAsync(BudgetPermissions.BudgetView, ct);
        return (await QueryAsync<Row>(Select + "\n" + """
             WHERE b.IsDeleted = 0 AND (@all = 1 OR b.ProjectId IN @projectIds) AND (@projectId IS NULL OR b.ProjectId = @projectId)
               AND (@status IS NULL OR b.Status = @status)
             ORDER BY b.ProjectId, b.VersionNo DESC;
             """, new { all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId,
            status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant() })).Select(x => x.ToDto([])).ToList();
    }

    /// <summary>
    /// ADR-105: who may look up cost codes for a picker – budget people and the screens that carry a cost code (purchase request / order lines,
    /// supplier invoices, payment requests, plan-vs-actual). Project scope = the union of the scopes of the permissions held.
    /// </summary>
    public static readonly string[] CostCodeLookupPermissions =
        [BudgetPermissions.BudgetView, BudgetPermissions.BudgetManage, ProcurementPermissions.RequestCreate, ProcurementPermissions.OrderCreate,
         ProcurementPermissions.InvoiceRecord, "fin.payment.request", "rpt.dashboard.view"];

    /// <summary>
    /// ADR-105 cost-code lookup (read-only): codes of the non-cancelled budget lines of the projects in scope whose code or description contains the text,
    /// one row per code; codes of the given project's approved budget first. Code and description only – never amounts.
    /// </summary>
    public async Task<IReadOnlyList<BudgetCostCode>> LookupCostCodesAsync(long? projectId, string? q, CancellationToken ct = default)
    {
        var held = CostCodeLookupPermissions.Where(permissions.Has).ToList();
        if (held.Count == 0) permissions.Ensure(BudgetPermissions.BudgetView);
        var all = false;
        var ids = new HashSet<long>();
        foreach (var code in held)
        {
            var s = await access.ForPermissionAsync(code, ct);
            if (s.All) { all = true; break; }
            ids.UnionWith(s.ProjectIds);
        }
        if (!all && ids.Count == 0) return [];
        return (await QueryAsync<BudgetCostCode>("""
            SELECT TOP (30) x.CostCode, x.Description, x.InApprovedBudget FROM (
                SELECT l.CostCode, l.Description,
                       CAST(CASE WHEN b.Status = 'APPROVED' AND b.ProjectId = @projectId THEN 1 ELSE 0 END AS bit) AS InApprovedBudget,
                       ROW_NUMBER() OVER (PARTITION BY l.CostCode
                           ORDER BY CASE WHEN b.Status = 'APPROVED' AND b.ProjectId = @projectId THEN 0 WHEN b.ProjectId = @projectId THEN 1 ELSE 2 END,
                                    l.Id DESC) AS rn
                FROM bud.BudgetLine l JOIN bud.Budget b ON b.Id = l.BudgetId
                WHERE b.IsDeleted = 0 AND b.Status <> 'CANCELLED' AND (@all = 1 OR b.ProjectId IN @projectIds)
                  AND (@search IS NULL OR l.CostCode LIKE @search OR l.Description LIKE @search)) x
            WHERE x.rn = 1
            ORDER BY x.InApprovedBudget DESC, x.CostCode;
            """, new { projectId, all, projectIds = ids.DefaultIfEmpty(-1).ToArray(), search = Like(q) })).ToList();
    }

    /// <summary>LD-020 measures of a project, in total and per cost code (descriptions from the approved budget lines).</summary>
    public async Task<BudgetComparison> CompareAsync(long projectId, CancellationToken ct = default)
    {
        permissions.Ensure(BudgetPermissions.BudgetView);
        if (!(await access.ForPermissionAsync(BudgetPermissions.BudgetView, ct)).Allows(projectId) || await projects.GetProjectAsync(projectId, ct) is null)
            throw new NotFoundException("Dự án", projectId);
        var m = await measures.ForProjectAsync(projectId, ct);
        var budgetLines = m.BudgetId is not { } budgetId ? new Dictionary<string, (short Seq, string Description)>(StringComparer.OrdinalIgnoreCase)
            : (await QueryAsync<(string CostCode, short Seq, string Description)>("SELECT CostCode, Seq, Description FROM bud.BudgetLine WHERE BudgetId = @budgetId;",
                new { budgetId })).ToDictionary(x => x.CostCode, x => (x.Seq, x.Description), StringComparer.OrdinalIgnoreCase);
        (short Seq, string Description)? Line(string? code) => code is not null && budgetLines.TryGetValue(code, out var b) ? b : null;
        var lines = (await measures.ByCostCodeAsync(projectId, ct))
            .OrderBy(l => Line(l.CostCode)?.Seq ?? short.MaxValue).ThenBy(l => l.CostCode is null).ThenBy(l => l.CostCode, StringComparer.OrdinalIgnoreCase)
            .Select(l => new CostCodeComparison(l.CostCode, Line(l.CostCode)?.Description, l.BudgetAmount, l.CommittedAmount, l.ActualAmount, l.PaidAmount,
                l.ReceivedAmount, l.RemainingAmount, l.InBudget, l.OverBudget))
            .ToList();
        return new BudgetComparison(projectId, m.BudgetId, m.VersionNo, m.BudgetAmount, m.CommittedAmount, m.ActualAmount, m.PaidAmount, m.ReceivedAmount,
            m.RemainingAmount, m.BudgetAmount > 0 ? Math.Round(m.CommittedAmount * 100m / m.BudgetAmount, 2) : null, m.CommitmentCount, m.OverBudget, lines);
    }

    private const string Select = """
        SELECT b.Id, b.LegalEntityId, b.BudgetNo, b.ProjectId, b.VersionNo, b.Title, b.Note, b.TotalAmount, b.Status, b.CreatedBy, b.CreatedAt, b.SubmittedBy,
               b.SubmittedAt, b.ApprovedBy, b.ApprovedAt, b.StatusReason, CONVERT(varchar(20), CAST(b.RowVersion AS bigint)) AS RowVersion
        FROM bud.Budget b
        """;

    private sealed record Row(long Id, long LegalEntityId, string BudgetNo, long ProjectId, short VersionNo, string Title, string? Note, decimal TotalAmount,
        string Status, long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt,
        string? StatusReason, string RowVersion)
    {
        public BudgetDto ToDto(IReadOnlyList<BudgetLineDto> lines) => new(Id, LegalEntityId, BudgetNo, ProjectId, VersionNo, Title, Note, TotalAmount, Status,
            CreatedBy, CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, StatusReason, RowVersion, lines);
    }

    private async Task<BudgetDto> LoadAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var r = await FirstAsync<Row>(Select + " WHERE b.Id = @id AND b.IsDeleted = 0;", new { id });
        if (r is null || !(await access.ForPermissionAsync(permission, ct)).Allows(r.ProjectId)) throw new NotFoundException("Ngân sách", id);
        var lines = (await QueryAsync<BudgetLineDto>("SELECT Id, Seq, CostCode, Description, Amount FROM bud.BudgetLine WHERE BudgetId = @id ORDER BY Seq;",
            new { id })).ToList();
        return r.ToDto(lines);
    }

    private sealed record Line(string CostCode, string Description, decimal Amount);

    private static List<Line> Lines(IReadOnlyList<BudgetLineInput>? lines)
    {
        lines ??= [];
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng.");
        var result = lines.Select((l, i) =>
        {
            var amount = Math.Round(Input.Required(l.Amount, $"lines[{i}].amount"), 0);
            if (amount < 0) throw ValidationException.For($"lines[{i}].amount", "Số tiền không âm.");
            return new Line(Input.Code(l.CostCode, $"lines[{i}].costCode"), Input.Text(l.Description, $"lines[{i}].description", 500), amount);
        }).ToList();
        if (result.GroupBy(l => l.CostCode).FirstOrDefault(g => g.Count() > 1) is { } dup)
            throw ValidationException.For("lines", $"Mã chi phí {dup.Key} bị lặp.");
        return result;
    }

    private async Task InsertLinesAsync(long budgetId, IReadOnlyList<Line> lines)
    {
        short seq = 0;
        foreach (var l in lines)
            await ExecAsync("""
                INSERT INTO bud.BudgetLine (TenantId, BudgetId, Seq, CostCode, Description, Amount, CreatedBy)
                VALUES (@TenantId, @budgetId, @seq, @CostCode, @Description, @Amount, @UserId);
                """, new { me.TenantId, budgetId, seq = ++seq, l.CostCode, l.Description, l.Amount, me.UserId });
    }

    internal static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");
}

/// <summary>Approval of a budget version (workflow BUDGET): approved → APPROVED (the version in force becomes SUPERSEDED), never by its author;
/// rejected / returned / withdrawn → DRAFT.</summary>
public sealed class BudgetWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "BUDGET";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt ngân sách dự án", BudgetModule.Code, BudgetPermissions.BudgetApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var b = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập ngân sách không tự duyệt.", b.CreatedBy);   // ADR-129
        var previous = await ScalarAsync<long?>("SELECT Id FROM bud.Budget WITH (UPDLOCK) WHERE ProjectId = @ProjectId AND Status = 'APPROVED' AND IsDeleted = 0;",
            new { b.ProjectId });
        if (previous is { } prev)
        {
            await ExecAsync("UPDATE bud.Budget SET Status = 'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId WHERE Id = @prev;",
                new { o.ActorUserId, prev });
            await audit.WriteAsync("SUPERSEDE", BudgetService.Entity, prev, before: new { Status = "APPROVED" }, after: new { Status = "SUPERSEDED", By = b.Id },
                legalEntityId: b.LegalEntityId, ct: ct);
        }
        await SetAsync(o, b, "APPROVED", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, long ProjectId, string Status, long? CreatedBy)> LoadAsync(long id)
    {
        var b = await FirstAsync<(long Id, long LegalEntityId, long ProjectId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, ProjectId, Status, CreatedBy FROM bud.Budget WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (b == default) throw new NotFoundException("Ngân sách", id);
        if (b.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Ngân sách không ở trạng thái chờ duyệt.");
        return b;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, long ProjectId, string Status, long? CreatedBy) b, string to, string action,
        bool approve, CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE bud.Budget SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, StatusReason = CASE WHEN @approve = 1 THEN NULL ELSE @Comment END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, o.Comment, b.Id });
        await audit.WriteAsync(action, BudgetService.Entity, b.Id, before: new { b.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: b.LegalEntityId, ct: ct);
    }
}
