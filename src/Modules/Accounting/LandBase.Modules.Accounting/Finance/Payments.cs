using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Budget.Contracts;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Accounting.Finance;

public sealed record AllocationInput(long? InvoiceId, decimal? Amount);
/// <param name="Amount">Without allocations (an advance, a refund); with allocations it is their sum.</param>
/// <param name="PayeeBankAccountNo">Optional check: must be the supplier's approved account (ADR-096); taken from the supplier when empty.</param>
public sealed record PaymentRequestInput(string? PayeeType, long? SupplierId, long? RefundId, long? ProjectId, string? CostCode, string? Purpose, string? Method,
    decimal? Amount, string? PayeeBankAccountNo, DateOnly? DueDate, IReadOnlyList<AllocationInput>? Allocations, string? RowVersion = null);
public sealed record PaymentActionRequest(string? RowVersion, string? Reason = null);
public sealed record PayInput(long? CashAccountId, DateOnly? PaymentDate, string? BankReference, string? Note, string? RowVersion);
public sealed record ReverseInput(string? Reason);

public sealed record AllocationDto(long InvoiceId, string InvoiceNo, DateOnly? DueDate, decimal InvoiceTotal, decimal Amount);
public sealed record PaymentDto(long Id, long LegalEntityId, string PaymentNo, long RequestId, string RequestNo, long CashAccountId, string CashAccountCode, string PayeeType,
    string PayeeName, DateOnly PaymentDate, decimal Amount, string Method, string? PayeeBankAccountNo, string? BankReference, string? Note, long? ProjectId,
    string? CostCode, string Status, long? CreatedBy, DateTime CreatedAt, long? ReversedBy, DateTime? ReversedAt, string? ReverseReason)
{
    /// <summary>ADR-097: whether an active posting rule covers this payment (else no journal draft is prepared) and its live entry, if any.</summary>
    public PostingInfo? Posting { get; init; }
}
public sealed record PostingInfo(string SourceType, string? Variant, bool RuleConfigured, string? EntryNo, string? EntryStatus);
public sealed record PaymentRequestDto(long Id, long LegalEntityId, string RequestNo, string PayeeType, long? SupplierId, long? RefundId, long? ProjectId,
    string? CostCode, string Purpose, decimal Amount, string Method, string PayeeName, string? PayeeBankName, string? PayeeBankAccountNo,
    string? PayeeBankAccountName, DateOnly? DueDate, string BudgetCheck, string? BudgetNote, string Status, long? CreatedBy, DateTime CreatedAt,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion)
{
    public IReadOnlyList<AllocationDto> Allocations { get; init; } = [];
    public IReadOnlyList<PaymentDto> Payments { get; init; } = [];
    /// <summary>The supplier has a bank change waiting for approval: the account in force is still the one shown (ADR-096).</summary>
    public bool BankChangePending { get; init; }
}
public sealed record PaymentRequestListItem(long Id, long LegalEntityId, string RequestNo, string PayeeType, string PayeeName, long? ProjectId, string? CostCode,
    string Purpose, decimal Amount, string Method, DateOnly? DueDate, string BudgetCheck, string Status, DateTime CreatedAt);

/// <summary>
/// Payment requests and payments (ADR-097): đề nghị thanh toán → phiếu chi / ủy nhiệm chi.
/// <list type="bullet">
/// <item>A request pays a supplier / contractor (allocated to its ACCEPTED invoices, never beyond what is still open, never a 3-way MISMATCH) or a
///   customer refund approved before (CUSTOMER). A bank transfer goes only to the account in force: the supplier's approved account (ADR-096) or
///   the account approved on the refund. Approval: workflow PAYMENT_REQUEST, never the author (four eyes, step-up, people only).</item>
/// <item>Budget check (project + cost code): approved budget of the code vs paid + requested; the tenant decides WARN (recorded, shown) or BLOCK
///   (submission refused) – FIN_PAYABLES. No approved budget line counts as over budget.</item>
/// <item>Paying: a second person (not the author) records the payment from an active cash book / bank account of the legal entity; the payee account
///   is checked again (a supplier account changed since ⇒ refused). Reversal (reason) puts the request back to APPROVED. Nothing is deleted.</item>
/// <item>No journal is posted. A payment gets a journal DRAFT only through an active posting rule declared by accountants (ADR-041).</item>
/// </list>
/// </summary>
public sealed class PaymentService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IPayables payables, IBudgetLookup budgets,
    IProjectDirectory projects, ITenantSettings settings, IWorkflowEngine workflow, IPostingSourceStatus postings, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string RequestEntity = "fin.PaymentRequest";
    public const string PaymentEntity = "fin.Payment";
    public static readonly string[] PayeeTypes = ["SUPPLIER", "CUSTOMER"];
    public static readonly string[] Methods = ["BANK_TRANSFER", "CASH"];
    public static readonly string[] Statuses = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "PAID", "CANCELLED"];
    public const int MaxAllocations = 200;

    private sealed record Prepared(long LegalEntityId, string PayeeType, long? SupplierId, long? RefundId, long? ProjectId, string? CostCode, string Purpose,
        decimal Amount, string Method, string PayeeName, string? BankName, string? BankAccountNo, string? BankAccountName, DateOnly? DueDate,
        IReadOnlyList<(long InvoiceId, decimal Amount)> Allocations);

    // ------------------------------------------------------------------ requests

    public async Task<PaymentRequestDto> CreateAsync(PaymentRequestInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentRequest);
        var p = await PrepareAsync(r, null, ct);
        var (check, note) = await BudgetAsync(p, null);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"DNTT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR fin.DocNo;"):D5}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO fin.PaymentRequest (TenantId, LegalEntityId, RequestNo, PayeeType, SupplierId, RefundId, ProjectId, CostCode, Purpose, Amount, Method, PayeeName,
                    PayeeBankName, PayeeBankAccountNo, PayeeBankAccountName, DueDate, BudgetCheck, BudgetNote, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @PayeeType, @SupplierId, @RefundId, @ProjectId, @CostCode, @Purpose, @Amount, @Method, @PayeeName,
                    @BankName, @BankAccountNo, @BankAccountName, @DueDate, @check, @note, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, p.LegalEntityId, no, p.PayeeType, p.SupplierId, p.RefundId, p.ProjectId, p.CostCode, p.Purpose, p.Amount, p.Method, p.PayeeName,
                    p.BankName, p.BankAccountNo, p.BankAccountName, p.DueDate, check, note, me.UserId });
            await InsertAllocationsAsync(newId, p.Allocations);
            await audit.WriteAsync("CREATE", RequestEntity, newId, after: new { no, p.PayeeType, p.SupplierId, p.RefundId, p.Amount, p.Method, p.BankAccountNo,
                allocations = p.Allocations.Count, check }, legalEntityId: p.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<PaymentRequestDto> UpdateAsync(long id, PaymentRequestInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentRequest);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var cur = await LoadAsync(id);
        if (cur.Status != "DRAFT") throw new BusinessRuleException("FIN_REQUEST_LOCKED", "Chỉ sửa đề nghị thanh toán nháp.");
        var p = await PrepareAsync(r with { PayeeType = cur.PayeeType }, id, ct);
        if (p.LegalEntityId != cur.LegalEntityId) throw ValidationException.For("supplierId", "Không đổi pháp nhân của đề nghị.");
        var (check, note) = await BudgetAsync(p, id);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.PaymentRequest SET SupplierId = @SupplierId, RefundId = @RefundId, ProjectId = @ProjectId, CostCode = @CostCode, Purpose = @Purpose,
                        Amount = @Amount, Method = @Method, PayeeName = @PayeeName, PayeeBankName = @BankName, PayeeBankAccountNo = @BankAccountNo,
                        PayeeBankAccountName = @BankAccountName, DueDate = @DueDate, BudgetCheck = @check, BudgetNote = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { p.SupplierId, p.RefundId, p.ProjectId, p.CostCode, p.Purpose, p.Amount, p.Method, p.PayeeName, p.BankName, p.BankAccountNo,
                        p.BankAccountName, p.DueDate, check, note, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM fin.PaymentAllocation WHERE RequestId = @id;", new { id });
            await InsertAllocationsAsync(id, p.Allocations);
            await audit.WriteAsync("UPDATE", RequestEntity, id, before: new { cur.Amount, cur.PayeeBankAccountNo }, after: new { p.Amount, p.BankAccountNo, check },
                legalEntityId: cur.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → PENDING_APPROVAL (workflow PAYMENT_REQUEST; the author never approves). Allocations and budget are checked again.</summary>
    public async Task<PaymentRequestDto> SubmitAsync(long id, PaymentActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentRequest);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var cur = await LoadAsync(id);
        if (cur.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình đề nghị nháp.");
        var p = await PrepareAsync(ToInput(cur), id, ct);
        var (check, note) = await BudgetAsync(p, id);
        if (check is "OVER" or "NO_BUDGET" && PayablesSettings.Read(await settings.GetAsync(PayablesSettings.Key, ct)).BudgetCheck == "BLOCK")
            throw new BusinessRuleException("FIN_BUDGET_EXCEEDED", note ?? "Vượt ngân sách của mã chi phí.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.PaymentRequest SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), StatusReason = NULL,
                        BudgetCheck = @check, BudgetNote = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv, check, note }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(PaymentRequestWorkflowHandler.Type, id, $"Đề nghị thanh toán {cur.RequestNo} – {cur.PayeeName}",
                cur.RequestNo, cur.Amount, cur.LegalEntityId, PaymentRequestWorkflowHandler.Standard,
                new[] { cur.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", RequestEntity, id, before: new { cur.Status }, after: new { Status = "PENDING_APPROVAL", check }, legalEntityId: cur.LegalEntityId,
                ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT / PENDING_APPROVAL (approval withdrawn) / APPROVED (not paid) → CANCELLED with a reason; the allocations are released.</summary>
    public async Task<PaymentRequestDto> CancelAsync(long id, PaymentActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentRequest);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var cur = await LoadAsync(id);
        if (cur.Status is not ("DRAFT" or "PENDING_APPROVAL" or "APPROVED")) throw new BusinessRuleException("INVALID_TRANSITION", "Không hủy được đề nghị ở trạng thái này.");
        await Db.InTransactionAsync(async () =>
        {
            if (cur.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(PaymentRequestWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE fin.PaymentRequest SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, cur.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", RequestEntity, id, before: new { cur.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: cur.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<PaymentRequestDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentView);
        var r = await LoadAsync(id);
        var allocations = (await QueryAsync<(long InvoiceId, decimal Amount)>("SELECT InvoiceId, Amount FROM fin.PaymentAllocation WHERE RequestId = @id ORDER BY Id;",
            new { id })).ToList();
        var invoices = allocations.Count == 0 ? new Dictionary<long, PayableInvoice>()
            : (await payables.AcceptedAsync(r.LegalEntityId, r.SupplierId, allocations.Select(a => a.InvoiceId).ToList(), ct)).ToDictionary(i => i.Id);
        var pending = r.SupplierId is { } sid && (await payables.SupplierAsync(sid, ct))?.BankChangePending == true;
        return r with
        {
            Allocations = allocations.Select(a => invoices.TryGetValue(a.InvoiceId, out var i)
                ? new AllocationDto(a.InvoiceId, i.InvoiceNo, i.DueDate, i.TotalAmount, a.Amount) : new AllocationDto(a.InvoiceId, "?", null, 0, a.Amount)).ToList(),
            Payments = await PaymentsAsync(" WHERE p.RequestId = @id AND p.IsDeleted = 0 ORDER BY p.Id;", new { id }),
            BankChangePending = pending,
        };
    }

    public async Task<PagedResult<PaymentRequestListItem>> ListAsync(string? status, string? payeeType, long? supplierId, string? q, int page, int pageSize,
        CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentView);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var p = new { st = Input.OptionalOneOf(status, "status", Statuses), pt = Input.OptionalOneOf(payeeType, "payeeType", PayeeTypes), supplierId,
            search = Like(q), skip = (page - 1) * pageSize, size = pageSize };
        const string where = """
            FROM fin.PaymentRequest r WHERE r.IsDeleted = 0 AND (@st IS NULL OR r.Status = @st) AND (@pt IS NULL OR r.PayeeType = @pt)
              AND (@supplierId IS NULL OR r.SupplierId = @supplierId) AND (@search IS NULL OR r.RequestNo LIKE @search OR r.PayeeName LIKE @search OR r.Purpose LIKE @search)
            """;
        var total = await ScalarAsync<long>("SELECT COUNT(*) " + where, p);
        var rows = (await QueryAsync<PaymentRequestListItem>("""
            SELECT r.Id, r.LegalEntityId, r.RequestNo, r.PayeeType, r.PayeeName, r.ProjectId, r.CostCode, r.Purpose, r.Amount, r.Method, r.DueDate, r.BudgetCheck,
                   r.Status, r.CreatedAt
            """ + " " + where + " ORDER BY r.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        return new PagedResult<PaymentRequestListItem>(rows, page, pageSize, total);
    }

    private const string RequestSelect = """
        SELECT Id, LegalEntityId, RequestNo, PayeeType, SupplierId, RefundId, ProjectId, CostCode, Purpose, Amount, Method, PayeeName, PayeeBankName,
               PayeeBankAccountNo, PayeeBankAccountName, DueDate, BudgetCheck, BudgetNote, Status, CreatedBy, CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy,
               ApprovedAt, StatusReason, CONVERT(varchar(20), CAST(RowVersion AS bigint)) AS RowVersion
        FROM fin.PaymentRequest
        """;

    internal async Task<PaymentRequestDto> LoadAsync(long id) =>
        await FirstAsync<PaymentRequestDto>(RequestSelect + " WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Đề nghị thanh toán", id);

    private static PaymentRequestInput ToInput(PaymentRequestDto r) => new(r.PayeeType, r.SupplierId, r.RefundId, r.ProjectId, r.CostCode, r.Purpose, r.Method,
        r.Amount, r.PayeeBankAccountNo, r.DueDate, null);

    /// <summary>Validates the request (payee, approved bank account, allocations, project) and returns what will be stored.</summary>
    private async Task<Prepared> PrepareAsync(PaymentRequestInput r, long? requestId, CancellationToken ct)
    {
        var type = Input.OneOf(r.PayeeType, "payeeType", PayeeTypes);
        var purpose = Input.Text(r.Purpose, "purpose", 1000);
        var method = Input.OneOf(r.Method, "method", Methods);
        var costCode = string.IsNullOrWhiteSpace(r.CostCode) ? null : Input.Code(r.CostCode, "costCode");
        var allocations = new List<(long InvoiceId, decimal Amount)>();
        if (requestId is { } rid && r.Allocations is null)   // submit: the stored allocations
            allocations.AddRange(await QueryAsync<(long, decimal)>("SELECT InvoiceId, Amount FROM fin.PaymentAllocation WHERE RequestId = @rid ORDER BY Id;", new { rid }));
        else
        {
            var list = r.Allocations ?? [];
            if (list.Count > MaxAllocations) throw ValidationException.For("allocations", $"Tối đa {MaxAllocations} hóa đơn.");
            foreach (var (a, i) in list.Select((a, i) => (a, i)))
            {
                var inv = Input.Required(a.InvoiceId, $"allocations[{i}].invoiceId");
                if (allocations.Any(x => x.InvoiceId == inv)) throw ValidationException.For($"allocations[{i}].invoiceId", "Hóa đơn bị lặp.");
                allocations.Add((inv, FinanceInput.Amount(a.Amount, $"allocations[{i}].amount")));
            }
        }

        if (type == "SUPPLIER")
        {
            if (r.RefundId is not null) throw ValidationException.For("refundId", "Đề nghị trả nhà cung cấp không gắn đề nghị hoàn tiền.");
            var supplierId = Input.Required(r.SupplierId, "supplierId");
            var s = await payables.SupplierAsync(supplierId, ct) ?? throw new NotFoundException("Nhà cung cấp", supplierId);
            var le = FinanceInput.LegalEntity(me, s.LegalEntityId);
            string? bank = null, number = null, holder = null;
            if (method == "BANK_TRANSFER")
            {
                if (s.BankAccountNo is null)
                    throw new BusinessRuleException("FIN_PAYEE_NO_BANK", "Nhà cung cấp chưa có tài khoản ngân hàng đã duyệt – đề nghị đổi tài khoản và chờ người khác duyệt (ADR-096).");
                if (!string.IsNullOrWhiteSpace(r.PayeeBankAccountNo) && FinanceInput.Normalize(r.PayeeBankAccountNo) != FinanceInput.Normalize(s.BankAccountNo))
                    throw new BusinessRuleException("FIN_PAYEE_BANK_MISMATCH",
                        "Chỉ chuyển khoản tới tài khoản ngân hàng đã duyệt của nhà cung cấp. Tài khoản khác phải qua đề nghị đổi tài khoản và người khác duyệt.");
                (bank, number, holder) = (s.BankName, s.BankAccountNo, s.BankAccountName);
            }
            decimal amount;
            var invoices = new Dictionary<long, PayableInvoice>();
            if (allocations.Count > 0)
            {
                invoices = (await payables.AcceptedAsync(le, supplierId, allocations.Select(a => a.InvoiceId).ToList(), ct)).ToDictionary(i => i.Id);
                var open = await ReservedAsync(allocations.Select(a => a.InvoiceId).ToList(), requestId);
                foreach (var (a, i) in allocations.Select((a, i) => (a, i)))
                {
                    if (!invoices.TryGetValue(a.InvoiceId, out var inv))
                        throw ValidationException.For($"allocations[{i}].invoiceId", "Không phải hóa đơn đã chấp nhận của nhà cung cấp này.");
                    if (inv.MatchStatus == "MISMATCH")
                        throw new BusinessRuleException("AP_INVOICE_MISMATCH",
                            $"Hóa đơn {inv.InvoiceNo} lệch đơn mua / nhận hàng {inv.MatchExcess:N0} đ (quá dung sai) – chưa được thanh toán.");
                    var left = inv.TotalAmount - open.GetValueOrDefault(a.InvoiceId);
                    if (a.Amount > left)
                        throw new BusinessRuleException("FIN_OVER_ALLOCATION", $"Hóa đơn {inv.InvoiceNo} chỉ còn {Math.Max(0, left):N0} đ chưa đề nghị / chưa trả.");
                }
                amount = allocations.Sum(a => a.Amount);
                if (r.Amount is { } typed && typed != amount) throw ValidationException.For("amount", "Số tiền phải bằng tổng phân bổ vào hóa đơn.");
            }
            else amount = FinanceInput.Amount(r.Amount, "amount");
            var projects1 = invoices.Values.Select(i => i.ProjectId).Distinct().ToList();
            var codes = invoices.Values.Select(i => i.CostCode).Distinct().ToList();
            var projectId = r.ProjectId ?? (projects1.Count == 1 ? projects1[0] : null);
            costCode ??= codes.Count == 1 ? codes[0] : null;
            await CheckProjectAsync(projectId, le, ct);
            return new Prepared(le, type, supplierId, null, projectId, costCode, purpose, amount, method, s.SupplierName, bank, number, holder,
                r.DueDate ?? invoices.Values.Where(i => i.DueDate is not null).Select(i => i.DueDate).Min(), allocations);
        }

        // CUSTOMER: an APPROVED refund; amount within what is not yet requested; the refund's approved method and bank account.
        if (r.SupplierId is not null || allocations.Count > 0) throw ValidationException.For("supplierId", "Hoàn tiền khách không gắn nhà cung cấp / hóa đơn.");
        var refundId = Input.Required(r.RefundId, "refundId");
        var f = await FirstAsync<(long LegalEntityId, string Status, decimal Amount, string Method, string PayeeName, string? BankName, string? BankAccountNo,
            string? BankAccountName, long? ProjectId, string RefundNo)>("""
            SELECT LegalEntityId, Status, Amount, Method, PayeeName, BankName, BankAccountNo, BankAccountName, ProjectId, RefundNo
            FROM fin.Refund WHERE Id = @refundId AND IsDeleted = 0;
            """, new { refundId });
        if (f == default) throw new NotFoundException("Đề nghị hoàn tiền", refundId);
        if (f.Status != "APPROVED") throw new BusinessRuleException("FIN_REFUND_NOT_APPROVED", "Chỉ chi hoàn tiền theo đề nghị hoàn tiền đã duyệt.");
        if (method != f.Method) throw ValidationException.For("method", "Hình thức chi theo đề nghị hoàn tiền đã duyệt.");
        if (!string.IsNullOrWhiteSpace(r.PayeeBankAccountNo) && FinanceInput.Normalize(r.PayeeBankAccountNo) != FinanceInput.Normalize(f.BankAccountNo))
            throw new BusinessRuleException("FIN_PAYEE_BANK_MISMATCH", "Chỉ chuyển khoản tới tài khoản đã duyệt trên đề nghị hoàn tiền.");
        var requested = await ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(Amount), 0) FROM fin.PaymentRequest WHERE RefundId = @refundId AND Status <> 'CANCELLED' AND IsDeleted = 0 AND (@requestId IS NULL OR Id <> @requestId);
            """, new { refundId, requestId });
        var refundAmount = r.Amount is null ? f.Amount - requested : FinanceInput.Amount(r.Amount, "amount");
        if (refundAmount <= 0 || refundAmount + requested > f.Amount)
            throw new BusinessRuleException("FIN_OVER_ALLOCATION", $"Đề nghị hoàn tiền {f.RefundNo} chỉ còn {Math.Max(0, f.Amount - requested):N0} đ chưa đề nghị chi.");
        var leC = FinanceInput.LegalEntity(me, f.LegalEntityId);
        return new Prepared(leC, type, null, refundId, f.ProjectId, costCode, purpose, refundAmount, method, f.PayeeName,
            method == "BANK_TRANSFER" ? f.BankName : null, method == "BANK_TRANSFER" ? f.BankAccountNo : null, method == "BANK_TRANSFER" ? f.BankAccountName : null,
            r.DueDate, []);
    }

    private async Task CheckProjectAsync(long? projectId, long le, CancellationToken ct)
    {
        if (projectId is not { } pid) return;
        var p = await projects.GetProjectAsync(pid, ct);
        if (p is null || p.LegalEntityId != le) throw ValidationException.For("projectId", "Dự án không thuộc pháp nhân của đề nghị.");
    }

    /// <summary>Per invoice: money in live requests (not cancelled) other than <paramref name="exceptRequest"/>.</summary>
    private async Task<Dictionary<long, decimal>> ReservedAsync(IReadOnlyCollection<long> invoiceIds, long? exceptRequest) =>
        (await QueryAsync<(long InvoiceId, decimal Amount)>("""
            SELECT a.InvoiceId, SUM(a.Amount) FROM fin.PaymentAllocation a JOIN fin.PaymentRequest r ON r.Id = a.RequestId
            WHERE a.InvoiceId IN @ids AND r.Status <> 'CANCELLED' AND r.IsDeleted = 0 AND (@exceptRequest IS NULL OR r.Id <> @exceptRequest)
            GROUP BY a.InvoiceId;
            """, new { ids = invoiceIds.DefaultIfEmpty(-1).ToArray(), exceptRequest })).ToDictionary(x => x.InvoiceId, x => x.Amount);

    /// <summary>Budget of the cost code (approved version) vs paid + live requests of the project and code (this one included).</summary>
    private async Task<(string Check, string? Note)> BudgetAsync(Prepared p, long? requestId)
    {
        if (p.ProjectId is not { } projectId || p.CostCode is not { } code) return ("NOT_APPLICABLE", null);
        var budget = await budgets.ApprovedAmountAsync(projectId, code);
        var used = await ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(Amount), 0) FROM fin.PaymentRequest
            WHERE ProjectId = @projectId AND CostCode = @code AND Status IN ('PENDING_APPROVAL', 'APPROVED', 'PAID') AND IsDeleted = 0
              AND (@requestId IS NULL OR Id <> @requestId);
            """, new { projectId, code, requestId });
        if (budget is null) return ("NO_BUDGET", $"Mã chi phí {code} không có trong ngân sách đã duyệt của dự án.");
        var after = used + p.Amount;
        return after > budget
            ? ("OVER", $"Vượt ngân sách mã {code}: ngân sách {budget:N0} đ, đã chi / đề nghị {used:N0} đ, đề nghị này {p.Amount:N0} đ (vượt {after - budget:N0} đ).")
            : ("WITHIN", $"Trong ngân sách mã {code}: còn {budget - after:N0} đ sau đề nghị này.");
    }

    private async Task InsertAllocationsAsync(long requestId, IReadOnlyList<(long InvoiceId, decimal Amount)> allocations)
    {
        foreach (var (invoiceId, amount) in allocations)
            await ExecAsync("INSERT INTO fin.PaymentAllocation (TenantId, RequestId, InvoiceId, Amount, CreatedBy) VALUES (@TenantId, @requestId, @invoiceId, @amount, @UserId);",
                new { me.TenantId, requestId, invoiceId, amount, me.UserId });
    }

    // ------------------------------------------------------------------ payments

    /// <summary>
    /// Pays an APPROVED request from an active cash book / bank account of its legal entity (a bank transfer needs a bank account). Not the request's
    /// author. A supplier transfer is refused when the supplier's approved account is no longer the one on the request (FIN_PAYEE_BANK_CHANGED).
    /// </summary>
    public async Task<PaymentRequestDto> PayAsync(long requestId, PayInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentExecute);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var req = await LoadAsync(requestId);
        if (req.Status != "APPROVED") throw new BusinessRuleException("FIN_REQUEST_NOT_APPROVED", "Chỉ chi theo đề nghị thanh toán đã duyệt, chưa chi.");
        if (req.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người lập đề nghị không tự lập phiếu chi (cần người thứ hai).");
        var accountId = Input.Required(r.CashAccountId, "cashAccountId");
        var account = await FirstAsync<(long LegalEntityId, string Kind, string Status, string AccountCode)>(
            "SELECT LegalEntityId, Kind, Status, AccountCode FROM fin.CashAccount WHERE Id = @accountId AND IsDeleted = 0;", new { accountId });
        if (account == default || account.LegalEntityId != req.LegalEntityId || account.Status != "ACTIVE")
            throw ValidationException.For("cashAccountId", "Quỹ / tài khoản phải đang dùng và thuộc pháp nhân của đề nghị.");
        if (req.Method == "BANK_TRANSFER" && account.Kind != "BANK") throw ValidationException.For("cashAccountId", "Chuyển khoản phải chi từ tài khoản ngân hàng.");
        var date = r.PaymentDate ?? clock.BusinessToday;
        if (date > clock.BusinessToday) throw ValidationException.For("paymentDate", "Ngày chi không sau hôm nay.");
        var bankRef = Input.Optional(r.BankReference, "bankReference", 100);
        var note = Input.Optional(r.Note, "note", 1000);
        if (req.PayeeType == "SUPPLIER" && req.SupplierId is { } sid)
        {
            var s = await payables.SupplierAsync(sid, ct) ?? throw new NotFoundException("Nhà cung cấp", sid);
            if (req.Method == "BANK_TRANSFER" && FinanceInput.Normalize(s.BankAccountNo) != FinanceInput.Normalize(req.PayeeBankAccountNo))
                throw new BusinessRuleException("FIN_PAYEE_BANK_CHANGED",
                    "Tài khoản ngân hàng đã duyệt của nhà cung cấp đã thay đổi sau khi lập đề nghị – hủy và lập đề nghị mới.");
            var allocated = (await QueryAsync<long>("SELECT InvoiceId FROM fin.PaymentAllocation WHERE RequestId = @requestId;", new { requestId })).ToList();
            if (allocated.Count > 0 && (await payables.AcceptedAsync(req.LegalEntityId, sid, allocated, ct)) is var inv
                && (inv.Count != allocated.Count || inv.Any(i => i.MatchStatus == "MISMATCH")))
                throw new BusinessRuleException("AP_INVOICE_MISMATCH", "Có hóa đơn của đề nghị không còn khớp đơn mua / nhận hàng – chưa chi được.");
        }
        long paymentId;
        try
        {
            paymentId = await Db.InTransactionAsync(async () =>
            {
                var no = $"{(req.Method == "CASH" ? "PC" : "UNC")}{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR fin.DocNo;"):D5}";
                var newId = await ScalarAsync<long>("""
                    INSERT INTO fin.Payment (TenantId, LegalEntityId, PaymentNo, RequestId, CashAccountId, PayeeType, PaymentDate, Amount, Method, PayeeBankAccountNo,
                        BankReference, Note, ProjectId, CostCode, Status, CreatedBy)
                    VALUES (@TenantId, @LegalEntityId, @no, @requestId, @accountId, @PayeeType, @date, @Amount, @Method, @PayeeBankAccountNo, @bankRef, @note,
                        @ProjectId, @CostCode, 'PAID', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint); -- the table has a trigger
                    """, new { me.TenantId, req.LegalEntityId, no, requestId, accountId, req.PayeeType, date, req.Amount, req.Method, req.PayeeBankAccountNo, bankRef,
                        note, req.ProjectId, req.CostCode, me.UserId });
                if (await ExecAsync("""
                        UPDATE fin.PaymentRequest SET Status = 'PAID', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @requestId AND Status = 'APPROVED' AND CAST(RowVersion AS bigint) = @rv;
                        """, new { me.UserId, requestId, rv }) == 0)
                    throw new ConcurrencyConflictException();
                if (req.RefundId is { } refundId) await SyncRefundAsync(refundId);
                await audit.WriteAsync("PAY", PaymentEntity, newId, after: new { no, requestId, req.RequestNo, accountId, date, req.Amount, req.Method,
                    req.PayeeBankAccountNo, bankRef }, legalEntityId: req.LegalEntityId, ct: ct);
                return newId;
            }, ct: ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { throw new ConflictException("Đề nghị này đã được chi.", "FIN_ALREADY_PAID"); }
        catch (SqlException e) when (e.Number == 51803)
        {
            throw new BusinessRuleException("FIN_PAYMENT_SOURCE", "Phiếu chi phải theo đề nghị đã duyệt, từ quỹ / tài khoản đang dùng của cùng pháp nhân.");
        }
        return await GetAsync(requestId, ct);
    }

    /// <summary>A refund is PAID when its paid payments cover its amount, back to APPROVED otherwise (a payment reversed).</summary>
    private async Task SyncRefundAsync(long refundId) =>
        await ExecAsync("""
            UPDATE f SET Status = CASE WHEN p.Paid >= f.Amount THEN 'PAID' ELSE 'APPROVED' END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            FROM fin.Refund f
            CROSS APPLY (SELECT ISNULL(SUM(x.Amount), 0) AS Paid FROM fin.Payment x JOIN fin.PaymentRequest r ON r.Id = x.RequestId
                         WHERE r.RefundId = f.Id AND x.Status = 'PAID' AND x.IsDeleted = 0) p
            WHERE f.Id = @refundId AND f.Status IN ('APPROVED', 'PAID') AND f.Status <> CASE WHEN p.Paid >= f.Amount THEN 'PAID' ELSE 'APPROVED' END;
            """, new { refundId, me.UserId });

    /// <summary>PAID → REVERSED with a reason (the bank returned it, a mistake); the request goes back to APPROVED (cancel it or pay again).</summary>
    public async Task<PaymentRequestDto> ReverseAsync(long paymentId, ReverseInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentExecute);
        var reason = Input.Reason(r.Reason);
        var p = (await PaymentsAsync(" WHERE p.Id = @paymentId AND p.IsDeleted = 0;", new { paymentId })).FirstOrDefault()
            ?? throw new NotFoundException("Phiếu chi", paymentId);
        if (p.Status != "PAID") throw new BusinessRuleException("INVALID_TRANSITION", "Phiếu chi đã được đảo.");
        var req = await LoadAsync(p.RequestId);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.Payment SET Status = 'REVERSED', ReversedBy = @UserId, ReversedAt = @now, ReverseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @paymentId AND Status = 'PAID';
                    """, new { me.UserId, now = clock.UtcNow, reason, paymentId }) == 0) throw new ConcurrencyConflictException();
            await ExecAsync("UPDATE fin.PaymentRequest SET Status = 'APPROVED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @RequestId AND Status = 'PAID';",
                new { me.UserId, p.RequestId });
            if (req.RefundId is { } refundId) await SyncRefundAsync(refundId);
            await audit.WriteAsync("REVERSE", PaymentEntity, paymentId, before: new { p.Status }, after: new { Status = "REVERSED", reason, p.Amount },
                legalEntityId: req.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(p.RequestId, ct);
    }

    public async Task<IReadOnlyList<PaymentDto>> ListPaymentsAsync(long? cashAccountId, string? status, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PaymentView);
        return await PaymentsAsync("""
             WHERE p.IsDeleted = 0 AND (@cashAccountId IS NULL OR p.CashAccountId = @cashAccountId) AND (@st IS NULL OR p.Status = @st)
               AND (@from IS NULL OR p.PaymentDate >= @from) AND (@to IS NULL OR p.PaymentDate <= @to)
             ORDER BY p.PaymentDate DESC, p.Id DESC OFFSET 0 ROWS FETCH NEXT 500 ROWS ONLY;
            """, new { cashAccountId, st = Input.OptionalOneOf(status, "status", ["PAID", "REVERSED"]), from, to });
    }

    private async Task<IReadOnlyList<PaymentDto>> PaymentsAsync(string where, object args)
    {
        var rows = (await QueryAsync<PaymentDto>("""
            SELECT p.Id, p.LegalEntityId, p.PaymentNo, p.RequestId, r.RequestNo, p.CashAccountId, a.AccountCode AS CashAccountCode, p.PayeeType, r.PayeeName, p.PaymentDate, p.Amount,
                   p.Method, p.PayeeBankAccountNo, p.BankReference, p.Note, p.ProjectId, p.CostCode, p.Status, p.CreatedBy, p.CreatedAt, p.ReversedBy, p.ReversedAt,
                   p.ReverseReason
            FROM fin.Payment p JOIN fin.PaymentRequest r ON r.Id = p.RequestId JOIN fin.CashAccount a ON a.Id = p.CashAccountId
            """ + where, args)).ToList();
        if (rows.Count == 0) return rows;
        var result = new Dictionary<long, PaymentDto>();
        foreach (var g in rows.GroupBy(x => x.LegalEntityId))
        {
            var states = await postings.StatesAsync(g.Key, g.Select(x => (SourceTypeOf(x.PayeeType), x.Method, x.Id)).ToList());
            foreach (var x in g)
            {
                var st = states.FirstOrDefault(s => s.SourceId == x.Id && s.SourceType == SourceTypeOf(x.PayeeType));
                result[x.Id] = x with { Posting = st is null ? null : new PostingInfo(st.SourceType, st.Variant, st.RuleConfigured, st.EntryNo, st.EntryStatus) };
            }
        }
        return rows.Select(x => result[x.Id]).ToList();
    }

    internal static string SourceTypeOf(string payeeType) => payeeType == "CUSTOMER" ? PostingSourceTypes.CustomerRefund : PostingSourceTypes.SupplierPayment;
}

/// <summary>Approval of a payment request (workflow PAYMENT_REQUEST): approved → APPROVED, never by its author; rejected / returned / withdrawn → DRAFT.</summary>
public sealed class PaymentRequestWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "PAYMENT_REQUEST";
    public const string Standard = "STANDARD";
    public static WorkflowDocumentType Registration => new(Type, "Duyệt đề nghị thanh toán", AccountingModule.Code, FinancePermissions.PaymentApprove, [Standard]);
    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập đề nghị thanh toán không tự duyệt.", p.CreatedBy);   // ADR-129
        await SetAsync(o, p, "APPROVED", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy)> LoadAsync(long id)
    {
        var p = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, Status, CreatedBy FROM fin.PaymentRequest WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (p == default) throw new NotFoundException("Đề nghị thanh toán", id);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị không ở trạng thái chờ duyệt.");
        return p;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy) p, string to, string action, bool approve,
        CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE fin.PaymentRequest SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, StatusReason = CASE WHEN @approve = 1 THEN NULL ELSE @Comment END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, o.Comment, p.Id });
        await audit.WriteAsync(action, PaymentService.RequestEntity, p.Id, before: new { p.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: p.LegalEntityId, ct: ct);
    }
}

/// <summary>Payments for automatic journal drafts (ADR-097): PAID payments on the payment date, variant = method (CASH / BANK_TRANSFER) so cash and
/// bank can have their own rule. A payment reversed after its draft was prepared is corrected by the accountant (cancel the draft / reverse the entry).</summary>
internal sealed class PaymentPostingSource(IDbSession db, string sourceType) : RepositoryBase(db), IPostingSource
{
    public string SourceType => sourceType;

    public async Task<IReadOnlyList<PostingCandidate>> ListAsync(long legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var payee = sourceType == PostingSourceTypes.CustomerRefund ? "CUSTOMER" : "SUPPLIER";
        return (await QueryAsync<(long Id, string PaymentNo, string Method, DateOnly PaymentDate, decimal Amount, long? ProjectId, string PayeeName, string RequestNo)>("""
            SELECT p.Id, p.PaymentNo, p.Method, p.PaymentDate, p.Amount, p.ProjectId, r.PayeeName, r.RequestNo
            FROM fin.Payment p JOIN fin.PaymentRequest r ON r.Id = p.RequestId
            WHERE p.LegalEntityId = @legalEntityId AND p.PayeeType = @payee AND p.Status = 'PAID' AND p.IsDeleted = 0 AND p.PaymentDate BETWEEN @from AND @to;
            """, new { legalEntityId, payee, from, to }))
            .Select(x => new PostingCandidate(sourceType, x.Id, x.PaymentNo, x.Method, x.PaymentDate, x.Amount, x.ProjectId,
                payee == "CUSTOMER" ? $"Hoàn tiền khách {x.PayeeName} theo {x.RequestNo}" : $"Trả {x.PayeeName} theo {x.RequestNo}"))
            .ToList();
    }
}
