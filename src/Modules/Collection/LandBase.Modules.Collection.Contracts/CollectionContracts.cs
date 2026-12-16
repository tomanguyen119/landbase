using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Collection.Contracts;

/// <summary>Permissions of M12 used by slice 1 (05 §7 col./pay.; ADR-019).</summary>
public static class CollectionPermissions
{
    /// <summary>Payment schedules and installments of transactions.</summary>
    public const string ScheduleView = "col.schedule.view";
    public const string ReceiptView = "pay.receipt.view";
    /// <summary>Record a receipt (bank transfer, cash, POS) and drop one's own unconfirmed receipt.</summary>
    public const string ReceiptCreate = "pay.receipt.create";
    /// <summary>Confirm a receipt recorded by someone else (checked against the bank statement / cash count) – allocates it. A person, never AI.</summary>
    public const string ReceiptConfirm = "pay.receipt.confirm";
}

/// <summary>A deposit schedule asked for by M09 when a deposit is created (one installment, component DEPOSIT).</summary>
public sealed record DepositScheduleRequest(long TransactionId, long LegalEntityId, long ProjectId, long SubdivisionId, long SalesUserId, long DepositId,
    string DepositNo, decimal Amount, DateOnly DueDate);

/// <summary>Schedules owned by M12, written in the caller's database transaction (03 §3.7).</summary>
public interface IPaymentSchedules
{
    /// <summary>Creates the current, active deposit schedule of a transaction. Returns the schedule id.</summary>
    Task<long> CreateDepositScheduleAsync(DepositScheduleRequest request, CancellationToken ct = default);

    /// <summary>The transaction ended (cancelled, swapped out): its current schedule is CLOSED, unpaid installments CANCELLED.
    /// Refuses (COL_SCHEDULE_HAS_MONEY) while money is allocated – refunds are a later slice.</summary>
    Task CloseForTransactionAsync(long transactionId, string reason, CancellationToken ct = default);
}

/// <summary>Outbox event: a receipt was confirmed and allocated (ids and amounts only).</summary>
public sealed record ReceiptConfirmed(long TenantId, long? LegalEntityId, long ReceiptId, string ReceiptNo, long? TransactionId, decimal Amount,
    decimal AllocatedAmount, DateOnly ReceivedDate, DateTime ConfirmedAt) : IIntegrationEvent
{
    public string EventType => "Receipt.Confirmed";
    public int EventVersion => 1;
}
