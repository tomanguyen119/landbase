using System.Text.Json;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Sales;

public sealed record SwapRequest(long? FromTransactionId, long? ToPropertyId, string? Reason);
public sealed record SwapActionRequest(string? RowVersion, string? Reason = null);
public sealed record SwapListQuery(long? TransactionId, string? Status, int Page = 1, int PageSize = 20);

public sealed record SwapDto(long Id, string SwapNo, long LegalEntityId, long ProjectId, long FromTransactionId, string FromTransactionNo,
    long ToTransactionId, string ToTransactionNo, long FromPropertyId, string? FromPropertyCode, long ToPropertyId, string? ToPropertyCode, string Reason,
    string FromStatus, decimal? FromTotalPrice, long? ToQuotationId, decimal? ToTotalPrice, decimal TransferredAmount, string? ApprovalVariant, string Status,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? DiscardReason, long? CreatedBy, DateTime CreatedAt,
    string RowVersion);

/// <summary>
/// M09 unit swap before the sale contract (03 §2.7 P-G, workflow UNIT_SWAP – ADR-018). Creating the request holds the target property at once for
/// the same customer and parties: a new transaction (HOLD, SwappedFromTransactionId = the source) is inserted first, so the filtered unique index
/// serialises it with competing holds (ADR-004), then the swap is DRAFT. The target follows the normal quotation flow; the request is submitted
/// once the customer accepted a quotation for the target (variant LOWER_PRICE when the target is cheaper than the source's accepted price, else
/// STANDARD). Approval closes the source (SWAPPED_OUT; its property back to AVAILABLE from a hold, or CANCELLED from a booking, re-released by
/// M06) and keeps the target as a fresh hold. Rejection or discarding releases the target. No money moves in this slice: a source with money
/// collected is refused (SAL_SWAP_REQUIRES_COLLECTION, BQ-97).
/// </summary>
public sealed class SwapService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, TransactionService transactions,
    IPropertySalesDirectory codes, IWorkflowEngine workflow, IAuditLog audit, IClock clock, ILegalHoldQuery legalHolds) : RepositoryBase(db)
{
    public const string Entity = "sal.UnitSwap";
    public static readonly string[] Statuses = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "REJECTED", "CANCELLED"];
    public static readonly string[] Swappable = ["HOLD", "BOOKED"];

    public async Task<SwapDto> CreateAsync(SwapRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.SwapCreate);
        var fromId = r.FromTransactionId ?? throw ValidationException.For("fromTransactionId", "Bắt buộc.");
        var toPropertyId = r.ToPropertyId ?? throw ValidationException.For("toPropertyId", "Bắt buộc.");
        var reason = Input.Reason(r.Reason);
        var s = await transactions.LoadAsync(fromId, SalesPermissions.SwapCreate, ct);
        // ADR-122 (LD-014): no swap out of a held transaction / unit, nor into a held unit.
        await legalHolds.EnsureNotHeldAsync(s.PropertyId, s.Id, "đổi căn", ct);
        await legalHolds.EnsureNotHeldAsync(toPropertyId, null, "đổi căn (căn đích)", ct);
        if (!Swappable.Contains(s.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ đổi căn cho giao dịch đang giữ chỗ / đã đặt chỗ, trước khi ký hợp đồng.");
        if (s.PropertyId == toPropertyId) throw ValidationException.For("toPropertyId", "Căn đích phải khác căn hiện tại.");
        await transactions.EnsureNoOpenRequestAsync(fromId);
        await RequireNoMoneyAsync(fromId);
        var now = clock.UtcNow;
        if (s.Status == "HOLD" && await ScalarAsync<int>(
                "SELECT COUNT(*) FROM sal.Hold WHERE TransactionId = @fromId AND Status = 'ACTIVE' AND ExpiresAt > @now AND IsDeleted = 0;", new { fromId, now }) == 0)
            throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ của giao dịch đã hết hạn.");
        var plan = await transactions.PrepareHoldAsync(toPropertyId, s.PrimaryCustomerId, SalesPermissions.SwapCreate, ct);
        if (plan.Property.ProjectId != s.ProjectId)
            throw new BusinessRuleException("SAL_SWAP_OTHER_PROJECT", "Lát này chỉ đổi sang căn cùng dự án (đổi khác dự án chờ quy định – BQ-98).");
        var agency = await transactions.AgencyAsync(s.AgencyPartnerId, toPropertyId, ct);
        var parties = await transactions.CurrentPartiesAsync(fromId);
        var fromTotal = s.AcceptedQuotationId is { } qid
            ? await FirstAsync<decimal?>("SELECT TotalPrice FROM sal.Quotation WHERE Id = @qid;", new { qid })
            : null;
        var id = await TransactionService.MapHoldConflicts(() => MapSwapExists(() => Db.InTransactionAsync(async () =>
        {
            var target = await transactions.PlaceHoldInTransactionAsync(plan, s.OpportunityId, $"Đổi căn từ giao dịch {s.TransactionNo}", fromId, parties, ct,
                s.SalesUserId, agency);
            var no = $"DCN{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.SwapNo;"):00000000}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO sal.UnitSwap (TenantId, LegalEntityId, SwapNo, FromTransactionId, ToTransactionId, FromPropertyId, ToPropertyId, Reason, FromStatus,
                    FromTotalPrice, TransferredAmount, Status, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @no, @fromId, @ToTx, @FromProperty, @toPropertyId, @reason, @Status, @fromTotal, 0, 'DRAFT', @UserId);
                """, new { me.TenantId, s.LegalEntityId, no, fromId, ToTx = target.TransactionId, FromProperty = s.PropertyId, toPropertyId, reason, s.Status,
                fromTotal, me.UserId });
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, fromId, toTransactionId = target.TransactionId, toPropertyId, reason, fromTotal },
                legalEntityId: s.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct)));
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → PENDING_APPROVAL once the customer accepted a quotation for the target; workflow UNIT_SWAP.</summary>
    public async Task<SwapDto> SubmitAsync(long id, SwapActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.SwapCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var w = await LoadAsync(id, SalesPermissions.SwapCreate, ct);
        if (w.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình đề nghị đổi căn đang nháp.");
        var s = await transactions.LoadAsync(w.FromTransactionId, SalesPermissions.SwapCreate, ct);
        var t = await transactions.LoadAsync(w.ToTransactionId, SalesPermissions.SwapCreate, ct);
        await legalHolds.EnsureNotHeldAsync(s.PropertyId, s.Id, "đổi căn", ct);
        await legalHolds.EnsureNotHeldAsync(t.PropertyId, t.Id, "đổi căn (căn đích)", ct);
        if (s.Status != w.FromStatus)
            throw new ConflictException("Giao dịch nguồn đã đổi trạng thái – hủy đề nghị này và lập lại.", "SAL_TRANSACTION_STALE");
        if (t.Status != "HOLD") throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ căn đích không còn hiệu lực.");
        var now = clock.UtcNow;
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM sal.Hold WHERE TransactionId = @Id AND Status = 'ACTIVE' AND ExpiresAt > @now AND IsDeleted = 0;",
                new { t.Id, now }) == 0)
            throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ căn đích đã hết hạn.");
        var quotationId = t.AcceptedQuotationId
                          ?? throw new BusinessRuleException("SAL_NO_ACCEPTED_QUOTATION", "Khách chưa chấp nhận báo giá cho căn đích.");
        var toTotal = await ScalarAsync<decimal>("SELECT TotalPrice FROM sal.Quotation WHERE Id = @quotationId AND Status = 'ACCEPTED';", new { quotationId });
        await RequireNoMoneyAsync(s.Id);
        var variant = w.FromTotalPrice is { } from && toTotal < from ? SwapWorkflowHandler.LowerPrice : SwapWorkflowHandler.Standard;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.UnitSwap SET Status = 'PENDING_APPROVAL', ToQuotationId = @quotationId, ToTotalPrice = @toTotal, ApprovalVariant = @variant,
                        SubmittedBy = @UserId, SubmittedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { id, quotationId, toTotal, variant, me.UserId, now, rv }) == 0)
                throw new ConcurrencyConflictException();
            var excluded = new[] { w.CreatedBy ?? me.UserId, me.UserId, s.SalesUserId, t.SalesUserId }.Distinct().ToList();
            await workflow.SubmitAsync(new WorkflowSubmission(SwapWorkflowHandler.Type, id,
                $"Đổi căn {w.FromPropertyCode ?? w.FromPropertyId.ToString()} → {w.ToPropertyCode ?? w.ToPropertyId.ToString()} ({s.TransactionNo})", w.SwapNo,
                toTotal, w.LegalEntityId, variant, excluded), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { Status = "DRAFT" },
                after: new { Status = "PENDING_APPROVAL", quotationId, toTotal, w.FromTotalPrice, variant }, legalEntityId: w.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → CANCELLED and the target hold is released (the source is unchanged).</summary>
    public async Task<SwapDto> DiscardAsync(long id, SwapActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.SwapCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var w = await LoadAsync(id, SalesPermissions.SwapCreate, ct);
        if (w.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ bỏ đề nghị đổi căn đang nháp (đang chờ duyệt thì rút lại trước).");
        var now = clock.UtcNow;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.UnitSwap SET Status = 'CANCELLED', DiscardReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { id, reason, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await transactions.ReleaseHeldTransactionAsync(w.ToTransactionId, $"Bỏ đề nghị đổi căn {w.SwapNo}: {reason}", Entity, id, now, ct);
            await audit.WriteAsync("DISCARD", Entity, id, before: new { Status = "DRAFT" }, after: new { Status = "CANCELLED", reason },
                legalEntityId: w.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<SwapDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.SwapView);
        return await LoadAsync(id, SalesPermissions.SwapView, ct);
    }

    public async Task<PagedResult<SwapDto>> ListAsync(SwapListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.SwapView);
        var scope = await access.ForPermissionAsync(SalesPermissions.SwapView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.TransactionId, status = Input.OptionalOneOf(q.Status, "status", Statuses), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE w.IsDeleted = 0 AND (@all = 1 OR f.ProjectId IN @projectIds)
              AND (@TransactionId IS NULL OR w.FromTransactionId = @TransactionId OR w.ToTransactionId = @TransactionId)
              AND (@status IS NULL OR w.Status = @status)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {From} {where};", p);
        var rows = (await QueryAsync<Row>($"{Select} {From} {where} ORDER BY w.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        return new PagedResult<SwapDto>(await DecorateAsync(rows, ct), page, size, total);
    }

    /// <summary>The open-swap index (one open swap per source) is told apart from the property's active-transaction index.</summary>
    private static async Task<T> MapSwapExists<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (SqlException e) when (e.Number is 2601 or 2627 && e.Message.Contains("UnitSwap", StringComparison.Ordinal))
        {
            throw new ConflictException("Giao dịch đã có đề nghị đổi căn đang xử lý.", "SAL_SWAP_EXISTS");
        }
    }

    private async Task RequireNoMoneyAsync(long txId)
    {
        if (await transactions.CollectedAsync(txId) > 0)
            throw new BusinessRuleException("SAL_SWAP_REQUIRES_COLLECTION",
                "Giao dịch đã thu tiền: đổi căn kèm chuyển tiền cần chứng từ nội bộ của thu tiền (M12) – chưa hỗ trợ ở lát này.");
    }

    private async Task<SwapDto> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var row = await FirstAsync<Row>($"{Select} {From} WHERE w.Id = @id AND w.IsDeleted = 0;", new { id });
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Đề nghị đổi căn", id);
        return (await DecorateAsync([row], ct))[0];
    }

    private async Task<IReadOnlyList<SwapDto>> DecorateAsync(IReadOnlyList<Row> rows, CancellationToken ct)
    {
        var c = await codes.CodesAsync(rows.SelectMany(x => new[] { x.FromPropertyId, x.ToPropertyId }).Distinct().ToList(), ct);
        return rows.Select(x => new SwapDto(x.Id, x.SwapNo, x.LegalEntityId, x.ProjectId, x.FromTransactionId, x.FromTransactionNo, x.ToTransactionId,
            x.ToTransactionNo, x.FromPropertyId, c.GetValueOrDefault(x.FromPropertyId), x.ToPropertyId, c.GetValueOrDefault(x.ToPropertyId), x.Reason,
            x.FromStatus, x.FromTotalPrice, x.ToQuotationId, x.ToTotalPrice, x.TransferredAmount, x.ApprovalVariant, x.Status, x.SubmittedBy, x.SubmittedAt,
            x.ApprovedBy, x.ApprovedAt, x.DiscardReason, x.CreatedBy, x.CreatedAt, Convert.ToBase64String(x.RowVersion))).ToList();
    }

    private const string Select = """
        SELECT w.Id, w.SwapNo, w.LegalEntityId, f.ProjectId, w.FromTransactionId, f.TransactionNo AS FromTransactionNo, w.ToTransactionId,
               t.TransactionNo AS ToTransactionNo, w.FromPropertyId, w.ToPropertyId, w.Reason, w.FromStatus, w.FromTotalPrice, w.ToQuotationId, w.ToTotalPrice,
               w.TransferredAmount, w.ApprovalVariant, w.Status, w.SubmittedBy, w.SubmittedAt, w.ApprovedBy, w.ApprovedAt, w.DiscardReason, w.CreatedBy,
               w.CreatedAt, w.RowVersion
        """;

    private const string From = """
        FROM sal.UnitSwap w JOIN sal.[Transaction] f ON f.Id = w.FromTransactionId JOIN sal.[Transaction] t ON t.Id = w.ToTransactionId
        """;

    private sealed record Row(long Id, string SwapNo, long LegalEntityId, long ProjectId, long FromTransactionId, string FromTransactionNo,
        long ToTransactionId, string ToTransactionNo, long FromPropertyId, long ToPropertyId, string Reason, string FromStatus, decimal? FromTotalPrice,
        long? ToQuotationId, decimal? ToTotalPrice, decimal TransferredAmount, string? ApprovalVariant, string Status, long? SubmittedBy,
        DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? DiscardReason, long? CreatedBy, DateTime CreatedAt, byte[] RowVersion);
}

/// <summary>
/// Workflow UNIT_SWAP (03 §4: sales director → chief accountant; a cheaper target adds the CFO – configured per variant LOWER_PRICE). Approved,
/// in the engine's transaction: re-checks (no money, source still in its status, target still held with the accepted quotation, approver is not
/// the requester / submitter / sales people), closes the source's open documents, source → SWAPPED_OUT and its property → AVAILABLE (from a
/// hold) or CANCELLED (from a booking), restarts the target hold from now for the policy's duration (BQ-99), swap → APPROVED. Rejected: the
/// target is released. Returned / withdrawn: DRAFT (the target hold keeps running and expires as usual).
/// </summary>
public sealed class SwapWorkflowHandler(IDbSession db, ICurrentUser me, IServiceProvider services, TransactionService transactions, IBusinessRules rules,
    IOutbox outbox, IAuditLog audit, IClock clock, ILegalHoldQuery legalHolds) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "UNIT_SWAP";
    public const string Standard = "STANDARD";
    public const string LowerPrice = "LOWER_PRICE";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt đổi căn", SalesModule.Code, SalesPermissions.SwapApprove, [Standard, LowerPrice]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var w = await SwapAsync(o.DocumentId);
        if (w.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị đổi căn không ở trạng thái chờ duyệt.");
        var s = await TxAsync(w.FromTransactionId);
        var t = await TxAsync(w.ToTransactionId);
        // ADR-129: the sellers of the two deals are subjects of the swap; allowed only when the workflow allows self-approval.
        var self = WorkflowSelfApproval.Check(o, "Người đề nghị / người bán của giao dịch không tự duyệt đổi căn.", w.CreatedBy, w.SubmittedBy,
            s.SalesUserId, t.SalesUserId);
        // ADR-122: a legal hold placed while the swap was pending stops the approval.
        await legalHolds.EnsureNotHeldAsync(s.PropertyId, s.Id, "duyệt đổi căn", ct);
        await legalHolds.EnsureNotHeldAsync(t.PropertyId, t.Id, "duyệt đổi căn (căn đích)", ct);
        if (s.Status != w.FromStatus) throw new ConflictException("Giao dịch nguồn đã đổi trạng thái sau khi trình.", "SAL_TRANSACTION_STALE");
        if (t.Status != "HOLD" || t.AcceptedQuotationId != w.ToQuotationId)
            throw new ConflictException("Giao dịch căn đích đã thay đổi sau khi trình.", "SAL_TRANSACTION_STALE");
        if (await transactions.CollectedAsync(s.Id) > 0)
            throw new BusinessRuleException("SAL_SWAP_REQUIRES_COLLECTION", "Giao dịch nguồn đã thu tiền sau khi trình – không duyệt đổi căn ở lát này.");
        var hold = await FirstAsync<(long Id, DateTime ExpiresAt)>("""
            SELECT Id, ExpiresAt FROM sal.Hold WITH (UPDLOCK, ROWLOCK) WHERE TransactionId = @Id AND Status = 'ACTIVE' AND IsDeleted = 0;
            """, new { t.Id });
        if (hold == default) throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ căn đích không còn hiệu lực.");
        var now = clock.UtcNow;
        var reason = $"Đổi căn theo đề nghị {w.SwapNo}: {w.Reason}";
        var shortReason = reason.Length > 500 ? reason[..500] : reason;

        await transactions.CloseOpenDocumentsAsync(s.Id, reason, services.GetRequiredService<IWorkflowEngine>(), now, ct);
        await transactions.CloseTransactionAsync(s.Id, s.Status, "SWAPPED_OUT", shortReason, SwapService.Entity, w.Id, now);
        // ADR-116: the opportunity follows the deal to the new unit only once the swap is approved (a draft / rejected swap leaves it on the source).
        await transactions.AdvanceOpportunityAsync(await ScalarAsync<long?>("SELECT OpportunityId FROM sal.[Transaction] WHERE Id = @Id;", new { t.Id }),
            t.Id, "HOLD", ct);
        await transactions.ChangePropertyAsync(s.PropertyId, s.Status == "HOLD" ? "AVAILABLE" : "CANCELLED", s.Id, "UnitSwap", w.Id, w.Reason, ct);

        var rule = await rules.RequireAsync(SalesRules.HoldPolicy, new RuleScope(w.LegalEntityId, t.ProjectId), clock.BusinessToday, ct);
        var policy = SalesPolicies.ParseHold(rule.ValueJson);
        var expires = now.AddHours(policy.DurationHours);
        if (expires > hold.ExpiresAt)
        {
            await ExecAsync("UPDATE sal.Hold SET ExpiresAt = @expires, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId WHERE Id = @Id AND Status = 'ACTIVE';",
                new { expires, o.ActorUserId, hold.Id });
            await rules.RecordEvaluationAsync(rule, TransactionService.HoldEntity, hold.Id, JsonSerializer.Serialize(new { swapId = w.Id, hold.ExpiresAt }),
                JsonSerializer.Serialize(new { result = "RESTARTED_AFTER_SWAP", expiresAt = expires }), ct);
        }
        await ExecAsync("""
            UPDATE sal.UnitSwap SET Status = 'APPROVED', ApprovedBy = @ActorUserId, SelfApproved = @self, ApprovedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, self, now, w.Id });
        await audit.WriteAsync("APPROVE", SwapService.Entity, w.Id, before: new { w.Status, SourceStatus = s.Status },
            after: new { Status = "APPROVED", SourceStatus = "SWAPPED_OUT", TargetHoldExpiresAt = expires > hold.ExpiresAt ? expires : hold.ExpiresAt, o.Comment,
                WorkflowInstanceId = o.InstanceId }, legalEntityId: w.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, w.LegalEntityId, s.Id, s.TransactionNo, s.ProjectId, s.PropertyId, s.Status,
            "SWAPPED_OUT", "UnitSwap", w.Id, now), ct);
        await outbox.EnqueueAsync(new UnitSwapCompleted(me.TenantId, w.LegalEntityId, w.Id, w.SwapNo, s.Id, t.Id, s.PropertyId, t.PropertyId, 0m, now), ct);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var w = await SwapAsync(o.DocumentId);
        await SetAsync(o, "REJECT", "REJECTED", w.LegalEntityId, ct);
        await transactions.ReleaseHeldTransactionAsync(w.ToTransactionId, $"Đề nghị đổi căn {w.SwapNo} bị từ chối", SwapService.Entity, w.Id, clock.UtcNow, ct);
    }

    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) =>
        await SetAsync(o, "RETURN", "DRAFT", (await SwapAsync(o.DocumentId)).LegalEntityId, ct);

    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) =>
        await SetAsync(o, "WITHDRAW", "DRAFT", (await SwapAsync(o.DocumentId)).LegalEntityId, ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, long legalEntityId, CancellationToken ct)
    {
        if (await ExecAsync("""
                UPDATE sal.UnitSwap SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị đổi căn không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, SwapService.Entity, o.DocumentId, before: new { Status = "PENDING_APPROVAL" },
            after: new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: legalEntityId, ct: ct);
    }

    private async Task<SwapRow> SwapAsync(long id) =>
        await FirstAsync<SwapRow>("""
            SELECT Id, SwapNo, LegalEntityId, FromTransactionId, ToTransactionId, Reason, FromStatus, ToQuotationId, Status, CreatedBy, SubmittedBy
            FROM sal.UnitSwap WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Đề nghị đổi căn", id);

    private async Task<TxLock> TxAsync(long id) =>
        (await FirstAsync<TxLock>("""
            SELECT Id, TransactionNo, ProjectId, PropertyId, Status, SalesUserId, AcceptedQuotationId FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @id;
            """, new { id }))!;

    private sealed record SwapRow(long Id, string SwapNo, long LegalEntityId, long FromTransactionId, long ToTransactionId, string Reason, string FromStatus,
        long? ToQuotationId, string Status, long? CreatedBy, long? SubmittedBy);

    private sealed record TxLock(long Id, string TransactionNo, long ProjectId, long PropertyId, string Status, long SalesUserId, long? AcceptedQuotationId);
}
