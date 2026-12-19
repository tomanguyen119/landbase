using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Collection;

/// <param name="CashAccountId">ADR-097: the cash book / bank account of the legal entity the money went into (optional).</param>
public sealed record ReceiptRequest(long? TransactionId, long? PayerCustomerId, string? ReceiptChannel, DateOnly? ReceivedDate, decimal? Amount,
    string? BankReference, string? Description, long? CashAccountId = null);
public sealed record ReceiptActionRequest(string? Reason);
public sealed record ReceiptListQuery(long? TransactionId, string? Status, bool UnallocatedOnly = false, int Page = 1, int PageSize = 20);
public sealed record AllocationLineRequest(long? InstallmentId, decimal? Amount);
public sealed record AllocationRequest(IReadOnlyList<AllocationLineRequest>? Lines, string? Note);
public sealed record AllocationReverseRequest(string? Reason);

public sealed record ReceiptAllocationDto(long Id, long InstallmentId, string InstallmentName, short SeqNo, string Component, decimal Amount, DateTime AllocatedAt, string Method,
    long? ReversalOfId, bool Reversed, string? Note, long? CreatedBy);
public sealed record ReceiptDto(long Id, string ReceiptNo, long LegalEntityId, long? TransactionId, string? TransactionNo, long? ProjectId,
    long? PayerCustomerId, string? PayerName, string ReceiptChannel, DateOnly ReceivedDate, decimal Amount, decimal AllocatedAmount, decimal Unallocated,
    string CurrencyCode, string? BankReference, string? Description, string Status, long? CreatedBy, DateTime CreatedAt, long? ConfirmedBy,
    DateTime? ConfirmedAt, string? CancelReason)
{
    public IReadOnlyList<ReceiptAllocationDto> Allocations { get; init; } = [];
    /// <summary>Set on confirm: what happened to the deposit (paid in full, transaction moved, or why it stayed BOOKED).</summary>
    public IReadOnlyList<DepositCollectionResult> Deposits { get; init; } = [];
    /// <summary>Set on confirm when money stays unallocated: why (no allocation rule, nothing due…).</summary>
    public string? AllocationNote { get; init; }
}

/// <summary>
/// M12 receipts, slice 1 (03 §2.6.4, ADR-019): a person records money received for a transaction (bank transfer with its reference, cash,
/// POS) – PENDING_CONFIRMATION; another person confirms it against the statement / cash count (step-up, never the recorder nor the deal's
/// seller) – CONFIRMED, and in the same database transaction it is allocated to the open deposit installment of the transaction's current
/// schedule (col.usp_AllocateReceipt), the deposit amount is recomputed by M09 and a fully paid deposit moves the deal to DEPOSITED. On a contract
/// schedule (ADR-021) the approved COL_ALLOCATION_ORDER decides; without it the money waits. Unallocated money is allocated by hand by another
/// person, and an allocation line is reversed by a negative line. Nothing is posted to the ledger here (E5, BQ-101).
/// </summary>
public sealed class ReceiptService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, ISalesTransactionDirectory deals,
    ICustomerDirectory customers, IDepositCollection deposits, IBusinessRules rules, IOutbox outbox, IAuditLog audit, IClock clock,
    LandBase.Modules.Accounting.Contracts.ICashAccountDirectory? cashAccounts = null) : RepositoryBase(db)
{
    public const string Entity = "pay.ReceiptVoucher";
    /// <summary>Channels a person records by hand in this slice; virtual accounts, loan disbursement and offsets come with bank integration (E3).</summary>
    public static readonly string[] ManualChannels = ["BANK_TRANSFER", "CASH", "POS"];
    public static readonly string[] Statuses = ["PENDING_CONFIRMATION", "CONFIRMED", "CANCELLED"];

    public async Task<ReceiptDto> CreateAsync(ReceiptRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReceiptCreate);
        var txId = r.TransactionId ?? throw ValidationException.For("transactionId", "Bắt buộc.");
        var channel = Input.OneOf(r.ReceiptChannel, "receiptChannel", ManualChannels);
        var received = r.ReceivedDate ?? throw ValidationException.For("receivedDate", "Bắt buộc.");
        var amount = r.Amount ?? throw ValidationException.For("amount", "Bắt buộc.");
        if (amount <= 0 || decimal.Round(amount, 0) != amount) throw ValidationException.For("amount", "Số tiền (VND) phải là số nguyên lớn hơn 0.");
        if (received > clock.BusinessToday) throw ValidationException.For("receivedDate", "Ngày nhận tiền không được sau hôm nay.");
        var bankRef = Input.Optional(r.BankReference, "bankReference", 100);
        if (channel == "BANK_TRANSFER" && bankRef is null) throw ValidationException.For("bankReference", "Chuyển khoản phải có mã giao dịch ngân hàng.");
        var description = Input.Optional(r.Description, "description", 500);

        var t = await LoadDealAsync(txId, CollectionPermissions.ReceiptCreate, ct);
        if (!t.IsActive) throw new BusinessRuleException("PAY_TRANSACTION_CLOSED", "Giao dịch đã đóng – không ghi nhận tiền thu.");
        var payer = r.PayerCustomerId ?? t.PrimaryCustomerId;
        if (await customers.GetAsync(payer, t.LegalEntityId, ct) is null)
            throw ValidationException.For("payerCustomerId", "Không tìm thấy khách hàng nộp tiền trong pháp nhân của giao dịch.");
        if (r.CashAccountId is { } account && (cashAccounts is null || !await cashAccounts.IsActiveAsync(account, t.LegalEntityId, ct)))
            throw ValidationException.For("cashAccountId", "Quỹ / tài khoản ngân hàng không thuộc pháp nhân của giao dịch hoặc đã ngưng.");
        if (await ScalarAsync<int>("""
                SELECT COUNT(*) FROM col.PaymentSchedule WHERE TransactionId = @txId AND IsCurrent = 1 AND Status = 'ACTIVE' AND IsDeleted = 0;
                """, new { txId }) == 0)
            throw new BusinessRuleException("COL_NO_SCHEDULE", "Giao dịch chưa có lịch thanh toán (chưa đặt cọc) – chưa thu tiền được.");

        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                var no = $"PT{await ScalarAsync<long>("SELECT NEXT VALUE FOR pay.ReceiptNo;"):00000000}";
                var newId = await ScalarAsync<long>("""
                    INSERT INTO pay.ReceiptVoucher (TenantId, LegalEntityId, ReceiptNo, TransactionId, ProjectId, PayerCustomerId, ReceiptChannel, ReceivedDate,
                        Amount, AllocatedAmount, CurrencyCode, BankReference, Description, Status, CreatedBy, CashAccountId)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @no, @txId, @ProjectId, @payer, @channel, @received, @amount, 0, 'VND', @bankRef, @description,
                        'PENDING_CONFIRMATION', @UserId, @CashAccountId);
                    """, new { me.TenantId, t.LegalEntityId, no, txId, t.ProjectId, payer, channel, received, amount, bankRef, description, me.UserId,
                        r.CashAccountId });
                await audit.WriteAsync("CREATE", Entity, newId, after: new { no, txId, channel, received, amount, bankRef }, legalEntityId: t.LegalEntityId,
                    ct: ct);
                return newId;
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Mã giao dịch ngân hàng này đã được ghi nhận ở phiếu thu khác.", "PAY_RECEIPT_DUPLICATE");
        }
    }

    public async Task<ReceiptDto> ConfirmAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReceiptConfirm);
        var (results, note) = await Db.InTransactionAsync(async () =>
        {
            var v = await LockAsync(id, CollectionPermissions.ReceiptConfirm, ct);
            if (v.Status != "PENDING_CONFIRMATION") throw new BusinessRuleException("INVALID_TRANSITION", "Phiếu thu không ở trạng thái chờ xác nhận.");
            if (v.CreatedBy == me.UserId)
                throw new BusinessRuleException("PAY_SELF_CONFIRM", "Người lập phiếu thu không được tự xác nhận (cần người thứ hai).");
            var t = await deals.GetAsync(v.TransactionId, ct) ?? throw new NotFoundException("Giao dịch", v.TransactionId);
            if (t.SalesUserId == me.UserId)
                throw new BusinessRuleException("PAY_SELF_CONFIRM", "Nhân viên bán hàng của giao dịch không được xác nhận tiền thu của giao dịch đó.");
            if (!t.IsActive) throw new BusinessRuleException("PAY_TRANSACTION_CLOSED", "Giao dịch đã đóng – không xác nhận tiền thu.");

            var now = clock.UtcNow;
            if (await ExecAsync("""
                    UPDATE pay.ReceiptVoucher SET Status = 'CONFIRMED', ConfirmedBy = @UserId, ConfirmedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PENDING_CONFIRMATION';
                    """, new { id, me.UserId, now }) != 1)
                throw new ConcurrencyConflictException();

            // Deposit schedule: allocated only when exactly one deposit installment is open. Contract schedule: by the approved COL_ALLOCATION_ORDER
            // only – no order is assumed (BQ-63); otherwise the money waits for allocation by hand.
            var open = (await QueryAsync<(long Id, long SourceDepositId, decimal Outstanding)>("""
                SELECT i.Id, i.SourceDepositId, i.AmountDue - i.AmountPaid - i.AmountWaived AS Outstanding
                FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
                WHERE s.TransactionId = @TransactionId AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0 AND i.IsDeleted = 0
                  AND i.Component = 'DEPOSIT' AND i.Status NOT IN ('PAID','WAIVED','CANCELLED','SUPERSEDED');
                """, new { v.TransactionId })).ToList();
            var collected = new List<DepositCollectionResult>();
            decimal allocated = 0;
            string? why = null;
            if (open.Count == 1 && open[0].Outstanding > 0)
            {
                allocated = Math.Min(v.Amount, open[0].Outstanding);
                await ExecAsync("""
                    EXEC col.usp_AllocateReceipt @ReceiptId = @id, @InstallmentId = @InstallmentId, @Amount = @allocated, @UserId = @UserId, @At = @now,
                        @Today = @today, @Method = N'DEPOSIT_SINGLE';
                    """, new { id, InstallmentId = open[0].Id, allocated, me.UserId, now, today = clock.BusinessToday.ToDateTime(TimeOnly.MinValue) });
                collected.Add(await deposits.ApplyCollectedAsync(open[0].SourceDepositId, ct));
            }
            else if (open.Count == 0 && await CurrentKindAsync(v.TransactionId) == "CONTRACT")
                (allocated, why) = await AllocateByRuleAsync(v, now, ct);
            else if (open.Count > 1)
                why = "Giao dịch có nhiều đợt cọc còn mở – phân bổ tay.";
            await outbox.EnqueueAsync(new ReceiptConfirmed(me.TenantId, v.LegalEntityId, id, v.ReceiptNo, v.TransactionId, v.Amount, allocated, v.ReceivedDate,
                now), ct);
            await audit.WriteAsync("CONFIRM", Entity, id, before: new { v.Status }, after: new { Status = "CONFIRMED", allocated, unallocated = v.Amount - allocated,
                note = why }, legalEntityId: v.LegalEntityId, ct: ct);
            return (collected, why);
        }, ct: ct);
        return await GetAsync(id, ct) with { Deposits = results, AllocationNote = note };
    }

    /// <summary>
    /// Contract schedule: the approved COL_ALLOCATION_ORDER effective today for the deal's legal entity / project plans the allocation; the rule
    /// version is recorded on each line and as an evaluation. No rule ⇒ nothing is allocated (BQ-63) – the confirmation itself still stands.
    /// </summary>
    private async Task<(decimal Allocated, string? Why)> AllocateByRuleAsync(LockedReceipt v, DateTime now, CancellationToken ct)
    {
        var today = clock.BusinessToday;
        var rule = await rules.ResolveAsync(CollectionRules.AllocationOrder, new RuleScope(v.LegalEntityId, v.ProjectId), today, ct);
        if (rule is null) return (0, "Chưa có quy tắc thứ tự phân bổ (COL_ALLOCATION_ORDER) được duyệt – tiền chờ phân bổ tay.");
        AllocationOrder order;
        try { order = AllocationOrder.Parse(rule.ValueJson); }
        catch (BusinessRuleException e) { return (0, e.Message + " Tiền chờ phân bổ tay."); }
        var open = await OpenInstallmentsAsync(v.TransactionId);
        var plan = AllocationPlanner.Plan(v.Amount, open, order, today);
        foreach (var (installmentId, amount) in plan)
            await ExecAsync("""
                EXEC col.usp_AllocateReceipt @ReceiptId = @Id, @InstallmentId = @installmentId, @Amount = @amount, @UserId = @UserId, @At = @now,
                    @Today = @day, @Method = N'RULE', @RuleVersionId = @VersionId;
                """, new { v.Id, installmentId, amount, me.UserId, now, day = today.ToDateTime(TimeOnly.MinValue), rule.VersionId });
        var total = plan.Sum(x => x.Amount);
        await rules.RecordEvaluationAsync(rule, Entity, v.Id, JsonSerializer.Serialize(new { v.Amount, today, open = open.Count }),
            JsonSerializer.Serialize(new { lines = plan.Select(x => new { x.InstallmentId, x.Amount }), unallocated = v.Amount - total }), ct);
        return (total, total < v.Amount ? "Phần còn lại không có đợt đến hạn phù hợp quy tắc – nằm trên phiếu chờ phân bổ." : null);
    }

    /// <summary>
    /// Allocation by hand of a confirmed receipt's unallocated money (03 §2.6.4, ADR-021): lines to open installments of the deal's current schedule,
    /// in one database transaction; never by the deal's seller. Money on a deposit installment updates the deposit (M09).
    /// </summary>
    public async Task<ReceiptDto> AllocateAsync(long id, AllocationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReceiptAllocate);
        var lines = (r.Lines ?? []).ToList();
        if (lines.Count == 0 || lines.Count > 50) throw ValidationException.For("lines", "Từ 1 đến 50 dòng phân bổ.");
        var parsed = lines.Select((l, i) =>
        {
            var inst = l.InstallmentId ?? throw ValidationException.For($"lines[{i}].installmentId", "Bắt buộc.");
            var amount = l.Amount ?? throw ValidationException.For($"lines[{i}].amount", "Bắt buộc.");
            if (amount <= 0 || decimal.Round(amount, 0) != amount)
                throw ValidationException.For($"lines[{i}].amount", "Số tiền (VND) phải là số nguyên lớn hơn 0.");
            return (inst, amount);
        }).ToList();
        if (parsed.Select(x => x.inst).Distinct().Count() != parsed.Count) throw ValidationException.For("lines", "Mỗi đợt chỉ một dòng.");
        var note = Input.Optional(r.Note, "note", 1000);
        var collected = await Db.InTransactionAsync(async () =>
        {
            var v = await LockAsync(id, CollectionPermissions.ReceiptAllocate, ct);
            if (v.Status != "CONFIRMED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ phân bổ phiếu thu đã xác nhận.");
            var t = await deals.GetAsync(v.TransactionId, ct) ?? throw new NotFoundException("Giao dịch", v.TransactionId);
            if (t.SalesUserId == me.UserId)
                throw new BusinessRuleException("SOD_VIOLATION", "Nhân viên bán hàng của giao dịch không phân bổ tiền thu của giao dịch đó.");
            if (!t.IsActive) throw new BusinessRuleException("PAY_TRANSACTION_CLOSED", "Giao dịch đã đóng – không phân bổ tiền thu.");
            var unallocated = v.Amount - v.AllocatedAmount;
            var total = parsed.Sum(x => x.amount);
            if (total > unallocated)
                throw new BusinessRuleException("COL_ALLOCATION_EXCEEDS", $"Tổng phân bổ vượt số còn chưa phân bổ của phiếu ({unallocated:N0}).");
            var open = (await OpenInstallmentsAsync(v.TransactionId, withDeposits: true)).ToDictionary(x => x.Id);
            foreach (var (inst, amount) in parsed)
            {
                if (!open.TryGetValue(inst, out var o))
                    throw new BusinessRuleException("COL_ALLOCATION_INVALID", $"Đợt #{inst} không phải đợt còn mở của lịch hiện hành của giao dịch.");
                if (amount > o.Outstanding)
                    throw new BusinessRuleException("COL_ALLOCATION_EXCEEDS", $"Đợt {o.SeqNo} chỉ còn phải thu {o.Outstanding:N0}.");
            }
            var now = clock.UtcNow;
            foreach (var (inst, amount) in parsed)
                await ExecAsync("""
                    EXEC col.usp_AllocateReceipt @ReceiptId = @id, @InstallmentId = @inst, @Amount = @amount, @UserId = @UserId, @At = @now,
                        @Today = @today, @Method = N'MANUAL', @Note = @note;
                    """, new { id, inst, amount, me.UserId, now, today = clock.BusinessToday.ToDateTime(TimeOnly.MinValue), note });
            var depositIds = await QueryAsync<long>("""
                SELECT DISTINCT SourceDepositId FROM col.Installment WHERE Id IN @ids AND Component = 'DEPOSIT' AND SourceDepositId IS NOT NULL;
                """, new { ids = parsed.Select(x => x.inst).ToArray() });
            var results = new List<DepositCollectionResult>();
            foreach (var d in depositIds) results.Add(await deposits.ApplyCollectedAsync(d, ct));
            await outbox.EnqueueAsync(new ReceiptAllocated(me.TenantId, v.LegalEntityId, id, v.TransactionId, total, parsed.Count, now), ct);
            await audit.WriteAsync("ALLOCATE", Entity, id, before: new { allocated = v.AllocatedAmount },
                after: new { allocated = v.AllocatedAmount + total, lines = parsed.Select(x => new { installmentId = x.inst, x.amount }), note },
                legalEntityId: v.LegalEntityId, ct: ct);
            return results;
        }, ct: ct);
        return await GetAsync(id, ct) with { Deposits = collected };
    }

    /// <summary>
    /// Reverses one allocation line (03 §2.6.4 #7, ADR-021): a negative line with the reason; the money is unallocated on the receipt again and the
    /// installment reopens. Step-up, a person; never the one who allocated, never the deal's seller; never a deposit installment (BQ-102).
    /// </summary>
    public async Task<ReceiptDto> ReverseAllocationAsync(long allocationId, AllocationReverseRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.AllocationReverse);
        var reason = Input.Reason(r.Reason);
        var receiptId = await Db.InTransactionAsync(async () =>
        {
            var a = await FirstAsync<(long Id, long ReceiptVoucherId, long InstallmentId, decimal Amount, long? ReversalOfId, long? CreatedBy, string Component)>("""
                SELECT a.Id, a.ReceiptVoucherId, a.InstallmentId, a.Amount, a.ReversalOfId, a.CreatedBy, i.Component
                FROM col.InstallmentAllocation a WITH (UPDLOCK, ROWLOCK) JOIN col.Installment i ON i.Id = a.InstallmentId
                WHERE a.Id = @allocationId AND a.IsDeleted = 0;
                """, new { allocationId });
            if (a == default) throw new NotFoundException("Dòng phân bổ", allocationId);
            var v = await LockAsync(a.ReceiptVoucherId, CollectionPermissions.AllocationReverse, ct);
            if (a.ReversalOfId is not null || a.Amount <= 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Dòng này là dòng đảo – không đảo lại.");
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM col.InstallmentAllocation WHERE ReversalOfId = @allocationId;", new { allocationId }) > 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Dòng phân bổ đã được đảo.");
            if (a.Component == "DEPOSIT")
                throw new BusinessRuleException("COL_REVERSAL_DEPOSIT", "Không đảo phân bổ vào đợt cọc – cọc đã quyết định trạng thái giao dịch (BQ-102).");
            if (a.CreatedBy == me.UserId)
                throw new BusinessRuleException("SOD_VIOLATION", "Người đã phân bổ (hoặc xác nhận phiếu) không tự đảo phân bổ đó.");
            var t = await deals.GetAsync(v.TransactionId, ct) ?? throw new NotFoundException("Giao dịch", v.TransactionId);
            if (t.SalesUserId == me.UserId)
                throw new BusinessRuleException("SOD_VIOLATION", "Nhân viên bán hàng của giao dịch không đảo phân bổ của giao dịch đó.");
            var now = clock.UtcNow;
            var reversalId = await ScalarAsync<long>("""
                EXEC col.usp_ReverseAllocation @AllocationId = @allocationId, @UserId = @UserId, @At = @now, @Today = @today, @Reason = @reason;
                """, new { allocationId, me.UserId, now, today = clock.BusinessToday.ToDateTime(TimeOnly.MinValue), reason });
            await outbox.EnqueueAsync(new AllocationReversed(me.TenantId, v.LegalEntityId, allocationId, reversalId, v.Id, a.InstallmentId, v.TransactionId,
                a.Amount, now), ct);
            await audit.WriteAsync("REVERSE_ALLOCATION", Entity, v.Id, before: new { allocationId, a.Amount, a.InstallmentId },
                after: new { reversalId, reason }, legalEntityId: v.LegalEntityId, ct: ct);
            return v.Id;
        }, ct: ct);
        return await GetAsync(receiptId, ct);
    }

    private Task<string?> CurrentKindAsync(long transactionId) => ScalarAsync<string?>("""
        SELECT ScheduleKind FROM col.PaymentSchedule WHERE TransactionId = @transactionId AND IsCurrent = 1 AND Status = 'ACTIVE' AND IsDeleted = 0;
        """, new { transactionId });

    /// <summary>Open installments of the deal's current, active schedule (deposit installments only when asked).</summary>
    private async Task<List<OpenInstallment>> OpenInstallmentsAsync(long transactionId, bool withDeposits = false) =>
        (await QueryAsync<OpenInstallment>("""
            SELECT i.Id, i.SeqNo, i.Component, i.DueDate, i.Status, i.AmountDue - i.AmountPaid - i.AmountWaived AS Outstanding
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE s.TransactionId = @transactionId AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0 AND i.IsDeleted = 0
              AND i.Status NOT IN ('PAID','WAIVED','CANCELLED','SUPERSEDED') AND (@withDeposits = 1 OR i.Component <> 'DEPOSIT');
            """, new { transactionId, withDeposits })).ToList();

    public async Task<ReceiptDto> CancelAsync(long id, ReceiptActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReceiptCreate);
        var reason = Input.Reason(r.Reason);
        await Db.InTransactionAsync(async () =>
        {
            var v = await LockAsync(id, CollectionPermissions.ReceiptCreate, ct);
            if (v.Status != "PENDING_CONFIRMATION") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy phiếu thu đang chờ xác nhận.");
            await ExecAsync("""
                UPDATE pay.ReceiptVoucher SET Status = 'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'PENDING_CONFIRMATION';
                """, new { id, reason, me.UserId });
            await audit.WriteAsync("CANCEL", Entity, id, before: new { v.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: v.LegalEntityId,
                ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ReceiptDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReceiptView);
        var scope = await access.ForPermissionAsync(CollectionPermissions.ReceiptView, ct);
        var row = await FirstAsync<ReceiptDto>($"{Select} WHERE r.Id = @id AND r.IsDeleted = 0;", new { id });
        if (row is null || row.ProjectId is not { } p || !scope.Allows(p)) throw new NotFoundException("Phiếu thu", id);
        var allocations = (await QueryAsync<ReceiptAllocationDto>("""
            SELECT a.Id, a.InstallmentId, i.InstallmentName, i.SeqNo, i.Component, a.Amount, a.AllocatedAt, a.Method, a.ReversalOfId,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM col.InstallmentAllocation r WHERE r.ReversalOfId = a.Id) THEN 1 ELSE 0 END AS bit) AS Reversed,
                   a.Note, a.CreatedBy
            FROM col.InstallmentAllocation a JOIN col.Installment i ON i.Id = a.InstallmentId
            WHERE a.ReceiptVoucherId = @id ORDER BY a.Id;
            """, new { id })).ToList();
        return (await DecorateAsync([row], ct))[0] with { Allocations = allocations };
    }

    public async Task<PagedResult<ReceiptDto>> ListAsync(ReceiptListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReceiptView);
        var scope = await access.ForPermissionAsync(CollectionPermissions.ReceiptView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.TransactionId, status = Input.OptionalOneOf(q.Status, "status", Statuses), q.UnallocatedOnly, all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE r.IsDeleted = 0 AND (@all = 1 OR r.ProjectId IN @projectIds) AND (@TransactionId IS NULL OR r.TransactionId = @TransactionId)
              AND (@status IS NULL OR r.Status = @status)
              AND (@UnallocatedOnly = 0 OR (r.Status = 'CONFIRMED' AND r.AllocatedAmount < r.Amount))
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM pay.ReceiptVoucher r {where};", p);
        var items = (await QueryAsync<ReceiptDto>($"{Select} {where} ORDER BY r.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        return new PagedResult<ReceiptDto>(await DecorateAsync(items, ct), page, size, total);
    }

    private async Task<List<ReceiptDto>> DecorateAsync(List<ReceiptDto> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return rows;
        var numbers = await deals.NumbersAsync(rows.Where(x => x.TransactionId is not null).Select(x => x.TransactionId!.Value).ToList(), ct);
        var names = await customers.NamesAsync(rows.Where(x => x.PayerCustomerId is not null).Select(x => x.PayerCustomerId!.Value).Distinct().ToList(), ct);
        return rows.Select(x => x with
        {
            TransactionNo = x.TransactionId is { } t && numbers.TryGetValue(t, out var no) ? no : null,
            PayerName = x.PayerCustomerId is { } c && names.TryGetValue(c, out var n) ? n : null,
        }).ToList();
    }

    private async Task<SalesTransactionInfo> LoadDealAsync(long txId, string permission, CancellationToken ct)
    {
        var t = await deals.GetAsync(txId, ct);
        var scope = await access.ForPermissionAsync(permission, ct);
        if (t is null || !scope.Allows(t.ProjectId)) throw new NotFoundException("Giao dịch", txId);
        return t;
    }

    private async Task<LockedReceipt> LockAsync(long id, string permission, CancellationToken ct)
    {
        var v = await FirstAsync<LockedReceipt>("""
            SELECT Id, ReceiptNo, LegalEntityId, TransactionId, ProjectId, Amount, AllocatedAmount, ReceivedDate, Status, CreatedBy
            FROM pay.ReceiptVoucher WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        var scope = await access.ForPermissionAsync(permission, ct);
        if (v is null || !scope.Allows(v.ProjectId)) throw new NotFoundException("Phiếu thu", id);
        return v;
    }

    private sealed record LockedReceipt(long Id, string ReceiptNo, long LegalEntityId, long TransactionId, long ProjectId, decimal Amount, decimal AllocatedAmount,
        DateOnly ReceivedDate,
        string Status, long? CreatedBy);

    private const string Select = """
        SELECT r.Id, r.ReceiptNo, r.LegalEntityId, r.TransactionId, CAST(NULL AS nvarchar(30)) AS TransactionNo, r.ProjectId, r.PayerCustomerId,
               CAST(NULL AS nvarchar(200)) AS PayerName, r.ReceiptChannel, r.ReceivedDate, r.Amount, r.AllocatedAmount, r.Amount - r.AllocatedAmount AS Unallocated,
               r.CurrencyCode, r.BankReference, r.Description, r.Status, r.CreatedBy, r.CreatedAt, r.ConfirmedBy, r.ConfirmedAt, r.CancelReason
        FROM pay.ReceiptVoucher r
        """;
}
