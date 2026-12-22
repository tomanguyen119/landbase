using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Accounting.Finance;

/// <param name="LegalEntityId">Needed only when neither a transaction nor a contract is given.</param>
public sealed record RefundInput(long? LegalEntityId, long? CustomerId, long? TransactionId, long? ContractId, string? ReasonType, string? Reason, decimal? Amount,
    string? Method, string? PayeeName, string? BankName, string? BankAccountNo, string? BankAccountName, long? EvidenceDocumentId, string? RowVersion = null);
public sealed record RefundDto(long Id, long LegalEntityId, string RefundNo, long CustomerId, long? TransactionId, long? ContractId, long? ProjectId,
    string ReasonType, string Reason, decimal Amount, string Method, string PayeeName, string? BankName, string? BankAccountNo, string? BankAccountName,
    long? EvidenceDocumentId, string Status, long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt,
    string? StatusReason, string RowVersion)
{
    public string? CustomerName { get; init; }
    public string? TransactionNo { get; init; }
    /// <summary>Money confirmed for the transaction (receipts) – shown to the approver; the refund amount is never derived from it.</summary>
    public decimal? ReceivedForTransaction { get; init; }
    /// <summary>Requested (live payment requests) and paid so far against this refund.</summary>
    public decimal Requested { get; init; }
    public decimal Paid { get; init; }
}

/// <summary>
/// Customer refunds (ADR-097): a request with a reason type (cancellation, overpayment, payment method change, other), a written reason, the amount
/// the preparer typed from the case file (never computed: the legal and accounting basis is the chief accountant's decision, BQ), the customer's
/// account for a transfer, links to the transaction / contract. Approval: workflow CUSTOMER_REFUND, never the author (four eyes, step-up, people only).
/// Then it is paid through a payment request (PayeeType CUSTOMER) to the account approved here. A refund on a transaction never exceeds the money
/// confirmed for it (less other live refunds) – a sanity check, not a rule on what is refundable.
/// </summary>
public sealed class RefundService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, ICustomerDirectory customers, ISalesTransactionDirectory deals,
    IContractDirectory contracts, IReceiptLedger receipts, IWorkflowEngine workflow, IAuditLog audit, IClock clock, ILegalHoldQuery legalHolds) : RepositoryBase(db)
{
    public const string Entity = "fin.Refund";
    public static readonly string[] ReasonTypes = ["CANCELLATION", "OVERPAYMENT", "PAYMENT_METHOD_CHANGE", "OTHER"];
    public static readonly string[] Statuses = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "PAID", "CANCELLED"];

    private sealed record Prepared(long LegalEntityId, long CustomerId, long? TransactionId, long? ContractId, long? ProjectId, string ReasonType, string Reason,
        decimal Amount, string Method, string PayeeName, string? BankName, string? BankAccountNo, string? BankAccountName, long? EvidenceDocumentId);

    public async Task<RefundDto> CreateAsync(RefundInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.RefundRequest);
        var p = await PrepareAsync(r, null, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"HT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR fin.DocNo;"):D5}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO fin.Refund (TenantId, LegalEntityId, RefundNo, CustomerId, TransactionId, ContractId, ProjectId, ReasonType, Reason, Amount, Method, PayeeName,
                    BankName, BankAccountNo, BankAccountName, EvidenceDocumentId, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @CustomerId, @TransactionId, @ContractId, @ProjectId, @ReasonType, @Reason, @Amount, @Method, @PayeeName,
                    @BankName, @BankAccountNo, @BankAccountName, @EvidenceDocumentId, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, p.LegalEntityId, no, p.CustomerId, p.TransactionId, p.ContractId, p.ProjectId, p.ReasonType, p.Reason, p.Amount, p.Method,
                    p.PayeeName, p.BankName, p.BankAccountNo, p.BankAccountName, p.EvidenceDocumentId, me.UserId });
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, p.CustomerId, p.TransactionId, p.ContractId, p.ReasonType, p.Amount, p.Method, p.BankAccountNo },
                legalEntityId: p.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<RefundDto> UpdateAsync(long id, RefundInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.RefundRequest);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var cur = await LoadAsync(id);
        if (cur.Status != "DRAFT") throw new BusinessRuleException("FIN_REFUND_LOCKED", "Chỉ sửa đề nghị hoàn tiền nháp.");
        var p = await PrepareAsync(r with { CustomerId = cur.CustomerId, LegalEntityId = cur.LegalEntityId }, id, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.Refund SET TransactionId = @TransactionId, ContractId = @ContractId, ProjectId = @ProjectId, ReasonType = @ReasonType, Reason = @Reason,
                        Amount = @Amount, Method = @Method, PayeeName = @PayeeName, BankName = @BankName, BankAccountNo = @BankAccountNo, BankAccountName = @BankAccountName,
                        EvidenceDocumentId = @EvidenceDocumentId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { p.TransactionId, p.ContractId, p.ProjectId, p.ReasonType, p.Reason, p.Amount, p.Method, p.PayeeName, p.BankName, p.BankAccountNo,
                        p.BankAccountName, p.EvidenceDocumentId, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { cur.Amount, cur.BankAccountNo }, after: new { p.Amount, p.BankAccountNo }, legalEntityId: cur.LegalEntityId,
                ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<RefundDto> SubmitAsync(long id, PaymentActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.RefundRequest);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var cur = await LoadAsync(id);
        if (cur.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình đề nghị hoàn tiền nháp.");
        await PrepareAsync(new RefundInput(cur.LegalEntityId, cur.CustomerId, cur.TransactionId, cur.ContractId, cur.ReasonType, cur.Reason, cur.Amount, cur.Method,
            cur.PayeeName, cur.BankName, cur.BankAccountNo, cur.BankAccountName, cur.EvidenceDocumentId), id, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.Refund SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), StatusReason = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(RefundWorkflowHandler.Type, id, $"Hoàn tiền {cur.RefundNo} – {cur.PayeeName}", cur.RefundNo, cur.Amount,
                cur.LegalEntityId, RefundWorkflowHandler.Standard, new[] { cur.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { cur.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: cur.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT / PENDING_APPROVAL / APPROVED (nothing requested for payment) → CANCELLED with a reason.</summary>
    public async Task<RefundDto> CancelAsync(long id, PaymentActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.RefundRequest);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var cur = await GetAsync(id, ct);
        if (cur.Status is not ("DRAFT" or "PENDING_APPROVAL" or "APPROVED")) throw new BusinessRuleException("INVALID_TRANSITION", "Không hủy được đề nghị hoàn tiền này.");
        if (cur.Requested > 0) throw new BusinessRuleException("FIN_REFUND_IN_PAYMENT", "Đã có đề nghị thanh toán cho khoản hoàn tiền này – hủy đề nghị thanh toán trước.");
        await Db.InTransactionAsync(async () =>
        {
            if (cur.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(RefundWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE fin.Refund SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, cur.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", Entity, id, before: new { cur.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: cur.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<RefundDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentView);
        var r = await LoadAsync(id);
        var names = await customers.NamesAsync([r.CustomerId], ct);
        var money = await FirstAsync<(decimal Requested, decimal Paid)>("""
            SELECT ISNULL(SUM(CASE WHEN r.Status <> 'CANCELLED' THEN r.Amount END), 0) AS Requested,
                   ISNULL((SELECT SUM(p.Amount) FROM fin.Payment p JOIN fin.PaymentRequest q ON q.Id = p.RequestId
                           WHERE q.RefundId = @id AND p.Status = 'PAID' AND p.IsDeleted = 0), 0) AS Paid
            FROM fin.PaymentRequest r WHERE r.RefundId = @id AND r.IsDeleted = 0;
            """, new { id });
        return r with
        {
            CustomerName = names.GetValueOrDefault(r.CustomerId),
            TransactionNo = r.TransactionId is { } t ? (await deals.NumbersAsync([t], ct)).GetValueOrDefault(t) : null,
            ReceivedForTransaction = r.TransactionId is { } tx ? await receipts.ConfirmedTotalForTransactionAsync(tx, ct) : null,
            Requested = money.Requested,
            Paid = money.Paid,
        };
    }

    public async Task<IReadOnlyList<RefundDto>> ListAsync(string? status, long? transactionId, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentView);
        var rows = (await QueryAsync<RefundDto>(Select + """
             WHERE IsDeleted = 0 AND (@st IS NULL OR Status = @st) AND (@transactionId IS NULL OR TransactionId = @transactionId)
             ORDER BY Id DESC OFFSET 0 ROWS FETCH NEXT 500 ROWS ONLY;
            """, new { st = Input.OptionalOneOf(status, "status", Statuses), transactionId })).ToList();
        var names = await customers.NamesAsync(rows.Select(x => x.CustomerId).Distinct().ToList(), ct);
        return rows.Select(x => x with { CustomerName = names.GetValueOrDefault(x.CustomerId) }).ToList();
    }

    private const string Select = """
        SELECT Id, LegalEntityId, RefundNo, CustomerId, TransactionId, ContractId, ProjectId, ReasonType, Reason, Amount, Method, PayeeName, BankName, BankAccountNo,
               BankAccountName, EvidenceDocumentId, Status, CreatedBy, CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, StatusReason,
               CONVERT(varchar(20), CAST(RowVersion AS bigint)) AS RowVersion
        FROM fin.Refund
        """;

    private async Task<RefundDto> LoadAsync(long id) =>
        await FirstAsync<RefundDto>(Select + " WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Đề nghị hoàn tiền", id);

    private async Task<Prepared> PrepareAsync(RefundInput r, long? refundId, CancellationToken ct)
    {
        var customerId = Input.Required(r.CustomerId, "customerId");
        var reasonType = Input.OneOf(r.ReasonType, "reasonType", ReasonTypes);
        var reason = Input.Reason(r.Reason);
        var amount = FinanceInput.Amount(r.Amount, "amount");
        var method = Input.OneOf(r.Method, "method", PaymentService.Methods);
        var payee = Input.Text(r.PayeeName, "payeeName", 255);
        string? bank = null, number = null, holder = null;
        if (method == "BANK_TRANSFER")
        {
            bank = Input.Text(r.BankName, "bankName", 200);
            number = FinanceInput.BankAccountNo(r.BankAccountNo, "bankAccountNo");
            holder = Input.Text(r.BankAccountName, "bankAccountName", 200);
        }
        long? le = null, projectId = null;
        if (r.ContractId is { } contractId)
        {
            var c = await contracts.GetAsync(contractId, ct) ?? throw new NotFoundException("Hợp đồng", contractId);
            if (r.TransactionId is { } t && t != c.TransactionId) throw ValidationException.For("contractId", "Hợp đồng không thuộc giao dịch đã chọn.");
            (le, projectId) = (c.LegalEntityId, c.ProjectId);
            r = r with { TransactionId = c.TransactionId };
        }
        if (r.TransactionId is { } txId)
        {
            var t = await deals.GetAsync(txId, ct) ?? throw new NotFoundException("Giao dịch", txId);
            // ADR-122 (LD-014): no refund is prepared, submitted or approved for a unit / transaction under an active legal hold.
            await legalHolds.EnsureNotHeldAsync(t.PropertyId, t.Id, "hoàn tiền cho khách", ct);
            (le, projectId) = (t.LegalEntityId, t.ProjectId);
            var received = await receipts.ConfirmedTotalForTransactionAsync(txId, ct);
            var other = await ScalarAsync<decimal>("""
                SELECT ISNULL(SUM(Amount), 0) FROM fin.Refund WHERE TransactionId = @txId AND Status <> 'CANCELLED' AND IsDeleted = 0 AND (@refundId IS NULL OR Id <> @refundId);
                """, new { txId, refundId });
            if (amount + other > received)
                throw new BusinessRuleException("FIN_REFUND_EXCEEDS_RECEIVED",
                    $"Số hoàn ({amount:N0} đ) cộng các khoản hoàn khác ({other:N0} đ) vượt số tiền đã thu được xác nhận của giao dịch ({received:N0} đ).");
        }
        var legalEntity = FinanceInput.LegalEntity(me, le ?? r.LegalEntityId);
        if (await customers.GetAsync(customerId, legalEntity, ct) is null) throw ValidationException.For("customerId", "Không tìm thấy khách hàng trong pháp nhân.");
        return new Prepared(legalEntity, customerId, r.TransactionId, r.ContractId, projectId, reasonType, reason, amount, method, payee, bank, number, holder,
            r.EvidenceDocumentId);
    }
}

/// <summary>Approval of a customer refund (workflow CUSTOMER_REFUND): approved → APPROVED, never by its author; rejected / returned / withdrawn → DRAFT.</summary>
public sealed class RefundWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock, ISalesTransactionDirectory deals, ILegalHoldQuery legalHolds)
    : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "CUSTOMER_REFUND";
    public const string Standard = "STANDARD";
    public static WorkflowDocumentType Registration => new(Type, "Duyệt hoàn tiền khách hàng", AccountingModule.Code, FinancePermissions.RefundApprove, [Standard]);
    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập đề nghị hoàn tiền không tự duyệt.", p.CreatedBy);   // ADR-129
        // ADR-122: a legal hold placed while the refund was pending stops the approval.
        if (await ScalarAsync<long?>("SELECT TransactionId FROM fin.Refund WHERE Id = @Id;", new { p.Id }) is { } txId
            && await deals.GetAsync(txId, ct) is { } deal)
            await legalHolds.EnsureNotHeldAsync(deal.PropertyId, deal.Id, "duyệt hoàn tiền cho khách", ct);
        await SetAsync(o, p, "APPROVED", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy)> LoadAsync(long id)
    {
        var p = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, Status, CreatedBy FROM fin.Refund WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (p == default) throw new NotFoundException("Đề nghị hoàn tiền", id);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị hoàn tiền không ở trạng thái chờ duyệt.");
        return p;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy) p, string to, string action, bool approve,
        CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE fin.Refund SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, StatusReason = CASE WHEN @approve = 1 THEN NULL ELSE @Comment END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, o.Comment, p.Id });
        await audit.WriteAsync(action, RefundService.Entity, p.Id, before: new { p.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: p.LegalEntityId, ct: ct);
    }
}
