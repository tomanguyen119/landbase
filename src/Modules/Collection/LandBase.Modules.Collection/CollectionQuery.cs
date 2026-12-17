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
}
