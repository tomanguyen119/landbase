using LandBase.Modules.Handover.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

public sealed record PlanRequest(long? ProjectId, string? PlanName, DateOnly? PlannedStart, DateOnly? PlannedEnd, long? OwnerUserId, string? Note);
public sealed record PlanActionRequest(string? RowVersion, string? Reason);
public sealed record PlanListQuery(long? ProjectId, string? Status, int Page = 1, int PageSize = 50);

public sealed record PlanDto(long Id, string PlanNo, long LegalEntityId, long ProjectId, string PlanName, DateOnly PlannedStart, DateOnly PlannedEnd,
    long OwnerUserId, string? Note, string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? CloseReason,
    long? CreatedBy, DateTime CreatedAt, int ItemCount, int HandedOverCount, string RowVersion);

/// <summary>
/// Handover plans of M21 (10 §7.2 step 1, ADR-022): a plan of a project is drafted, submitted to workflow HANDOVER_PLAN and approved by
/// someone other than its author; units are added only to an approved plan.
/// </summary>
public sealed class PlanService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IUserDirectory users, IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "hdo.HandoverPlan";

    public async Task<PlanDto> CreateAsync(PlanRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanManage);
        var projectId = Input.Required(r.ProjectId, "projectId");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(HandoverPermissions.PlanManage, ct)).Allows(projectId))
            throw new NotFoundException("Dự án", projectId);
        var name = Input.Text(r.PlanName, "planName", 255);
        var start = Input.Required(r.PlannedStart, "plannedStart");
        var end = Input.Required(r.PlannedEnd, "plannedEnd");
        if (end < start) throw ValidationException.For("plannedEnd", "Ngày kết thúc không được trước ngày bắt đầu.");
        var owner = Input.Required(r.OwnerUserId, "ownerUserId");
        var u = (await users.GetUsersAsync([owner], ct)).FirstOrDefault();
        if (u is null || !u.IsActive || u.UserType != "INTERNAL") throw ValidationException.For("ownerUserId", "Người phụ trách phải là người dùng nội bộ đang hoạt động.");
        var note = Input.Optional(r.Note, "note", 2000);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"KHBG{await ScalarAsync<long>("SELECT NEXT VALUE FOR hdo.PlanNo;"):000000}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO hdo.HandoverPlan (TenantId, LegalEntityId, PlanNo, ProjectId, PlanName, PlannedStart, PlannedEnd, OwnerUserId, Note, Status, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @no, @projectId, @name, @start, @end, @owner, @note, 'DRAFT', @UserId);
                """, new { me.TenantId, project.LegalEntityId, no, projectId, name, start, end, owner, note, me.UserId });
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, projectId, name, start, end, owner }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<PlanDto> SubmitAsync(long id, PlanActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanManage);
        var rv = Input.RowVersion(r.RowVersion);
        var p = await LoadAsync(id, HandoverPermissions.PlanManage, ct);
        if (p.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình duyệt kế hoạch nháp.");
        if (p.PlannedEnd < clock.BusinessToday) throw new BusinessRuleException("HDO_PLAN_EXPIRED", "Kế hoạch đã qua ngày kết thúc – sửa ngày trước khi trình.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.HandoverPlan SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(PlanWorkflowHandler.Type, id, $"Kế hoạch bàn giao {p.PlanNo} – {p.PlanName}", p.PlanNo, null,
                p.LegalEntityId, PlanWorkflowHandler.Standard, new[] { p.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { p.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Cancels a plan that has no unit in it (draft, pending – the approval is withdrawn – or approved).</summary>
    public async Task<PlanDto> CancelAsync(long id, PlanActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanManage);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var p = await LoadAsync(id, HandoverPermissions.PlanManage, ct);
        if (p.Status is not ("DRAFT" or "PENDING_APPROVAL" or "APPROVED") || p.ItemCount > 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy kế hoạch chưa có căn nào.");
        await Db.InTransactionAsync(async () =>
        {
            if (p.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(PlanWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE hdo.HandoverPlan SET Status = 'CANCELLED', CloseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND RowVersion = @rv;
                    """, new { reason, me.UserId, id, p.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", Entity, id, before: new { p.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<PlanDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanView);
        return Map(await LoadAsync(id, HandoverPermissions.PlanView, ct));
    }

    public async Task<PagedResult<PlanDto>> ListAsync(PlanListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanView);
        var scope = await access.ForPermissionAsync(HandoverPermissions.PlanView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.ProjectId, status = Input.OptionalOneOf(q.Status, "status", HandoverStatus.PlanStatuses), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE p.IsDeleted = 0 AND (@all = 1 OR p.ProjectId IN @projectIds) AND (@ProjectId IS NULL OR p.ProjectId = @ProjectId)
              AND (@status IS NULL OR p.Status = @status)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM hdo.HandoverPlan p {where};", p);
        var rows = await QueryAsync<Row>($"{Select} {where} ORDER BY p.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p);
        return new PagedResult<PlanDto>(rows.Select(Map).ToList(), page, size, total);
    }

    internal async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var p = await FirstAsync<Row>($"{Select} WHERE p.Id = @id AND p.IsDeleted = 0;", new { id });
        if (p is null || !(await access.ForPermissionAsync(permission, ct)).Allows(p.ProjectId)) throw new NotFoundException("Kế hoạch bàn giao", id);
        return p;
    }

    private static PlanDto Map(Row p) => new(p.Id, p.PlanNo, p.LegalEntityId, p.ProjectId, p.PlanName, p.PlannedStart, p.PlannedEnd, p.OwnerUserId, p.Note,
        p.Status, p.SubmittedBy, p.SubmittedAt, p.ApprovedBy, p.ApprovedAt, p.CloseReason, p.CreatedBy, p.CreatedAt, p.ItemCount, p.HandedOverCount,
        Convert.ToBase64String(p.RowVersion));

    internal const string Select = """
        SELECT p.Id, p.PlanNo, p.LegalEntityId, p.ProjectId, p.PlanName, p.PlannedStart, p.PlannedEnd, p.OwnerUserId, p.Note, p.Status, p.SubmittedBy,
               p.SubmittedAt, p.ApprovedBy, p.ApprovedAt, p.CloseReason, p.CreatedBy, p.CreatedAt,
               (SELECT COUNT(*) FROM hdo.HandoverItem i WHERE i.PlanId = p.Id AND i.IsDeleted = 0) AS ItemCount,
               (SELECT COUNT(*) FROM hdo.HandoverItem i WHERE i.PlanId = p.Id AND i.IsDeleted = 0 AND i.Status = 'HANDED_OVER') AS HandedOverCount,
               p.RowVersion
        FROM hdo.HandoverPlan p
        """;

    internal sealed record Row(long Id, string PlanNo, long LegalEntityId, long ProjectId, string PlanName, DateOnly PlannedStart, DateOnly PlannedEnd,
        long OwnerUserId, string? Note, string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? CloseReason,
        long? CreatedBy, DateTime CreatedAt, int ItemCount, int HandedOverCount, byte[] RowVersion);
}

/// <summary>Approval of a handover plan (workflow HANDOVER_PLAN): approved → APPROVED, never by the plan's author; rejected / returned → DRAFT.</summary>
public sealed class PlanWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "HANDOVER_PLAN";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt kế hoạch bàn giao", HandoverModule.Code, HandoverPermissions.PlanApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập kế hoạch không tự duyệt.", p.CreatedBy);   // ADR-129
        await SetAsync(o, p, "APPROVED", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy)> LoadAsync(long id)
    {
        var p = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, Status, CreatedBy FROM hdo.HandoverPlan WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (p == default) throw new NotFoundException("Kế hoạch bàn giao", id);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Kế hoạch không ở trạng thái chờ duyệt.");
        return p;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy) p, string to, string action, bool approve,
        CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE hdo.HandoverPlan SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, p.Id });
        await audit.WriteAsync(action, PlanService.Entity, p.Id, before: new { p.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: p.LegalEntityId, ct: ct);
    }
}
