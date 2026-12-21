using LandBase.Modules.Collection.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Collection;

/// <summary>Read side of M12 for M21 (ADR-022). Row-level security still applies; the caller checks its own permission.</summary>
public sealed class CollectionQuery(IDbSession db) : RepositoryBase(db), ICollectionQuery
{
    public async Task<CollectionScheduleInfo?> CurrentScheduleAsync(long transactionId, CancellationToken ct = default)
    {
        var s = await FirstAsync<(long Id, string ScheduleNo, string ScheduleKind, string Status)>("""
            SELECT Id, ScheduleNo, ScheduleKind, Status FROM col.PaymentSchedule
            WHERE TransactionId = @transactionId AND IsCurrent = 1 AND IsDeleted = 0;
            """, new { transactionId });
        if (s == default) return null;
        var lines = (await QueryAsync<CollectionInstallmentInfo>("""
            SELECT Id, SeqNo, InstallmentName AS Name, Component, TriggerType, DueDate, AmountDue, AmountPaid, AmountWaived, Status, DueTermText
            FROM col.Installment WHERE ScheduleId = @Id AND IsDeleted = 0 ORDER BY SeqNo;
            """, new { s.Id })).ToList();
        return new CollectionScheduleInfo(s.Id, s.ScheduleNo, s.ScheduleKind, s.Status, lines);
    }

    public async Task<IReadOnlyList<CollectedMoney>> PrincipalCollectionsAsync(IReadOnlyCollection<long> transactionIds, CancellationToken ct = default)
    {
        if (transactionIds.Count == 0) return [];
        return (await QueryAsync<CollectedMoney>("""
            SELECT a.TransactionId, a.AllocatedAt AS At, a.Amount
            FROM col.InstallmentAllocation a JOIN col.Installment i ON i.Id = a.InstallmentId
            WHERE a.TransactionId IN @ids AND a.IsDeleted = 0 AND i.Component IN ('DEPOSIT', 'PRINCIPAL')
            ORDER BY a.AllocatedAt, a.Id;
            """, new { ids = transactionIds.Distinct().ToArray() })).ToList();
    }

    public async Task<IReadOnlyList<ScheduleMoney>> CurrentScheduleMoneyAsync(IReadOnlyCollection<long> transactionIds, CancellationToken ct = default)
    {
        if (transactionIds.Count == 0) return [];
        var result = new List<ScheduleMoney>();
        // batches of 1,000 ids keep one statement well under the SQL Server parameter limit
        foreach (var chunk in transactionIds.Distinct().Chunk(1000))
        {
            result.AddRange(await QueryAsync<ScheduleMoney>("""
                SELECT s.TransactionId,
                       COUNT(CASE WHEN i.Status NOT IN ('CANCELLED', 'SUPERSEDED') THEN 1 END) AS Installments,
                       ISNULL(SUM(CASE WHEN i.Status NOT IN ('CANCELLED', 'SUPERSEDED') THEN i.AmountDue END), 0) AS Due,
                       ISNULL(SUM(i.AmountPaid), 0) AS Paid,
                       ISNULL(SUM(i.AmountWaived), 0) AS Waived,
                       ISNULL(SUM(CASE WHEN i.Status IN ('CANCELLED', 'WAIVED', 'SUPERSEDED') THEN 0
                                       WHEN i.AmountDue - i.AmountPaid - i.AmountWaived > 0 THEN i.AmountDue - i.AmountPaid - i.AmountWaived
                                       ELSE 0 END), 0) AS Outstanding
                FROM col.PaymentSchedule s JOIN col.Installment i ON i.ScheduleId = s.Id AND i.IsDeleted = 0
                WHERE s.TransactionId IN @ids AND s.IsCurrent = 1 AND s.IsDeleted = 0
                GROUP BY s.TransactionId;
                """, new { ids = chunk }));
        }
        return result;
    }
}

/// <summary>Late-penalty policy versions for other modules (ADR-089: the policy a payment method references). RLS applies.</summary>
public sealed class PenaltyPolicyDirectory(IDbSession db) : RepositoryBase(db), IPenaltyPolicyDirectory
{
    public Task<PenaltyPolicyInfo?> GetAsync(long policyId, CancellationToken ct = default) =>
        FirstAsync<PenaltyPolicyInfo>("""
            SELECT Id, LegalEntityId, ProjectId, PolicyName, VersionNo, Status, RateType, RatePct, FixedAmountPerDay, GraceDays, GraceSource, StartRule,
                   CapBasis, CapPct, EffectiveFrom, EffectiveTo, ContractPenaltyPct
            FROM col.PenaltyPolicy WHERE Id = @policyId AND IsDeleted = 0;
            """, new { policyId });
}

/// <summary>
/// Project-level receivables and customer money for the project finance position (A06 audit, ADR-117). Row-level security applies; the caller checks
/// its own permission and project scope. Definitions are those of the dashboard (07): a superseded installment counts only for the money it carries
/// (its unpaid part is owed through the amendment, ADR-090); offsets move no cash and are not counted as money received.
/// </summary>
public sealed class CollectionPosition(IDbSession db) : RepositoryBase(db), ICollectionPosition
{
    public async Task<ReceivablePosition> ReceivablesAsync(long projectId, DateOnly today, CancellationToken ct = default) =>
        await FirstAsync<ReceivablePosition>("""
            SELECT COUNT(DISTINCT s.Id) AS Schedules,
                   ISNULL(SUM(CASE WHEN i.Status = 'SUPERSEDED' THEN i.AmountPaid + i.AmountWaived ELSE i.AmountDue END), 0) AS Scheduled,
                   ISNULL(SUM(i.AmountPaid), 0) AS Collected,
                   ISNULL(SUM(i.AmountWaived), 0) AS Waived,
                   ISNULL(SUM(o.Amount), 0) AS Outstanding,
                   ISNULL(SUM(CASE WHEN i.DueDate > @today THEN o.Amount ELSE 0 END), 0) AS NotDue,
                   ISNULL(SUM(CASE WHEN i.DueDate IS NULL THEN o.Amount ELSE 0 END), 0) AS NoDueDate,
                   ISNULL(SUM(CASE WHEN i.DueDate <= @today AND DATEADD(DAY, i.GraceDays, i.DueDate) >= @today THEN o.Amount ELSE 0 END), 0) AS DueInGrace,
                   ISNULL(SUM(CASE WHEN DATEADD(DAY, i.GraceDays, i.DueDate) < @today THEN o.Amount ELSE 0 END), 0) AS Overdue,
                   ISNULL(SUM(CASE WHEN i.Component = 'MAINTENANCE_FEE' THEN o.Amount ELSE 0 END), 0) AS MaintenanceFeeOutstanding
            FROM col.Installment i
            JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0
            CROSS APPLY (SELECT CASE WHEN i.Status IN ('SUPERSEDED', 'WAIVED', 'CANCELLED', 'PAID') THEN CAST(0 AS decimal(19,4))
                                     ELSE i.AmountDue - i.AmountPaid - i.AmountWaived END AS Amount) o
            WHERE s.ProjectId = @projectId AND i.IsDeleted = 0 AND i.Status <> 'CANCELLED';
            """, new { projectId, today }) ?? new ReceivablePosition(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public async Task<CashInPosition> CashInAsync(long projectId, DateOnly asOf, CancellationToken ct = default) =>
        await FirstAsync<CashInPosition>("""
            SELECT ISNULL(SUM(CASE WHEN r.Status = 'CONFIRMED' THEN 1 ELSE 0 END), 0) AS ConfirmedReceipts,
                   ISNULL(SUM(CASE WHEN r.Status = 'CONFIRMED' THEN r.Amount ELSE 0 END), 0) AS Confirmed,
                   ISNULL(SUM(CASE WHEN r.Status = 'CONFIRMED' THEN r.AllocatedAmount ELSE 0 END), 0) AS Allocated,
                   ISNULL(SUM(CASE WHEN r.Status = 'CONFIRMED' THEN r.Amount - r.AllocatedAmount ELSE 0 END), 0) AS Unallocated,
                   ISNULL(SUM(CASE WHEN r.Status = 'CONFIRMED' THEN d.Amount ELSE 0 END), 0) AS DepositAllocated,
                   ISNULL(SUM(CASE WHEN r.Status = 'PENDING_CONFIRMATION' THEN 1 ELSE 0 END), 0) AS PendingReceipts,
                   ISNULL(SUM(CASE WHEN r.Status = 'PENDING_CONFIRMATION' THEN r.Amount ELSE 0 END), 0) AS Pending
            FROM pay.ReceiptVoucher r
            OUTER APPLY (SELECT ISNULL(SUM(a.Amount), 0) AS Amount FROM col.InstallmentAllocation a JOIN col.Installment i ON i.Id = a.InstallmentId
                         WHERE a.ReceiptVoucherId = r.Id AND a.IsDeleted = 0 AND i.Component = 'DEPOSIT') d
            WHERE r.ProjectId = @projectId AND r.IsDeleted = 0 AND r.ReceiptChannel <> 'OFFSET' AND r.ReceivedDate <= @asOf
              AND r.Status IN ('CONFIRMED', 'PENDING_CONFIRMATION');
            """, new { projectId, asOf }) ?? new CashInPosition(0, 0, 0, 0, 0, 0, 0);
}
