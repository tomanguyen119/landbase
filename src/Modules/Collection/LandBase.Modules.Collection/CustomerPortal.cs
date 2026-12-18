using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Collection;

public sealed record PortalInstallmentDto(long Id, long TransactionId, string? TransactionNo, string ScheduleKind, short SeqNo, string InstallmentName,
    string Component, DateOnly? DueDate, decimal AmountDue, decimal AmountPaid, decimal AmountWaived, decimal Outstanding, string Status,
    string? DueTermText = null);
/// <summary>The payment method of a signed contract and the late-penalty terms copied from it at signing (ADR-089) – read-only for the customer.
/// Penalty null: the method references no policy.</summary>
public sealed record PortalPaymentTermsDto(long TransactionId, string? TransactionNo, string? PaymentMethodName, PenaltyPolicyInfo? Penalty);
/// <summary>An issued (or waived after issue) late-payment penalty notice of the customer's deal (ADR-082). Drafts and unissued notices are never shown.</summary>
public sealed record PortalPenaltyNoticeDto(long Id, string NoticeNo, long TransactionId, string? TransactionNo, DateOnly PeriodTo, decimal TotalAmount,
    string Status, DateTime? IssuedAt, decimal WaivedAmount = 0m);
public sealed record PortalReceiptDto(long Id, string ReceiptNo, long? TransactionId, string? TransactionNo, string ReceiptChannel, DateOnly ReceivedDate,
    decimal Amount);

/// <summary>
/// Customer portal (ADR-043): the payment schedule (current schedules only) and the confirmed receipts of the signed-in customer's deals.
/// Pending or cancelled receipts are not shown: only money the developer has confirmed counts for the customer.
/// </summary>
public sealed class CustomerPortalCollection(IDbSession db, ICurrentUser me, ISalesTransactionDirectory deals) : RepositoryBase(db)
{
    public async Task<IReadOnlyList<PortalInstallmentDto>> InstallmentsAsync(CancellationToken ct = default)
    {
        var ids = await deals.CustomerTransactionIdsAsync(PortalAccess.Customer(me), ct);
        if (ids.Count == 0) return [];
        var rows = (await QueryAsync<PortalInstallmentDto>("""
            SELECT i.Id, i.TransactionId, CAST(NULL AS nvarchar(50)) AS TransactionNo, s.ScheduleKind, i.SeqNo, i.InstallmentName, i.Component, i.DueDate,
                   i.AmountDue, i.AmountPaid, i.AmountWaived,
                   CASE WHEN i.Status = 'SUPERSEDED' THEN CAST(0 AS decimal(19,4)) ELSE i.AmountDue - i.AmountPaid - i.AmountWaived END AS Outstanding, i.Status,
                   i.DueTermText
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE i.TransactionId IN @ids AND s.IsCurrent = 1 AND s.IsDeleted = 0 AND i.IsDeleted = 0 AND i.Status <> 'CANCELLED'
            ORDER BY i.TransactionId DESC, i.SeqNo;
            """, new { ids })).ToList();
        var nos = await deals.NumbersAsync(rows.Select(r => r.TransactionId).Distinct().ToList(), ct);
        return rows.Select(r => r with { TransactionNo = nos.GetValueOrDefault(r.TransactionId) }).ToList();
    }

    /// <summary>Payment method and penalty terms of the customer's signed contracts (current CONTRACT schedules), as copied at signing.</summary>
    public async Task<IReadOnlyList<PortalPaymentTermsDto>> PaymentTermsAsync(CancellationToken ct = default)
    {
        var ids = await deals.CustomerTransactionIdsAsync(PortalAccess.Customer(me), ct);
        if (ids.Count == 0) return [];
        var rows = (await QueryAsync<(long TransactionId, string? PaymentMethodName, long? PenaltyPolicyId)>("""
            SELECT TransactionId, PaymentMethodName, PenaltyPolicyId FROM col.PaymentSchedule
            WHERE TransactionId IN @ids AND IsCurrent = 1 AND IsDeleted = 0 AND ScheduleKind = 'CONTRACT'
            ORDER BY TransactionId DESC;
            """, new { ids })).ToList();
        var policyIds = rows.Where(r => r.PenaltyPolicyId is not null).Select(r => r.PenaltyPolicyId!.Value).Distinct().ToArray();
        var policies = policyIds.Length == 0 ? new Dictionary<long, PenaltyPolicyInfo>() : (await QueryAsync<PenaltyPolicyInfo>("""
            SELECT Id, LegalEntityId, ProjectId, PolicyName, VersionNo, Status, RateType, RatePct, FixedAmountPerDay, GraceDays, GraceSource, StartRule,
                   CapBasis, CapPct, EffectiveFrom, EffectiveTo
            FROM col.PenaltyPolicy WHERE Id IN @policyIds;
            """, new { policyIds })).ToDictionary(p => p.Id);
        var nos = await deals.NumbersAsync(rows.Select(r => r.TransactionId).Distinct().ToList(), ct);
        return rows.Select(r => new PortalPaymentTermsDto(r.TransactionId, nos.GetValueOrDefault(r.TransactionId), r.PaymentMethodName,
            r.PenaltyPolicyId is { } p ? policies.GetValueOrDefault(p) : null)).ToList();
    }

    public async Task<IReadOnlyList<PortalReceiptDto>> ReceiptsAsync(CancellationToken ct = default)
    {
        var customerId = PortalAccess.Customer(me);
        var ids = (await deals.CustomerTransactionIdsAsync(customerId, ct)).DefaultIfEmpty(-1).ToArray();
        var rows = (await QueryAsync<PortalReceiptDto>("""
            SELECT r.Id, r.ReceiptNo, r.TransactionId, CAST(NULL AS nvarchar(50)) AS TransactionNo, r.ReceiptChannel, r.ReceivedDate, r.Amount
            FROM pay.ReceiptVoucher r
            WHERE r.Status = 'CONFIRMED' AND r.IsDeleted = 0 AND (r.TransactionId IN @ids OR (r.TransactionId IS NULL AND r.PayerCustomerId = @customerId))
            ORDER BY r.ReceivedDate DESC, r.Id DESC;
            """, new { ids, customerId })).ToList();
        var nos = await deals.NumbersAsync(rows.Where(r => r.TransactionId is not null).Select(r => r.TransactionId!.Value).Distinct().ToList(), ct);
        return rows.Select(r => r with { TransactionNo = r.TransactionId is { } t ? nos.GetValueOrDefault(t) : null }).ToList();
    }

    public async Task<IReadOnlyList<PortalPenaltyNoticeDto>> PenaltyNoticesAsync(CancellationToken ct = default)
    {
        var ids = await deals.CustomerTransactionIdsAsync(PortalAccess.Customer(me), ct);
        if (ids.Count == 0) return [];
        var rows = (await QueryAsync<PortalPenaltyNoticeDto>("""
            SELECT n.Id, n.NoticeNo, n.TransactionId, CAST(NULL AS nvarchar(50)) AS TransactionNo, n.PeriodTo, n.TotalAmount, n.Status, n.IssuedAt,
                   n.WaivedAmount
            FROM col.PenaltyNotice n
            WHERE n.TransactionId IN @ids AND n.IsDeleted = 0 AND n.IssuedAt IS NOT NULL AND n.Status IN ('ISSUED', 'WAIVE_PENDING', 'WAIVED')
            ORDER BY n.IssuedAt DESC, n.Id DESC;
            """, new { ids })).ToList();
        var nos = await deals.NumbersAsync(rows.Select(r => r.TransactionId).Distinct().ToList(), ct);
        return rows.Select(r => r with { TransactionNo = nos.GetValueOrDefault(r.TransactionId) }).ToList();
    }
}
