using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Sales;

public sealed record CancellationRequest(long? TransactionId, string? CancelType, string? Reason);
public sealed record CancellationActionRequest(string? RowVersion, string? Reason = null);
public sealed record CancellationListQuery(long? TransactionId, string? Status, int Page = 1, int PageSize = 20);

public sealed record CancellationDto(long Id, string CancellationNo, long LegalEntityId, long TransactionId, string TransactionNo, long ProjectId,
    long PropertyId, string CancelType, string Reason, string FromStatus, decimal CollectedAmount, decimal PenaltyAmount, decimal RefundAmount, string Status,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, DateTime? CompletedAt, string? DiscardReason, long? CreatedBy,
    DateTime CreatedAt, string RowVersion);

/// <summary>
/// M09 cancellation of a booked transaction before the sale contract (03 §2.7 P-G, workflow TRANSACTION_CANCEL – ADR-018). A request is drafted,
/// submitted for approval (the requester, the submitter and the deal's sales person never approve) and, once approved, closes the transaction
/// (CANCELLED), its unpaid deposit and open quotations, and puts the property into SALES = CANCELLED, from where it is re-released by M06
/// (PROP_RERELEASE_POLICY). The amount collected is read from collections – never typed in; while any money was received the request is refused
/// (SAL_CANCELLATION_REQUIRES_COLLECTION) because refunds and penalties need M12 and the approved penalty rules (BQ-96). A hold is released, not
/// cancelled.
/// </summary>
public sealed class CancellationService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, TransactionService transactions,
    IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "sal.Cancellation";
    public static readonly string[] CancelTypes = ["CUSTOMER_REQUEST", "PAYMENT_DEFAULT", "DEVELOPER_DECISION", "OTHER"];
    public static readonly string[] Statuses = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "REJECTED", "CANCELLED", "COMPLETED"];
    /// <summary>Transactions that are cancelled through this request (a hold is released instead; after the contract it is a liquidation, later slice).</summary>
    public static readonly string[] Cancellable = ["BOOKED", "DEPOSITED"];

    public async Task<CancellationDto> CreateAsync(CancellationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.CancellationCreate);
        var txId = r.TransactionId ?? throw ValidationException.For("transactionId", "Bắt buộc.");
        var type = Input.OneOf(r.CancelType, "cancelType", CancelTypes);
        var reason = Input.Reason(r.Reason);
        var t = await transactions.LoadAsync(txId, SalesPermissions.CancellationCreate, ct);
        if (t.Status == "HOLD")
            throw new BusinessRuleException("INVALID_TRANSITION", "Giao dịch đang giữ chỗ: dùng thao tác hủy giữ chỗ thay cho đề nghị hủy giao dịch.");
        if (!Cancellable.Contains(t.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy giao dịch đã đặt chỗ, trước khi ký hợp đồng.");
        await transactions.EnsureNoOpenRequestAsync(txId);
        var collected = await RequireNoMoneyAsync(txId);
        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                var no = $"HG{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.CancellationNo;"):00000000}";
                var newId = await ScalarAsync<long>("""
                    INSERT INTO sal.Cancellation (TenantId, LegalEntityId, CancellationNo, TransactionId, CancelType, Reason, FromStatus, CollectedAmount,
                        PenaltyAmount, RefundAmount, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @no, @txId, @type, @reason, @Status, @collected, 0, 0, 'DRAFT', @UserId);
                    """, new { me.TenantId, t.LegalEntityId, no, txId, type, reason, t.Status, collected, me.UserId });
                await audit.WriteAsync("CREATE", Entity, newId, after: new { no, txId, type, reason, FromStatus = t.Status, collected },
                    legalEntityId: t.LegalEntityId, ct: ct);
                return newId;
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Giao dịch đã có đề nghị hủy đang xử lý.", "SAL_CANCELLATION_EXISTS");
        }
    }

    /// <summary>DRAFT → PENDING_APPROVAL; workflow TRANSACTION_CANCEL (variant STANDARD – WITH_MONEY is reserved for when M12 settles refunds).</summary>
    public async Task<CancellationDto> SubmitAsync(long id, CancellationActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.CancellationCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var c = await LoadAsync(id, SalesPermissions.CancellationCreate, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình đề nghị hủy đang nháp.");
        var t = await transactions.LoadAsync(c.TransactionId, SalesPermissions.CancellationCreate, ct);
        if (t.Status != c.FromStatus)
            throw new ConflictException("Giao dịch đã đổi trạng thái sau khi lập đề nghị – hủy đề nghị này và lập lại.", "SAL_TRANSACTION_STALE");
        await RequireNoMoneyAsync(c.TransactionId);
        var now = clock.UtcNow;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.Cancellation SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { id, me.UserId, now, rv }) == 0)
                throw new ConcurrencyConflictException();
            var excluded = new[] { c.CreatedBy ?? me.UserId, me.UserId, t.SalesUserId }.Distinct().ToList();
            await workflow.SubmitAsync(new WorkflowSubmission(CancellationWorkflowHandler.Type, id,
                $"Hủy giao dịch {t.TransactionNo} ({c.CancelType})", c.CancellationNo, c.CollectedAmount, c.LegalEntityId,
                c.CollectedAmount > 0 ? CancellationWorkflowHandler.WithMoney : CancellationWorkflowHandler.Standard, excluded), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { Status = "DRAFT" }, after: new { Status = "PENDING_APPROVAL" },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → CANCELLED (the request is dropped; the transaction is unchanged). A pending request is withdrawn from the inbox first.</summary>
    public async Task<CancellationDto> DiscardAsync(long id, CancellationActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.CancellationCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var c = await LoadAsync(id, SalesPermissions.CancellationCreate, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ bỏ đề nghị hủy đang nháp (đang chờ duyệt thì rút lại trước).");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.Cancellation SET Status = 'CANCELLED', DiscardReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { id, reason, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("DISCARD", Entity, id, before: new { Status = "DRAFT" }, after: new { Status = "CANCELLED", reason },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CancellationDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.CancellationView);
        return await LoadAsync(id, SalesPermissions.CancellationView, ct);
    }

    public async Task<PagedResult<CancellationDto>> ListAsync(CancellationListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.CancellationView);
        var scope = await access.ForPermissionAsync(SalesPermissions.CancellationView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.TransactionId, status = Input.OptionalOneOf(q.Status, "status", Statuses), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE c.IsDeleted = 0 AND (@all = 1 OR t.ProjectId IN @projectIds) AND (@TransactionId IS NULL OR c.TransactionId = @TransactionId)
              AND (@status IS NULL OR c.Status = @status)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM sal.Cancellation c JOIN sal.[Transaction] t ON t.Id = c.TransactionId {where};", p);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY c.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).Select(Map).ToList();
        return new PagedResult<CancellationDto>(rows, page, size, total);
    }

    private async Task<decimal> RequireNoMoneyAsync(long txId)
    {
        var collected = await transactions.CollectedAsync(txId);
        if (collected > 0)
            throw new BusinessRuleException("SAL_CANCELLATION_REQUIRES_COLLECTION",
                "Giao dịch đã thu tiền: hủy kèm hoàn tiền / phạt cọc cần phân hệ thu tiền (M12) và quy tắc phạt được duyệt – chưa hỗ trợ ở lát này.");
        return collected;
    }

    private async Task<CancellationDto> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var row = await FirstAsync<Row>($"{Select} WHERE c.Id = @id AND c.IsDeleted = 0;", new { id });
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Đề nghị hủy", id);
        return Map(row);
    }

    private static CancellationDto Map(Row x) => new(x.Id, x.CancellationNo, x.LegalEntityId, x.TransactionId, x.TransactionNo, x.ProjectId, x.PropertyId,
        x.CancelType, x.Reason, x.FromStatus, x.CollectedAmount, x.PenaltyAmount, x.RefundAmount, x.Status, x.SubmittedBy, x.SubmittedAt, x.ApprovedBy,
        x.ApprovedAt, x.CompletedAt, x.DiscardReason, x.CreatedBy, x.CreatedAt, Convert.ToBase64String(x.RowVersion));

    private const string Select = """
        SELECT c.Id, c.CancellationNo, c.LegalEntityId, c.TransactionId, t.TransactionNo, t.ProjectId, t.PropertyId, c.CancelType, c.Reason, c.FromStatus,
               c.CollectedAmount, c.PenaltyAmount, c.RefundAmount, c.Status, c.SubmittedBy, c.SubmittedAt, c.ApprovedBy, c.ApprovedAt, c.CompletedAt,
               c.DiscardReason, c.CreatedBy, c.CreatedAt, c.RowVersion
        FROM sal.Cancellation c JOIN sal.[Transaction] t ON t.Id = c.TransactionId
        """;

    private sealed record Row(long Id, string CancellationNo, long LegalEntityId, long TransactionId, string TransactionNo, long ProjectId, long PropertyId,
        string CancelType, string Reason, string FromStatus, decimal CollectedAmount, decimal PenaltyAmount, decimal RefundAmount, string Status,
        long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, DateTime? CompletedAt, string? DiscardReason, long? CreatedBy,
        DateTime CreatedAt, byte[] RowVersion);
}

/// <summary>
/// Workflow TRANSACTION_CANCEL (03 §4). Approved: in the engine's transaction – the request is checked again (still no money, the transaction still
/// in the status it was requested from, the approver is neither the requester, the submitter nor the deal's sales person), open documents are
/// closed, Transaction → CANCELLED (inactive), property SALES → CANCELLED (re-released by M06 later), request → COMPLETED. Rejected: REJECTED;
/// returned / withdrawn: DRAFT. The engine is resolved lazily (it owns the handlers).
/// </summary>
public sealed class CancellationWorkflowHandler(IDbSession db, ICurrentUser me, IServiceProvider services, TransactionService transactions, IOutbox outbox, IAuditLog audit,
    IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "TRANSACTION_CANCEL";
    public const string Standard = "STANDARD";
    public const string WithMoney = "WITH_MONEY";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt hủy giao dịch", SalesModule.Code, SalesPermissions.CancellationApprove,
        [Standard, WithMoney]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var c = await FirstAsync<(long Id, string CancellationNo, long LegalEntityId, long TransactionId, string CancelType, string Reason, string FromStatus,
            string Status, long? CreatedBy, long? SubmittedBy)>("""
            SELECT Id, CancellationNo, LegalEntityId, TransactionId, CancelType, Reason, FromStatus, Status, CreatedBy, SubmittedBy
            FROM sal.Cancellation WITH (UPDLOCK, ROWLOCK) WHERE Id = @DocumentId AND IsDeleted = 0;
            """, new { o.DocumentId });
        if (c == default) throw new NotFoundException("Đề nghị hủy", o.DocumentId);
        if (c.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị hủy không ở trạng thái chờ duyệt.");
        var t = await FirstAsync<(long Id, string TransactionNo, long ProjectId, long PropertyId, string Status, long SalesUserId)>("""
            SELECT Id, TransactionNo, ProjectId, PropertyId, Status, SalesUserId FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @TransactionId;
            """, new { c.TransactionId });
        // ADR-129: the seller of the deal is its subject; allowed only when the workflow allows self-approval.
        var self = WorkflowSelfApproval.Check(o, "Người đề nghị / người bán của giao dịch không tự duyệt hủy.", c.CreatedBy, c.SubmittedBy, t.SalesUserId);
        if (t.Status != c.FromStatus)
            throw new ConflictException("Giao dịch đã đổi trạng thái sau khi lập đề nghị hủy.", "SAL_TRANSACTION_STALE");
        var collected = await transactions.CollectedAsync(t.Id);
        if (collected > 0)
            throw new BusinessRuleException("SAL_CANCELLATION_REQUIRES_COLLECTION", "Giao dịch đã thu tiền sau khi trình – không duyệt hủy ở lát này.");
        var now = clock.UtcNow;
        var reason = $"Hủy giao dịch theo đề nghị {c.CancellationNo}: {c.Reason}";
        await transactions.CloseOpenDocumentsAsync(t.Id, reason, services.GetRequiredService<IWorkflowEngine>(), now, ct);
        await transactions.CloseTransactionAsync(t.Id, t.Status, "CANCELLED", reason.Length > 500 ? reason[..500] : reason, CancellationService.Entity, c.Id, now);
        await transactions.ChangePropertyAsync(t.PropertyId, "CANCELLED", t.Id, "Cancellation", c.Id, c.Reason, ct);
        await ExecAsync("""
            UPDATE sal.Cancellation SET Status = 'COMPLETED', ApprovedBy = @ActorUserId, SelfApproved = @self, ApprovedAt = @now, CompletedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, self, now, c.Id });
        await audit.WriteAsync("APPROVE", CancellationService.Entity, c.Id, before: new { c.Status, TransactionStatus = t.Status },
            after: new { Status = "COMPLETED", TransactionStatus = "CANCELLED", o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: c.LegalEntityId,
            ct: ct);
        var tenantId = me.TenantId;
        await outbox.EnqueueAsync(new TransactionStatusChanged(tenantId, c.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, t.Status, "CANCELLED",
            "Cancellation", c.Id, now), ct);
        await outbox.EnqueueAsync(new TransactionCancelled(tenantId, c.LegalEntityId, c.Id, c.CancellationNo, t.Id, t.PropertyId, c.CancelType, collected, now), ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "RETURN", "DRAFT", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "WITHDRAW", "DRAFT", ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, CancellationToken ct)
    {
        var le = await FirstAsync<long?>("SELECT LegalEntityId FROM sal.Cancellation WHERE Id = @DocumentId;", new { o.DocumentId });
        if (await ExecAsync("""
                UPDATE sal.Cancellation SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị hủy không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, CancellationService.Entity, o.DocumentId, before: new { Status = "PENDING_APPROVAL" },
            after: new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: le, ct: ct);
    }
}
