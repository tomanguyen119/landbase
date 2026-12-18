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
            SELECT Id, SeqNo, InstallmentName AS Name, Component, TriggerType, DueDate, AmountDue, AmountPaid, AmountWaived, Status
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
}
