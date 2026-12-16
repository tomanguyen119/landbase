using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Collection;

public sealed record ReceiptRequest(long? TransactionId, long? PayerCustomerId, string? ReceiptChannel, DateOnly? ReceivedDate, decimal? Amount,
    string? BankReference, string? Description);
public sealed record ReceiptActionRequest(string? Reason);
public sealed record ReceiptListQuery(long? TransactionId, string? Status, int Page = 1, int PageSize = 20);

public sealed record ReceiptAllocationDto(long Id, long InstallmentId, string InstallmentName, decimal Amount, DateTime AllocatedAt);
public sealed record ReceiptDto(long Id, string ReceiptNo, long LegalEntityId, long? TransactionId, string? TransactionNo, long? ProjectId,
    long? PayerCustomerId, string? PayerName, string ReceiptChannel, DateOnly ReceivedDate, decimal Amount, decimal AllocatedAmount, decimal Unallocated,
    string CurrencyCode, string? BankReference, string? Description, string Status, long? CreatedBy, DateTime CreatedAt, long? ConfirmedBy,
    DateTime? ConfirmedAt, string? CancelReason)
{
    public IReadOnlyList<ReceiptAllocationDto> Allocations { get; init; } = [];
    /// <summary>Set on confirm: what happened to the deposit (paid in full, transaction moved, or why it stayed BOOKED).</summary>
    public IReadOnlyList<DepositCollectionResult> Deposits { get; init; } = [];
}

/// <summary>
/// M12 receipts, slice 1 (03 §2.6.4, ADR-019): a person records money received for a transaction (bank transfer with its reference, cash,
/// POS) – PENDING_CONFIRMATION; another person confirms it against the statement / cash count (step-up, never the recorder nor the deal's
/// seller) – CONFIRMED, and in the same database transaction it is allocated to the open deposit installment of the transaction's current
/// schedule (col.usp_AllocateReceipt), the deposit amount is recomputed by M09 and a fully paid deposit moves the deal to DEPOSITED. Money
/// beyond the installment stays unallocated on the receipt (BQ-103). Nothing is posted to the ledger here (E5, BQ-101).
/// </summary>
public sealed class ReceiptService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, ISalesTransactionDirectory deals,
    ICustomerDirectory customers, IDepositCollection deposits, IOutbox outbox, IAuditLog audit, IClock clock) : RepositoryBase(db)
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
                        Amount, AllocatedAmount, CurrencyCode, BankReference, Description, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @no, @txId, @ProjectId, @payer, @channel, @received, @amount, 0, 'VND', @bankRef, @description,
                        'PENDING_CONFIRMATION', @UserId);
                    """, new { me.TenantId, t.LegalEntityId, no, txId, t.ProjectId, payer, channel, received, amount, bankRef, description, me.UserId });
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
        var results = await Db.InTransactionAsync(async () =>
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

            // Slice 1 allocates to deposit installments only, and only when exactly one is open – no allocation order is assumed (BQ-63).
            var open = (await QueryAsync<(long Id, long SourceDepositId, decimal Outstanding)>("""
                SELECT i.Id, i.SourceDepositId, i.AmountDue - i.AmountPaid - i.AmountWaived AS Outstanding
                FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
                WHERE s.TransactionId = @TransactionId AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0 AND i.IsDeleted = 0
                  AND i.Component = 'DEPOSIT' AND i.Status NOT IN ('PAID','WAIVED','CANCELLED');
                """, new { v.TransactionId })).ToList();
            var collected = new List<DepositCollectionResult>();
            decimal allocated = 0;
            if (open.Count == 1 && open[0].Outstanding > 0)
            {
                allocated = Math.Min(v.Amount, open[0].Outstanding);
                await ExecAsync("""
                    EXEC col.usp_AllocateReceipt @ReceiptId = @id, @InstallmentId = @InstallmentId, @Amount = @allocated, @UserId = @UserId, @At = @now,
                        @Today = @today;
                    """, new { id, InstallmentId = open[0].Id, allocated, me.UserId, now, today = clock.BusinessToday.ToDateTime(TimeOnly.MinValue) });
                collected.Add(await deposits.ApplyCollectedAsync(open[0].SourceDepositId, ct));
            }
            await outbox.EnqueueAsync(new ReceiptConfirmed(me.TenantId, v.LegalEntityId, id, v.ReceiptNo, v.TransactionId, v.Amount, allocated, v.ReceivedDate,
                now), ct);
            await audit.WriteAsync("CONFIRM", Entity, id, before: new { v.Status }, after: new { Status = "CONFIRMED", allocated, unallocated = v.Amount - allocated },
                legalEntityId: v.LegalEntityId, ct: ct);
            return collected;
        }, ct: ct);
        return await GetAsync(id, ct) with { Deposits = results };
    }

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
            SELECT a.Id, a.InstallmentId, i.InstallmentName, a.Amount, a.AllocatedAt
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
            q.TransactionId, status = Input.OptionalOneOf(q.Status, "status", Statuses), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE r.IsDeleted = 0 AND (@all = 1 OR r.ProjectId IN @projectIds) AND (@TransactionId IS NULL OR r.TransactionId = @TransactionId)
              AND (@status IS NULL OR r.Status = @status)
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
            SELECT Id, ReceiptNo, LegalEntityId, TransactionId, ProjectId, Amount, ReceivedDate, Status, CreatedBy
            FROM pay.ReceiptVoucher WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        var scope = await access.ForPermissionAsync(permission, ct);
        if (v is null || !scope.Allows(v.ProjectId)) throw new NotFoundException("Phiếu thu", id);
        return v;
    }

    private sealed record LockedReceipt(long Id, string ReceiptNo, long LegalEntityId, long TransactionId, long ProjectId, decimal Amount, DateOnly ReceivedDate,
        string Status, long? CreatedBy);

    private const string Select = """
        SELECT r.Id, r.ReceiptNo, r.LegalEntityId, r.TransactionId, CAST(NULL AS nvarchar(30)) AS TransactionNo, r.ProjectId, r.PayerCustomerId,
               CAST(NULL AS nvarchar(200)) AS PayerName, r.ReceiptChannel, r.ReceivedDate, r.Amount, r.AllocatedAmount, r.Amount - r.AllocatedAmount AS Unallocated,
               r.CurrencyCode, r.BankReference, r.Description, r.Status, r.CreatedBy, r.CreatedAt, r.ConfirmedBy, r.ConfirmedAt, r.CancelReason
        FROM pay.ReceiptVoucher r
        """;
}
