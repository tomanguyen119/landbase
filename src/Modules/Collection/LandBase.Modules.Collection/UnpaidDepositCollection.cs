using LandBase.Modules.Collection.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

/// <summary>
/// <see cref="IUnpaidDepositCollection"/> (LD-003): what M12 knows of the money of a transaction, and closing the deposit schedule of an unpaid
/// deposit offer the system expires. IDbSession only (Worker); RLS applies; no permission check (system job).
/// </summary>
internal sealed class UnpaidDepositCollection(IDbSession db, IDataContextAccessor ctx, IAuditLog audit) : RepositoryBase(db), IUnpaidDepositCollection
{
    public async Task<TransactionMoneyState> MoneyStateAsync(long transactionId, CancellationToken ct = default) =>
        await FirstAsync<TransactionMoneyState>("""
            SELECT (SELECT ISNULL(SUM(i.AmountPaid), 0) FROM col.Installment i WHERE i.TransactionId = @transactionId AND i.IsDeleted = 0) AS AmountPaid,
                   (SELECT ISNULL(SUM(r.Amount), 0) FROM pay.ReceiptVoucher r
                    WHERE r.TransactionId = @transactionId AND r.Status = 'CONFIRMED' AND r.IsDeleted = 0) AS ConfirmedReceipts,
                   (SELECT COUNT(*) FROM pay.ReceiptVoucher r
                    WHERE r.TransactionId = @transactionId AND r.Status = 'PENDING_CONFIRMATION' AND r.IsDeleted = 0) AS PendingReceipts;
            """, new { transactionId }) ?? new TransactionMoneyState(0, 0, 0);

    public async Task CloseUnpaidDepositScheduleAsync(long transactionId, string reason, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("A schedule is closed inside the caller's transaction.");
        var s = await FirstAsync<(long Id, long LegalEntityId, string Status, string ScheduleKind)>("""
            SELECT Id, LegalEntityId, Status, ScheduleKind FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK)
            WHERE TransactionId = @transactionId AND IsCurrent = 1 AND IsDeleted = 0;
            """, new { transactionId });
        if (s == default) return;
        if (s.ScheduleKind != "DEPOSIT") throw new BusinessRuleException("COL_SCHEDULE_NOT_DEPOSIT", "Giao dịch đã có lịch thanh toán theo hợp đồng.");
        if (!(await MoneyStateAsync(transactionId, ct)).Untouched)
            throw new BusinessRuleException("COL_SCHEDULE_HAS_MONEY", "Giao dịch đã có tiền thu hoặc phiếu thu chờ xác nhận – không tự đóng lịch cọc.");
        var why = reason.Length > 1000 ? reason[..1000] : reason;
        var userId = ctx.Current.UserId;
        await ExecAsync("""
            UPDATE col.Installment SET Status = 'CANCELLED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE ScheduleId = @Id AND Status IN ('NOT_DUE','DUE','OVERDUE');
            UPDATE col.PaymentSchedule SET Status = 'CLOSED', IsCurrent = 0, CloseReason = @why, ClosedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @userId
            WHERE Id = @Id;
            """, new { s.Id, why, userId });
        await audit.WriteAsync("CLOSE", PaymentScheduleService.Entity, s.Id, before: new { s.Status }, after: new { Status = "CLOSED", reason = why },
            legalEntityId: s.LegalEntityId, ct: ct);
    }
}
