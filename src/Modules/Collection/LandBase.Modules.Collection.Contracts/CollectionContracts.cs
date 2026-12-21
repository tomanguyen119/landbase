using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Collection.Contracts;

/// <summary>Permissions of M12 used by slice 1 (05 §7 col./pay.; ADR-019).</summary>
public static class CollectionPermissions
{
    /// <summary>Payment schedules and installments of transactions.</summary>
    public const string ScheduleView = "col.schedule.view";
    /// <summary>Send payment-due reminders to customers by SMS / Zalo (ADR-065).</summary>
    public const string ReminderSend = "col.reminder.send";
    public const string ReceiptView = "pay.receipt.view";
    /// <summary>Record a receipt (bank transfer, cash, POS) and drop one's own unconfirmed receipt.</summary>
    public const string ReceiptCreate = "pay.receipt.create";
    /// <summary>Confirm a receipt recorded by someone else (checked against the bank statement / cash count) – allocates it. A person, never AI.</summary>
    public const string ReceiptConfirm = "pay.receipt.confirm";
    /// <summary>Allocate the unallocated money of a confirmed receipt to installments by hand (ADR-021).</summary>
    public const string ReceiptAllocate = "col.receipt.allocate";
    /// <summary>Reverse an allocation line (negative line, reason) – never one's own allocation. A person, never AI.</summary>
    public const string AllocationReverse = "col.allocation.reverse";
    /// <summary>Late-payment penalties (ADR-082): see policies, notices and the "try it" calculation.</summary>
    public const string PenaltyView = "col.penalty.view";
    /// <summary>Draft and submit a penalty policy version (no effect until approved).</summary>
    public const string PenaltyPolicyManage = "col.penalty.policy.manage";
    /// <summary>Approve (workflow LATE_PENALTY_POLICY) or retire a penalty policy – a person, never AI; not the author.</summary>
    public const string PenaltyPolicyApprove = "col.penalty.policy.approve";
    /// <summary>Prepare penalty notices for a period, issue approved ones, cancel drafts, ask for a waiver.</summary>
    public const string PenaltyNoticeManage = "col.penalty.notice.manage";
    /// <summary>Approve a penalty notice prepared by someone else – a person, never AI.</summary>
    public const string PenaltyNoticeApprove = "col.penalty.notice.approve";
    /// <summary>Approve or reject a waiver asked for by someone else – a person, never AI.</summary>
    public const string PenaltyWaiveApprove = "col.penalty.waive.approve";
}

/// <summary>Business rules owned by M12.</summary>
public static class CollectionRules
{
    /// <summary>How confirmed money is allocated to contract installments (03 §2.6.4, BQ-63). No default: unset ⇒ money waits for allocation by hand.</summary>
    public const string AllocationOrder = "COL_ALLOCATION_ORDER";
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

    /// <summary>
    /// A sale contract was signed (03 §2.5 #8, ADR-020): the current deposit schedule is SUPERSEDED, a CONTRACT schedule (next version) is created
    /// from the given lines – lines fully covered by the deposit are not created – and the paid deposit installments move to it with their money.
    /// Refuses (COL_DEPOSIT_NOT_PAID) while a deposit installment is still open. Returns the new schedule id.
    /// </summary>
    Task<long> ReplaceWithContractScheduleAsync(ContractScheduleReplacement request, CancellationToken ct = default);

    /// <summary>
    /// An approved payment method change after signing (ADR-090, amendment): the current CONTRACT schedule is SUPERSEDED and a new version holds the
    /// given lines (the unpaid remainder re-scheduled by the new method, numbered after the installments that carry money). The open installments
    /// of the old schedule become SUPERSEDED on the effective date (kept, not deleted); the installments that carry money move to the new schedule
    /// with their allocations – no amount paid or allocated changes. The new method and penalty policy are copied like at signing. Refuses
    /// (COL_SCHEDULE_NOT_CONTRACT) when the current schedule is not the active contract schedule of that contract. Returns the new schedule id.
    /// </summary>
    Task<long> AmendContractScheduleAsync(ContractScheduleAmendment request, CancellationToken ct = default);

    /// <summary>
    /// The handover happened (M21, ADR-022): open ON_HANDOVER installments of the current contract schedule get the handover date as due date
    /// (no offset in slice 1 – BQ-117) and their status is recomputed for the business date. Returns the number of installments dated.
    /// </summary>
    Task<int> SetHandoverDueDatesAsync(long transactionId, DateOnly handoverDate, CancellationToken ct = default);

    /// <summary>
    /// A construction milestone was confirmed (M14, ADR-034): open MILESTONE installments with this code on the current contract schedules of the
    /// project (of the subdivision when given) get <paramref name="dueDate"/> and their status is recomputed. Returns the number dated.
    /// </summary>
    Task<int> SetMilestoneDueDatesAsync(long projectId, long? subdivisionId, string milestoneCode, DateOnly dueDate, CancellationToken ct = default);
}

/// <summary>
/// Money of a transaction as M12 knows it (LD-003): allocated to its installments (reversals netted), confirmed receipts, and receipts recorded but
/// still waiting for confirmation (the cashier has not decided yet).
/// </summary>
public sealed record TransactionMoneyState(decimal AmountPaid, decimal ConfirmedReceipts, int PendingReceipts)
{
    /// <summary>Nothing received and nothing waiting: only then may an unpaid deposit be expired by the system.</summary>
    public bool Untouched => AmountPaid <= 0 && ConfirmedReceipts <= 0 && PendingReceipts == 0;
}

/// <summary>
/// M12 side of the automatic expiry of an unpaid deposit offer (LD-003, job of M09). No permission check: the caller is a system job. Usable in the
/// Worker (IDbSession only).
/// </summary>
public interface IUnpaidDepositCollection
{
    Task<TransactionMoneyState> MoneyStateAsync(long transactionId, CancellationToken ct = default);

    /// <summary>
    /// In the caller's database transaction: the current DEPOSIT schedule of the transaction is CLOSED and its open installments CANCELLED.
    /// Refuses (COL_SCHEDULE_HAS_MONEY) when money was allocated or a receipt is confirmed / waiting for the transaction.
    /// </summary>
    Task CloseUnpaidDepositScheduleAsync(long transactionId, string reason, CancellationToken ct = default);
}

/// <summary>Read side of M12 for other modules (M21 eligibility, ADR-022).</summary>
public interface ICollectionQuery
{
    /// <summary>Installments of the transaction's current schedule (empty when none). No permission check: the caller checks its own.</summary>
    Task<CollectionScheduleInfo?> CurrentScheduleAsync(long transactionId, CancellationToken ct = default);

    /// <summary>
    /// Money allocated to the DEPOSIT and PRINCIPAL installments of the transactions (any schedule version; reversals negative), oldest first – the
    /// "customer paid X% of the contract value" stage of agency commission (ADR-076). No permission check.
    /// </summary>
    Task<IReadOnlyList<CollectedMoney>> PrincipalCollectionsAsync(IReadOnlyCollection<long> transactionIds, CancellationToken ct = default);

    /// <summary>
    /// Money of the CURRENT schedule of each transaction, all components (ADR-127): due (live installments), paid, waived and outstanding – the same
    /// outstanding as <see cref="CollectionInstallmentInfo.Outstanding"/>. Transactions without a current schedule are absent. No permission check.
    /// </summary>
    Task<IReadOnlyList<ScheduleMoney>> CurrentScheduleMoneyAsync(IReadOnlyCollection<long> transactionIds, CancellationToken ct = default);
}

public sealed record ScheduleMoney(long TransactionId, int Installments, decimal Due, decimal Paid, decimal Waived, decimal Outstanding);

public sealed record CollectedMoney(long TransactionId, DateTime At, decimal Amount);

public sealed record CollectionInstallmentInfo(long Id, short SeqNo, string Name, string Component, string TriggerType, DateOnly? DueDate,
    decimal AmountDue, decimal AmountPaid, decimal AmountWaived, string Status, string? DueTermText = null)
{
    public decimal Outstanding => Status is "CANCELLED" or "WAIVED" or "SUPERSEDED" ? 0m : Math.Max(0m, AmountDue - AmountPaid - AmountWaived);
    /// <summary>Money on the installment (paid or waived): it stays where it is when the schedule is amended (ADR-090).</summary>
    public bool CarriesMoney => AmountPaid > 0 || AmountWaived > 0;
}

public sealed record CollectionScheduleInfo(long Id, string ScheduleNo, string ScheduleKind, string Status, IReadOnlyList<CollectionInstallmentInfo> Installments);

/// <summary>One line of a contract schedule as generated by M06 (amount after the deposit deduction). DueTermText: when it falls due, in the words
/// of the signed contract (ADR-089).</summary>
public sealed record ContractScheduleLine(short SeqNo, string Name, string TriggerType, string Component, DateOnly? DueDate, short GraceDays,
    decimal AmountDue, decimal PrincipalExVat, decimal VatAmount, string? MilestoneCode = null, string? DueTermText = null);

/// <param name="PaymentPlanTemplateId">The payment method version of the signed contract (ADR-089).</param>
/// <param name="PenaltyPolicyId">The late-penalty policy version the signed contract's payment method references (ADR-089): penalties of this
/// schedule use it first; null = the general policy of the legal entity / project, if any.</param>
public sealed record ContractScheduleReplacement(long TransactionId, long ContractId, string ContractNo, long LegalEntityId, long ProjectId,
    long SubdivisionId, long SalesUserId, IReadOnlyList<ContractScheduleLine> Lines, long? PaymentPlanTemplateId = null, string? PaymentMethodName = null,
    long? PenaltyPolicyId = null);

/// <summary>
/// Amendment of a signed contract's schedule by an approved payment method change (ADR-090). <paramref name="Lines"/> carry the remainder after the
/// money already on the schedule; their SeqNo follow the highest SeqNo of the installments that carry money.
/// </summary>
public sealed record ContractScheduleAmendment(long TransactionId, long ContractId, string ContractNo, string ChangeNo, long LegalEntityId, long ProjectId,
    DateOnly EffectiveDate, IReadOnlyList<ContractScheduleLine> Lines, long PaymentPlanTemplateId, string? PaymentMethodName, long? PenaltyPolicyId);

/// <summary>A late-penalty policy version (ADR-082) as other modules see it (ADR-089: referenced by a payment method).</summary>
public sealed record PenaltyPolicyInfo(long Id, long LegalEntityId, long? ProjectId, string PolicyName, int VersionNo, string Status, string RateType,
    decimal? RatePct, decimal? FixedAmountPerDay, short GraceDays, string GraceSource, string StartRule, string CapBasis, decimal? CapPct,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, decimal? ContractPenaltyPct = null)
{
    public bool EffectiveOn(DateOnly day) => EffectiveFrom <= day && (EffectiveTo is null || EffectiveTo >= day);
}

/// <summary>Read side of late-penalty policies (no permission check: the caller checks its own).</summary>
public interface IPenaltyPolicyDirectory
{
    Task<PenaltyPolicyInfo?> GetAsync(long policyId, CancellationToken ct = default);
}

/// <summary>Outbox event: a receipt was confirmed and allocated (ids and amounts only).</summary>
public sealed record ReceiptConfirmed(long TenantId, long? LegalEntityId, long ReceiptId, string ReceiptNo, long? TransactionId, decimal Amount,
    decimal AllocatedAmount, DateOnly ReceivedDate, DateTime ConfirmedAt) : IIntegrationEvent
{
    public string EventType => "Receipt.Confirmed";
    public int EventVersion => 1;
}

/// <summary>Outbox event: money of a confirmed receipt was allocated by hand (ids and amounts only).</summary>
public sealed record ReceiptAllocated(long TenantId, long? LegalEntityId, long ReceiptId, long TransactionId, decimal Amount, int Lines, DateTime At)
    : IIntegrationEvent
{
    public string EventType => "Receipt.Allocated";
    public int EventVersion => 1;
}

/// <summary>Outbox event: an allocation line was reversed (the money is unallocated on the receipt again).</summary>
public sealed record AllocationReversed(long TenantId, long? LegalEntityId, long AllocationId, long ReversalId, long ReceiptId, long InstallmentId,
    long TransactionId, decimal Amount, DateTime At) : IIntegrationEvent
{
    public string EventType => "Allocation.Reversed";
    public int EventVersion => 1;
}

/// <summary>A CONFIRMED receipt as cash books and bank reconciliation see it (ADR-097).</summary>
public sealed record ReceiptLedgerItem(long Id, string ReceiptNo, long LegalEntityId, long? ProjectId, long? TransactionId, string ReceiptChannel,
    DateOnly ReceivedDate, decimal Amount, string? BankReference, long? CashAccountId);

/// <summary>Read side of receipts for M17 cash books and statement matching (ADR-097). No permission check: the caller checks its own.</summary>
public interface IReceiptLedger
{
    /// <summary>CONFIRMED receipts of the legal entity received in [from, to] (from null = since the beginning), oldest first.</summary>
    Task<IReadOnlyList<ReceiptLedgerItem>> ConfirmedAsync(long legalEntityId, DateOnly? from, DateOnly to, CancellationToken ct = default);
    Task<IReadOnlyList<ReceiptLedgerItem>> ByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
    /// <summary>Money confirmed for the transaction (receipts CONFIRMED), for a refund request to show what was received.</summary>
    Task<decimal> ConfirmedTotalForTransactionAsync(long transactionId, CancellationToken ct = default);
}

/// <summary>
/// Receivables of a project's current, active schedules (A06 audit, ADR-117) – the same definitions as the dashboard (07 COL_DUE, COL_OVERDUE):
/// <see cref="Scheduled"/> = amounts due of the live installments (superseded / cancelled / waived installments excluded), <see cref="Collected"/>
/// = money allocated to them, <see cref="Outstanding"/> = what is still owed, split by due date: not yet due or no due date yet (milestone,
/// handover), due but within grace, past due and grace. These are customer receivables, never accounting revenue.
/// </summary>
public sealed record ReceivablePosition(int Schedules, decimal Scheduled, decimal Collected, decimal Waived, decimal Outstanding, decimal NotDue,
    decimal NoDueDate, decimal DueInGrace, decimal Overdue, decimal MaintenanceFeeOutstanding);

/// <summary>
/// Customer money of a project (A06 audit, ADR-117): receipts CONFIRMED by a second person (by received date up to <c>asOf</c>, offsets that move no
/// cash left out), the part allocated to installments and the part still waiting on the receipt (customer advance not yet allocated, BQ-103),
/// receipts recorded but not confirmed yet. Cash, never accounting revenue (BQ-27).
/// </summary>
public sealed record CashInPosition(int ConfirmedReceipts, decimal Confirmed, decimal Allocated, decimal Unallocated, decimal DepositAllocated,
    int PendingReceipts, decimal Pending);

/// <summary>Project-level read side of M12 for the project finance position (ADR-117). No permission check: the caller checks its own.</summary>
public interface ICollectionPosition
{
    Task<ReceivablePosition> ReceivablesAsync(long projectId, DateOnly today, CancellationToken ct = default);
    Task<CashInPosition> CashInAsync(long projectId, DateOnly asOf, CancellationToken ct = default);
}
