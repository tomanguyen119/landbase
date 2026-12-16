using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Sales.Contracts;

/// <summary>Permissions of M09 used by slice 2 (05 §7 sal.*; quotation accept/deposit view named as in 06 §3.10 – ADR-017).</summary>
public static class SalesPermissions
{
    public const string TransactionView = "sal.transaction.view";
    /// <summary>Place a hold (Transaction HOLD + Hold) and release one's own hold.</summary>
    public const string Hold = "sal.transaction.hold";
    /// <summary>Release a hold of someone else.</summary>
    public const string HoldRelease = "sal.hold.release";
    public const string HoldExtend = "sal.hold.extend";
    public const string PartyManage = "sal.transaction.party.manage";
    public const string QuotationView = "sal.quotation.view";
    /// <summary>Calculate, save as draft, issue and cancel quotations.</summary>
    public const string QuotationCreate = "sal.quotation.create";
    /// <summary>Record that the customer accepted an issued quotation (locks the price into the transaction).</summary>
    public const string QuotationAccept = "sal.quotation.accept";
    /// <summary>Approve a discount above the SAL_DISCOUNT_APPROVAL threshold (workflow QUOTATION_DISCOUNT) – a person, never AI.</summary>
    public const string QuotationApprove = "sal.quotation.approve";
    public const string DepositView = "sal.deposit.view";
    public const string DepositCreate = "sal.deposit.create";
    public const string CancellationView = "sal.cancellation.view";
    /// <summary>Draft, submit and discard a cancellation request (slice 3, ADR-018).</summary>
    public const string CancellationCreate = "sal.cancellation.create";
    /// <summary>Approve a cancellation (workflow TRANSACTION_CANCEL) – a person, never AI; not the requester nor the deal's sales person.</summary>
    public const string CancellationApprove = "sal.cancellation.approve";
    public const string SwapView = "sal.swap.view";
    /// <summary>Request a unit swap (holds the target property while it is reviewed), submit and discard it.</summary>
    public const string SwapCreate = "sal.swap.create";
    /// <summary>Approve a unit swap (workflow UNIT_SWAP) – a person, never AI; not the requester nor the deal's sales person.</summary>
    public const string SwapApprove = "sal.swap.approve";
}

/// <summary>Rule codes of M09 (02 §2.1). None has a default value: an operation needing one refuses until it is approved.</summary>
public static class SalesRules
{
    public const string HoldPolicy = "SAL_HOLD_POLICY";
    public const string QuotationPolicy = "SAL_QUOTATION_POLICY";
    public const string DiscountApproval = "SAL_DISCOUNT_APPROVAL";
    public const string DepositPolicy = "SAL_DEPOSIT_POLICY";
}

/// <summary>Outbox event: a sales transaction changed status (no customer data – ids only).</summary>
public sealed record TransactionStatusChanged(long TenantId, long? LegalEntityId, long TransactionId, string TransactionNo, long ProjectId, long PropertyId,
    string? FromStatus, string ToStatus, string? SourceType, long? SourceId, DateTime ChangedAt) : IIntegrationEvent
{
    public string EventType => "Transaction.StatusChanged";
    public int EventVersion => 1;
}

/// <summary>Outbox event: the customer accepted a quotation (the price of the transaction is fixed).</summary>
public sealed record QuotationAccepted(long TenantId, long? LegalEntityId, long QuotationId, string QuotationNo, long TransactionId, long PropertyId,
    decimal TotalPrice, DateTime AcceptedAt) : IIntegrationEvent
{
    public string EventType => "Quotation.Accepted";
    public int EventVersion => 1;
}

/// <summary>Outbox event: a deposit was created; M12 will build the deposit schedule and virtual account from it (later slice).</summary>
public sealed record DepositCreated(long TenantId, long? LegalEntityId, long DepositId, string DepositNo, long TransactionId, decimal Amount,
    DateOnly DueDate, DateOnly SignContractBy) : IIntegrationEvent
{
    public string EventType => "Deposit.Created";
    public int EventVersion => 1;
}

/// <summary>Outbox event: an approved cancellation closed a transaction (refunds/penalties are settled by M12 from CollectedAmount; later slice).</summary>
public sealed record TransactionCancelled(long TenantId, long? LegalEntityId, long CancellationId, string CancellationNo, long TransactionId, long PropertyId,
    string CancelType, decimal CollectedAmount, DateTime CancelledAt) : IIntegrationEvent
{
    public string EventType => "Transaction.Cancelled";
    public int EventVersion => 1;
}

/// <summary>Outbox event: an approved unit swap moved the deal from one property to another.</summary>
public sealed record UnitSwapCompleted(long TenantId, long? LegalEntityId, long SwapId, string SwapNo, long FromTransactionId, long ToTransactionId,
    long FromPropertyId, long ToPropertyId, decimal TransferredAmount, DateTime CompletedAt) : IIntegrationEvent
{
    public string EventType => "UnitSwap.Completed";
    public int EventVersion => 1;
}
