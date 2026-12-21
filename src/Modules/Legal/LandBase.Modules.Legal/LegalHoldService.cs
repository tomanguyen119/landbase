using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Legal;

public sealed record LegalHoldRequest(long? PropertyId, long? TransactionId, string? Reason, string? LegalBasis, string? ReferenceNo,
    long? ReferenceDocumentId, string? RowVersion = null);
public sealed record LegalHoldActionRequest(string? RowVersion, string? Reason = null);
public sealed record LegalHoldListQuery(long? ProjectId, long? PropertyId, long? TransactionId, string? Status);

public sealed record LegalHoldEventDto(string Action, string? FromStatus, string ToStatus, long? ActorUserId, string? Comment, DateTime CreatedAt);

/// <param name="LiftPending">ACTIVE with a lift request waiting for approval (the hold still applies until the lift is approved).</param>
public sealed record LegalHoldDto(long Id, string HoldNo, long LegalEntityId, long ProjectId, long PropertyId, string? PropertyCode, long? TransactionId,
    string? TransactionNo, string Reason, string LegalBasis, string? ReferenceNo, long? ReferenceDocumentId, string Status, bool LiftPending,
    long? PlacedBy, DateTime? PlacedAt, long? ApprovedBy, DateTime? ApprovedAt, string? LiftReason, long? LiftRequestedBy, DateTime? LiftRequestedAt,
    long? LiftedBy, DateTime? LiftedAt, string? DecisionComment, long? CreatedBy, DateTime CreatedAt, string RowVersion)
{
    public IReadOnlyList<LegalHoldEventDto> History { get; init; } = [];
}

/// <summary>
/// ADR-122 (LD-014): legal hold (lệnh phong tỏa pháp lý) on a unit, or on one transaction of a unit. Drafted by the legal team (lgl.hold.manage),
/// submitted to workflow LGL_HOLD (variant PLACE) and ACTIVE only once a second person approved it (lgl.hold.approve, never the drafter or the
/// submitter). Lifting is four-eyes too: a lift request (variant LIFT) keeps the hold ACTIVE until someone other than the requester approves it.
/// While ACTIVE, other modules refuse the operations of LD-014 through <see cref="ILegalHoldQuery"/> (LEGAL_HOLD_ACTIVE). Every step is in
/// lgl.LegalHoldEvent (append-only) and the audit log; the database trigger (V175) enforces the transitions.
/// </summary>
public sealed class LegalHoldService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    IPropertySalesDirectory properties, ISalesTransactionDirectory transactions, IDocumentDirectory documents, IWorkflowEngine workflow, IAuditLog audit,
    IClock clock) : RepositoryBase(db)
{
    public const string Entity = "lgl.LegalHold";
    public static readonly string[] Statuses = ["DRAFT", "PENDING_APPROVAL", "ACTIVE", "LIFTED", "REJECTED"];
    private static readonly string[] ViewPermissions = [LegalPermissions.HoldManage, LegalPermissions.HoldApprove, LegalPermissions.DocumentView];

    public static string HoldNo(long id) => $"PTPL-{id:000000}";

    public async Task<IReadOnlyList<LegalHoldDto>> ListAsync(LegalHoldListQuery q, CancellationToken ct = default)
    {
        var scope = await ViewScopeAsync(ct);
        if (scope.IsEmpty) return [];
        var status = q.Status?.Trim().ToUpperInvariant();
        if (status is not null && !Statuses.Contains(status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var rows = (await QueryAsync<Row>($"""
            SELECT TOP (500) {Columns} FROM lgl.LegalHold
            WHERE IsDeleted = 0 AND (@All = 1 OR ProjectId IN @Ids) AND (@ProjectId IS NULL OR ProjectId = @ProjectId)
              AND (@PropertyId IS NULL OR PropertyId = @PropertyId) AND (@TransactionId IS NULL OR TransactionId = @TransactionId)
              AND (@status IS NULL OR Status = @status)
            ORDER BY CASE Status WHEN 'ACTIVE' THEN 0 WHEN 'PENDING_APPROVAL' THEN 1 WHEN 'DRAFT' THEN 2 ELSE 3 END, Id DESC;
            """, new { scope.All, Ids = scope.ProjectIds.DefaultIfEmpty(0).ToArray(), q.ProjectId, q.PropertyId, q.TransactionId, status })).ToList();
        return await MapAsync(rows, withHistory: false, ct);
    }

    public async Task<LegalHoldDto> GetAsync(long id, CancellationToken ct = default)
    {
        var scope = await ViewScopeAsync(ct);
        var row = await RowAsync(id);
        if (row is null || !scope.Allows(row.ProjectId)) throw new NotFoundException("Lệnh phong tỏa pháp lý", id);
        return (await MapAsync([row], withHistory: true, ct))[0];
    }

    public async Task<LegalHoldDto> CreateAsync(LegalHoldRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.HoldManage);
        var t = await TargetAsync(r, ct);
        var content = await ContentAsync(r, t.LegalEntityId, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var newId = await ScalarAsync<long>("""
                INSERT lgl.LegalHold (TenantId, LegalEntityId, ProjectId, PropertyId, TransactionId, Reason, LegalBasis, ReferenceNo, ReferenceDocumentId,
                    Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @ProjectId, @PropertyId, @TransactionId, @Reason, @LegalBasis, @ReferenceNo, @ReferenceDocumentId,
                    'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);   -- no OUTPUT: lgl.LegalHold has a trigger
                """, new
            {
                me.TenantId, t.LegalEntityId, t.ProjectId, t.PropertyId, t.TransactionId, content.Reason, content.LegalBasis, content.ReferenceNo,
                content.ReferenceDocumentId, me.UserId,
            });
            await EventAsync(newId, "CREATE", null, "DRAFT", null);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { t.PropertyId, t.TransactionId, content.LegalBasis, content.ReferenceNo },
                legalEntityId: t.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<LegalHoldDto> UpdateAsync(long id, LegalHoldRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.HoldManage);
        var rv = LegalText.RowVersion(r.RowVersion);
        var h = await LoadForManageAsync(id, ct);
        if (h.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ sửa lệnh phong tỏa đang nháp.");
        var content = await ContentAsync(r, h.LegalEntityId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE lgl.LegalHold SET Reason = @Reason, LegalBasis = @LegalBasis, ReferenceNo = @ReferenceNo, ReferenceDocumentId = @ReferenceDocumentId,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND IsDeleted = 0 AND RowVersion = @rv;
                    """, new { content.Reason, content.LegalBasis, content.ReferenceNo, content.ReferenceDocumentId, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await EventAsync(id, "UPDATE", "DRAFT", "DRAFT", null);
            await audit.WriteAsync("UPDATE", Entity, id, before: new { h.LegalBasis, h.ReferenceNo }, after: new { content.LegalBasis, content.ReferenceNo },
                legalEntityId: h.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A draft is soft-deleted (never removed).</summary>
    public async Task DeleteDraftAsync(long id, string? rowVersion, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.HoldManage);
        var rv = LegalText.RowVersion(rowVersion);
        var h = await LoadForManageAsync(id, ct);
        if (h.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ xóa lệnh phong tỏa đang nháp.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE lgl.LegalHold SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND IsDeleted = 0 AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await EventAsync(id, "DELETE", "DRAFT", "DRAFT", null);
            await audit.WriteAsync("DELETE", Entity, id, before: new { h.Status }, after: new { IsDeleted = true }, legalEntityId: h.LegalEntityId, ct: ct);
        }, ct: ct);
    }

    /// <summary>DRAFT → PENDING_APPROVAL; workflow LGL_HOLD variant PLACE (the drafter and the submitter never approve).</summary>
    public async Task<LegalHoldDto> SubmitAsync(long id, LegalHoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.HoldManage);
        var rv = LegalText.RowVersion(r.RowVersion);
        var h = await LoadForManageAsync(id, ct);
        if (h.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình lệnh phong tỏa đang nháp.");
        var now = clock.UtcNow;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE lgl.LegalHold SET Status = 'PENDING_APPROVAL', PlacedBy = @UserId, PlacedAt = @now, DecisionComment = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND IsDeleted = 0 AND RowVersion = @rv;
                    """, new { me.UserId, now, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await EventAsync(id, "SUBMIT", "DRAFT", "PENDING_APPROVAL", null);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { h.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: h.LegalEntityId,
                ct: ct);
            await workflow.SubmitAsync(new WorkflowSubmission(LegalCodes.HoldWorkflow, id, Title(h, "Phong tỏa pháp lý"), HoldNo(id), null, h.LegalEntityId,
                LegalCodes.HoldPlace, new[] { h.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>The submitter withdraws a pending placement: back to DRAFT.</summary>
    public async Task<LegalHoldDto> WithdrawAsync(long id, LegalHoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.HoldManage);
        var rv = LegalText.RowVersion(r.RowVersion);
        var h = await LoadForManageAsync(id, ct);
        if (h.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Lệnh phong tỏa không ở trạng thái chờ duyệt.");
        if (h.PlacedBy != me.UserId) throw new ForbiddenException("Chỉ người trình được rút lệnh phong tỏa.");
        var text = LegalText.Text(r.Reason, "reason", 1000);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE lgl.LegalHold SET Status = 'DRAFT', DecisionComment = @text, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PENDING_APPROVAL' AND RowVersion = @rv;
                    """, new { text, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            // WithdrawAsync does not call the handler: the hold is changed here, in the same transaction.
            await workflow.WithdrawAsync(LegalCodes.HoldWorkflow, id, text, ct);
            await EventAsync(id, "WITHDRAW", "PENDING_APPROVAL", "DRAFT", text);
            await audit.WriteAsync("WITHDRAW", Entity, id, before: new { h.Status }, after: new { Status = "DRAFT", reason = text },
                legalEntityId: h.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Requests lifting an ACTIVE hold (workflow LGL_HOLD variant LIFT). The hold keeps applying until the lift is approved.</summary>
    public async Task<LegalHoldDto> RequestLiftAsync(long id, LegalHoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.HoldManage);
        var rv = LegalText.RowVersion(r.RowVersion);
        var h = await LoadForManageAsync(id, ct);
        if (h.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ gỡ lệnh phong tỏa đang hiệu lực.");
        if (h.LiftRequestedBy is not null) throw new ConflictException("Lệnh phong tỏa đang có đề nghị gỡ chờ duyệt.", "LGL_HOLD_LIFT_PENDING");
        var reason = LegalText.Text(r.Reason, "reason", 2000);
        var now = clock.UtcNow;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE lgl.LegalHold SET LiftReason = @reason, LiftRequestedBy = @UserId, LiftRequestedAt = @now, DecisionComment = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND LiftRequestedBy IS NULL AND RowVersion = @rv;
                    """, new { reason, me.UserId, now, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await EventAsync(id, "LIFT_REQUEST", "ACTIVE", "ACTIVE", reason);
            await audit.WriteAsync("LIFT_REQUEST", Entity, id, after: new { reason }, legalEntityId: h.LegalEntityId, ct: ct);
            await workflow.SubmitAsync(new WorkflowSubmission(LegalCodes.HoldWorkflow, id, Title(h, "Gỡ phong tỏa pháp lý"), HoldNo(id), null, h.LegalEntityId,
                LegalCodes.HoldLift, [me.UserId]), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>The requester withdraws a pending lift request: the hold stays ACTIVE without a request.</summary>
    public async Task<LegalHoldDto> WithdrawLiftAsync(long id, LegalHoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.HoldManage);
        var rv = LegalText.RowVersion(r.RowVersion);
        var h = await LoadForManageAsync(id, ct);
        if (h.Status != "ACTIVE" || h.LiftRequestedBy is null)
            throw new BusinessRuleException("INVALID_TRANSITION", "Lệnh phong tỏa không có đề nghị gỡ chờ duyệt.");
        if (h.LiftRequestedBy != me.UserId) throw new ForbiddenException("Chỉ người đề nghị được rút đề nghị gỡ.");
        var text = LegalText.Text(r.Reason, "reason", 1000);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE lgl.LegalHold SET LiftReason = NULL, LiftRequestedBy = NULL, LiftRequestedAt = NULL, DecisionComment = @text,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND LiftRequestedBy IS NOT NULL AND RowVersion = @rv;
                    """, new { text, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.WithdrawAsync(LegalCodes.HoldWorkflow, id, text, ct);
            await EventAsync(id, "LIFT_WITHDRAW", "ACTIVE", "ACTIVE", text);
            await audit.WriteAsync("LIFT_WITHDRAW", Entity, id, after: new { reason = text }, legalEntityId: h.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private sealed record Target(long LegalEntityId, long ProjectId, long PropertyId, long? TransactionId);
    private sealed record Content(string Reason, string LegalBasis, string? ReferenceNo, long? ReferenceDocumentId);

    private async Task<Target> TargetAsync(LegalHoldRequest r, CancellationToken ct)
    {
        var propertyId = r.PropertyId ?? throw ValidationException.For("propertyId", "Bắt buộc.");
        var p = await properties.GetAsync(propertyId, ct);
        var scope = await access.ForPermissionAsync(LegalPermissions.HoldManage, ct);
        if (p is null || !scope.Allows(p.ProjectId)) throw new NotFoundException("Căn", propertyId);
        if (r.TransactionId is { } txId)
        {
            var t = await transactions.GetAsync(txId, ct);
            if (t is null || t.PropertyId != p.Id) throw ValidationException.For("transactionId", "Giao dịch không thuộc căn này.");
        }
        return new Target(p.LegalEntityId, p.ProjectId, p.Id, r.TransactionId);
    }

    private async Task<Content> ContentAsync(LegalHoldRequest r, long legalEntityId, CancellationToken ct)
    {
        var reason = LegalText.Text(r.Reason, "reason", 2000);
        var basis = LegalText.Text(r.LegalBasis, "legalBasis", 1000);
        var refNo = LegalText.Optional(r.ReferenceNo, "referenceNo", 100);
        if (r.ReferenceDocumentId is { } docId)
        {
            var file = await documents.GetAsync(docId, ct);
            if (file is null) throw ValidationException.For("referenceDocumentId", "Tài liệu không tồn tại.");
            if (file.LegalEntityId != legalEntityId) throw ValidationException.For("referenceDocumentId", "Tài liệu thuộc pháp nhân khác với căn.");
        }
        return new Content(reason, basis, refNo, r.ReferenceDocumentId);
    }

    private async Task<ProjectAccess> ViewScopeAsync(CancellationToken ct)
    {
        var held = ViewPermissions.Where(permissions.Has).ToList();
        if (held.Count == 0) permissions.Ensure(LegalPermissions.HoldManage);   // FORBIDDEN
        var all = false;
        var ids = new HashSet<long>();
        foreach (var p in held)
        {
            var s = await access.ForPermissionAsync(p, ct);
            all |= s.All;
            ids.UnionWith(s.ProjectIds);
        }
        return new ProjectAccess(all, ids);
    }

    private async Task<Row> LoadForManageAsync(long id, CancellationToken ct)
    {
        var row = await RowAsync(id);
        if (row is null || !(await access.ForPermissionAsync(LegalPermissions.HoldManage, ct)).Allows(row.ProjectId))
            throw new NotFoundException("Lệnh phong tỏa pháp lý", id);
        return row;
    }

    private Task<Row?> RowAsync(long id) =>
        FirstAsync<Row>($"SELECT {Columns} FROM lgl.LegalHold WHERE Id = @id AND IsDeleted = 0;", new { id });

    private string Title(Row h, string what)
    {
        var title = $"{what} {HoldNo(h.Id)} – căn #{h.PropertyId}" + (h.TransactionId is { } t ? $", giao dịch #{t}" : "") + $": {h.LegalBasis}";
        return title.Length <= 300 ? title : title[..300];
    }

    private Task EventAsync(long holdId, string action, string? from, string to, string? comment) =>
        ExecAsync("""
            INSERT lgl.LegalHoldEvent (TenantId, HoldId, Action, FromStatus, ToStatus, ActorUserId, Comment)
            VALUES (@TenantId, @holdId, @action, @from, @to, @UserId, @comment);
            """, new { me.TenantId, holdId, action, from, to, me.UserId, comment });

    private async Task<IReadOnlyList<LegalHoldDto>> MapAsync(IReadOnlyList<Row> rows, bool withHistory, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var codes = await properties.CodesAsync(rows.Select(r => r.PropertyId).Distinct().ToList(), ct);
        var txIds = rows.Where(r => r.TransactionId is not null).Select(r => r.TransactionId!.Value).Distinct().ToList();
        var numbers = txIds.Count == 0 ? new Dictionary<long, string>() : await transactions.NumbersAsync(txIds, ct);
        var history = withHistory
            ? (await QueryAsync<(long HoldId, string Action, string? FromStatus, string ToStatus, long? ActorUserId, string? Comment, DateTime CreatedAt)>("""
                SELECT HoldId, Action, FromStatus, ToStatus, ActorUserId, Comment, CreatedAt FROM lgl.LegalHoldEvent WHERE HoldId IN @Ids ORDER BY Id;
                """, new { Ids = rows.Select(r => r.Id).ToArray() })).ToList()
            : [];
        return rows.Select(x => new LegalHoldDto(x.Id, HoldNo(x.Id), x.LegalEntityId, x.ProjectId, x.PropertyId, codes.GetValueOrDefault(x.PropertyId),
            x.TransactionId, x.TransactionId is { } t ? numbers.GetValueOrDefault(t) : null, x.Reason, x.LegalBasis, x.ReferenceNo, x.ReferenceDocumentId,
            x.Status, x.Status == "ACTIVE" && x.LiftRequestedBy is not null, x.PlacedBy, x.PlacedAt, x.ApprovedBy, x.ApprovedAt, x.LiftReason,
            x.LiftRequestedBy, x.LiftRequestedAt, x.LiftedBy, x.LiftedAt, x.DecisionComment, x.CreatedBy, x.CreatedAt, Convert.ToBase64String(x.RowVersion))
        {
            History = history.Where(e => e.HoldId == x.Id).Select(e => new LegalHoldEventDto(e.Action, e.FromStatus, e.ToStatus, e.ActorUserId, e.Comment,
                e.CreatedAt)).ToList(),
        }).ToList();
    }

    internal const string Columns = """
        Id, LegalEntityId, ProjectId, PropertyId, TransactionId, Reason, LegalBasis, ReferenceNo, ReferenceDocumentId, Status, PlacedBy, PlacedAt,
        ApprovedBy, ApprovedAt, LiftReason, LiftRequestedBy, LiftRequestedAt, LiftedBy, LiftedAt, DecisionComment, CreatedBy, CreatedAt, RowVersion
        """;

    internal sealed record Row(long Id, long LegalEntityId, long ProjectId, long PropertyId, long? TransactionId, string Reason, string LegalBasis,
        string? ReferenceNo, long? ReferenceDocumentId, string Status, long? PlacedBy, DateTime? PlacedAt, long? ApprovedBy, DateTime? ApprovedAt,
        string? LiftReason, long? LiftRequestedBy, DateTime? LiftRequestedAt, long? LiftedBy, DateTime? LiftedAt, string? DecisionComment, long? CreatedBy,
        DateTime CreatedAt, byte[] RowVersion);
}

/// <summary>
/// ADR-122: workflow LGL_HOLD. PLACE approved → ACTIVE (approver ≠ drafter / submitter); rejected → REJECTED; returned / withdrawn → DRAFT.
/// LIFT approved → LIFTED (approver ≠ lift requester); rejected / returned / withdrawn → the hold stays ACTIVE and the request is cleared.
/// The variant is read from the hold itself (PENDING_APPROVAL = placement, ACTIVE with a lift request = lifting).
/// </summary>
public sealed class LegalHoldWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public string DocumentType => LegalCodes.HoldWorkflow;

    public static WorkflowDocumentType Registration =>
        new(LegalCodes.HoldWorkflow, "Lệnh phong tỏa pháp lý (lập / gỡ)", LegalModule.Code, LegalPermissions.HoldApprove,
            [LegalCodes.HoldPlace, LegalCodes.HoldLift]);

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var h = await LockAsync(o.DocumentId);
        var now = clock.UtcNow;
        if (h.Status == "PENDING_APPROVAL")
        {
            if (o.ActorUserId == h.CreatedBy || o.ActorUserId == h.PlacedBy)
                throw new BusinessRuleException("WF_SELF_APPROVAL", "Người lập / người trình lệnh phong tỏa không tự duyệt.");
            await ExecAsync("""
                UPDATE lgl.LegalHold SET Status = 'ACTIVE', ApprovedBy = @ActorUserId, ApprovedAt = @now, DecisionComment = @Comment,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
                """, new { o.ActorUserId, now, Comment = Truncate(o.Comment), h.Id });
            await EventAsync(h, "APPROVE", "PENDING_APPROVAL", "ACTIVE", o);
            await audit.WriteAsync("APPROVE", LegalHoldService.Entity, h.Id, before: new { h.Status },
                after: new { Status = "ACTIVE", WorkflowInstanceId = o.InstanceId }, legalEntityId: h.LegalEntityId, ct: ct);
        }
        else if (h.Status == "ACTIVE" && h.LiftRequestedBy is not null)
        {
            if (o.ActorUserId == h.LiftRequestedBy)
                throw new BusinessRuleException("WF_SELF_APPROVAL", "Người đề nghị gỡ phong tỏa không tự duyệt.");
            await ExecAsync("""
                UPDATE lgl.LegalHold SET Status = 'LIFTED', LiftedBy = @ActorUserId, LiftedAt = @now, DecisionComment = @Comment,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @Id AND Status = 'ACTIVE' AND LiftRequestedBy IS NOT NULL;
                """, new { o.ActorUserId, now, Comment = Truncate(o.Comment), h.Id });
            await EventAsync(h, "LIFT_APPROVE", "ACTIVE", "LIFTED", o);
            await audit.WriteAsync("LIFT", LegalHoldService.Entity, h.Id, before: new { h.Status },
                after: new { Status = "LIFTED", h.LiftReason, WorkflowInstanceId = o.InstanceId }, legalEntityId: h.LegalEntityId, ct: ct);
        }
        else throw new BusinessRuleException("INVALID_TRANSITION", "Lệnh phong tỏa không có việc chờ duyệt.");
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "RETURN", "DRAFT", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => CloseAsync(o, "WITHDRAW", "DRAFT", ct);

    private async Task CloseAsync(WorkflowOutcome o, string action, string placementStatus, CancellationToken ct)
    {
        var h = await LockAsync(o.DocumentId);
        if (h.Status == "PENDING_APPROVAL")
        {
            await ExecAsync("""
                UPDATE lgl.LegalHold SET Status = @placementStatus, DecisionComment = @Comment, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
                """, new { placementStatus, Comment = Truncate(o.Comment), o.ActorUserId, h.Id });
            await EventAsync(h, action, "PENDING_APPROVAL", placementStatus, o);
            await audit.WriteAsync(action, LegalHoldService.Entity, h.Id, before: new { h.Status },
                after: new { Status = placementStatus, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: h.LegalEntityId, ct: ct);
        }
        else if (h.Status == "ACTIVE" && h.LiftRequestedBy is not null)
        {
            await ExecAsync("""
                UPDATE lgl.LegalHold SET LiftReason = NULL, LiftRequestedBy = NULL, LiftRequestedAt = NULL, DecisionComment = @Comment,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @Id AND Status = 'ACTIVE';
                """, new { Comment = Truncate(o.Comment), o.ActorUserId, h.Id });
            var liftAction = action == "REJECT" ? "LIFT_REJECT" : "LIFT_WITHDRAW";
            await EventAsync(h, liftAction, "ACTIVE", "ACTIVE", o);
            await audit.WriteAsync(liftAction, LegalHoldService.Entity, h.Id, before: new { h.LiftReason },
                after: new { Status = "ACTIVE", o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: h.LegalEntityId, ct: ct);
        }
        else throw new BusinessRuleException("INVALID_TRANSITION", "Lệnh phong tỏa không có việc chờ duyệt.");
    }

    private async Task<LegalHoldService.Row> LockAsync(long id) =>
        await FirstAsync<LegalHoldService.Row>($"SELECT {LegalHoldService.Columns} FROM lgl.LegalHold WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;",
            new { id }) ?? throw new NotFoundException("Lệnh phong tỏa pháp lý", id);

    private Task EventAsync(LegalHoldService.Row h, string action, string from, string to, WorkflowOutcome o) =>
        ExecAsync("""
            INSERT lgl.LegalHoldEvent (TenantId, HoldId, Action, FromStatus, ToStatus, ActorUserId, Comment)
            SELECT TenantId, Id, @action, @from, @to, @ActorUserId, @Comment FROM lgl.LegalHold WHERE Id = @Id;
            """, new { action, from, to, o.ActorUserId, Comment = Truncate(o.Comment), h.Id });

    private static string? Truncate(string? s) => s is null ? null : s.Length <= 2000 ? s : s[..2000];
}

/// <summary>ADR-122: <see cref="ILegalHoldQuery"/> for other modules (no permission check, row-level security applies).</summary>
public sealed class LegalHoldQuery(IDbSession db) : RepositoryBase(db), ILegalHoldQuery
{
    public async Task<IReadOnlyList<ActiveLegalHold>> ActiveAsync(long propertyId, long? transactionId, CancellationToken ct = default) =>
        (await QueryAsync<(long Id, long PropertyId, long? TransactionId, string LegalBasis, string? ReferenceNo, DateTime? ApprovedAt)>("""
            SELECT Id, PropertyId, TransactionId, LegalBasis, ReferenceNo, ApprovedAt FROM lgl.LegalHold
            WHERE PropertyId = @propertyId AND Status = 'ACTIVE' AND IsDeleted = 0
              AND (@transactionId IS NULL OR TransactionId IS NULL OR TransactionId = @transactionId)
            ORDER BY Id;
            """, new { propertyId, transactionId }))
        .Select(h => new ActiveLegalHold(h.Id, LegalHoldService.HoldNo(h.Id), h.PropertyId, h.TransactionId, h.LegalBasis, h.ReferenceNo, h.ApprovedAt))
        .ToList();
}
