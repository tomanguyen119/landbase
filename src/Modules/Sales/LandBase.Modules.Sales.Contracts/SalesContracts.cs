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
    /// <summary>LD-001: approve a hold placed under SAL_HOLD_POLICY.requireApproval (workflow SAL_HOLD) – a person, never AI; not the seller.</summary>
    public const string HoldApprove = "sal.hold.approve";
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
    /// <summary>ADR-116: sales funnel / conversion report and per-salesperson figures (counts and values, no personal data).</summary>
    public const string ReportView = "sal.report.view";
}

/// <summary>Rule codes of M09 (02 §2.1). None has a default value: an operation needing one refuses until it is approved.</summary>
public static class SalesRules
{
    public const string HoldPolicy = "SAL_HOLD_POLICY";
    public const string QuotationPolicy = "SAL_QUOTATION_POLICY";
    public const string DiscountApproval = "SAL_DISCOUNT_APPROVAL";
    public const string DepositPolicy = "SAL_DEPOSIT_POLICY";
    /// <summary>Sales flow of the business (LD-060 gap G-C): skipHold. No default row = false (a hold before the deposit).</summary>
    public const string SalesFlow = "SAL_SALES_FLOW";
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

/// <summary>Outbox event: a deposit was fully collected (PAID); the amount comes from M12's allocations, never typed in.</summary>
public sealed record DepositPaid(long TenantId, long? LegalEntityId, long DepositId, string DepositNo, long TransactionId, decimal Amount, DateTime PaidAt)
    : IIntegrationEvent
{
    public string EventType => "Deposit.Paid";
    public int EventVersion => 1;
}

/// <summary>What M12 needs to know about a sales transaction (no permission check: the caller checks its own permission and project scope).</summary>
public sealed record SalesTransactionInfo(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long PropertyId, long PrimaryCustomerId,
    long SalesUserId, string Status, bool IsActive);

public interface ISalesTransactionDirectory
{
    Task<SalesTransactionInfo?> GetAsync(long transactionId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<long, string>> NumbersAsync(IReadOnlyCollection<long> transactionIds, CancellationToken ct = default);

    /// <summary>Transactions the customer is a current party of (any role), for the customer portal (ADR-043). No permission check: the
    /// caller passes the portal user's own customer id.</summary>
    Task<IReadOnlyList<long>> CustomerTransactionIdsAsync(long customerId, CancellationToken ct = default);

    /// <summary>LD-042: the active transaction (IsActive = 1, at most one per property – ADR-004) on a property, or null. Read-only, no
    /// permission check (a fact for M06, which freezes the unit's physical attributes while a deal holds it); row-level security applies.</summary>
    Task<SalesTransactionInfo?> ActiveForPropertyAsync(long propertyId, CancellationToken ct = default);
}

/// <summary>Result of applying collected money to a deposit.</summary>
public sealed record DepositCollectionResult(long DepositId, string DepositStatus, decimal PaidAmount, decimal Amount, string TransactionStatus,
    string? Note);

/// <summary>
/// Called by M12 in its database transaction after money was allocated to a deposit installment: M09 takes the collected amount from the
/// allocations (procedure sal.usp_SyncDepositPaid – the only writer of Deposit.PaidAmount) and, once PAID, moves the transaction and the
/// property BOOKED → DEPOSITED when the sales gate allows it.
/// </summary>
public interface IDepositCollection
{
    Task<DepositCollectionResult> ApplyCollectedAsync(long depositId, CancellationToken ct = default);
}

/// <summary>The accepted quotation of a deal: the values a sale contract is drafted from (03 §2.7 – the contract never re-prices).</summary>
public sealed record SalesQuotationInfo(long Id, string QuotationNo, long PaymentPlanTemplateId, decimal PriceExVat, decimal DiscountTotal,
    decimal NetPriceExVat, decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal TotalPrice, DateOnly? ExpectedSignDate,
    DateTime? AcceptedAt);

public sealed record SalesPartyInfo(long CustomerId, string PartyRole, decimal? OwnershipPct);

public sealed record SalesDepositInfo(long Id, string DepositNo, decimal Amount, decimal PaidAmount, string Status);

/// <summary>Everything M11 needs to draft and check a sale contract for a transaction.</summary>
public sealed record SalesDealInfo(long TransactionId, string TransactionNo, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyId,
    long PrimaryCustomerId, long SalesUserId, string Status, bool IsActive, long? ContractId, SalesQuotationInfo? AcceptedQuotation,
    IReadOnlyList<SalesPartyInfo> Parties, IReadOnlyList<SalesDepositInfo> Deposits)
{
    /// <summary>Money collected on deposits that are PAID (and so will be offset into the contract schedule).</summary>
    public decimal DepositsPaid => Deposits.Where(d => d.Status == "PAID").Sum(d => d.PaidAmount);
}

/// <summary>
/// The transaction side of a sale contract (M11 → M09, ADR-020). Each call runs in the caller's database transaction and moves only M09's own
/// rows (transaction, deposits, history, the property's sales status through IPropertyStatusService).
/// </summary>
public interface ISalesContracting
{
    Task<SalesDealInfo?> GetDealAsync(long transactionId, CancellationToken ct = default);

    /// <summary>DEPOSITED → CONTRACT_DRAFTING (a contract draft exists). Throws SAL_TRANSACTION_STALE when the deal is not DEPOSITED.</summary>
    Task StartDraftingAsync(long transactionId, long contractId, string contractNo, CancellationToken ct = default);

    /// <summary>CONTRACT_DRAFTING → DEPOSITED (the draft was cancelled).</summary>
    Task StopDraftingAsync(long transactionId, long contractId, string reason, CancellationToken ct = default);

    /// <summary>
    /// The signed contract was verified: transaction CONTRACT_DRAFTING → CONTRACT_SIGNED (ContractId set), PAID deposits → APPLIED, property
    /// DEPOSITED → CONTRACT_SIGNED. Throws SAL_TRANSACTION_STALE or the property status error.
    /// </summary>
    Task MarkSignedAsync(long transactionId, long contractId, string contractNo, CancellationToken ct = default);

    /// <summary>The handover was completed by M21 (ADR-022): transaction CONTRACT_SIGNED → HANDED_OVER (stays active). The property's sales
    /// dimension does not change. Throws SAL_TRANSACTION_STALE when the deal is not CONTRACT_SIGNED.</summary>
    Task MarkHandedOverAsync(long transactionId, long handoverItemId, DateTime handedOverAt, CancellationToken ct = default);
}

/// <summary>
/// Facts of one AGENCY-channel deal for the agency commission engine (M10, ADR-076): price components of the accepted quotation (the contract copies
/// them unchanged) and the first time the deal reached each milestone (from the transaction status history). Ids and amounts only, no customer data.
/// </summary>
/// <param name="PriceFixedAt">When the customer accepted the quotation (the price of the deal is fixed); null = no accepted quotation yet.</param>
/// <param name="ClosedAt">When the deal ended (CANCELLED, TERMINATED, SWAPPED_OUT, EXPIRED, RELEASED).</param>
public sealed record AgencyDealFacts(long TransactionId, string TransactionNo, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyId,
    long AgencyPartnerId, string Status, bool IsActive, long? SwappedFromTransactionId, DateTime? PriceFixedAt, decimal? ListPriceExVat,
    decimal? DiscountTotal, decimal? NetPriceExVat, decimal? LandValueDeductible, decimal? VatAmount, decimal? MaintenanceFee, decimal? TotalPrice,
    DateTime? DepositPaidAt, DateTime? ContractSignedAt, DateTime? HandedOverAt, DateTime? ClosedAt);

/// <summary>Read side of M09 for the agency commission engine (no permission check: M10 checks its own; row-level security applies).</summary>
public interface IAgencySalesFeed
{
    /// <summary>Every AGENCY-channel transaction (of one partner when given) that ever had an accepted quotation.</summary>
    Task<IReadOnlyList<AgencyDealFacts>> AgencyDealsAsync(long? partnerId, CancellationToken ct = default);
}

/// <summary>A sales policy / promotion applied on a quotation, as printed on a generated document (ADR-085).</summary>
public sealed record SalesAppliedPolicy(string PolicyCode, int PolicyVersionNo, string Description, string Effect, decimal Amount, string? BenefitKind,
    short? InstallmentSeqNo);

/// <summary>Read side of quotations for document generation (ADR-085). No permission check: the caller checks the deal's visibility.</summary>
public interface ISalesDocumentData
{
    /// <summary>Policies with result APPLIED on the quotation, in apply order.</summary>
    Task<IReadOnlyList<SalesAppliedPolicy>> AppliedPoliciesAsync(long quotationId, CancellationToken ct = default);
}

/// <summary>One installment of a recomputed quotation schedule (ADR-090).</summary>
public sealed record SalesRequoteInstallment(short SeqNo, string LineName, string TriggerType, string Component, decimal PrincipalExVat, decimal Vat,
    decimal AmountDue, DateOnly? DueDate, string? DueTermText);

/// <summary>A sales policy as evaluated for the recomputed quotation (ADR-090): what applied, what did not and why.</summary>
public sealed record SalesRequotePolicy(string PolicyCode, int VersionNo, string Description, string Effect, string Result, decimal Amount, string? Detail);

/// <summary>
/// The accepted quotation of a deal recomputed with another payment method (ADR-090) by the same calculator and policy evaluation as a new
/// quotation (03 §2.4): same property, customer, channel, expected signing date and manual values; the active price line must be the one of the
/// accepted quotation (same price basis). <see cref="Fingerprint"/> identifies the result – approval refuses a recomputation that differs.
/// </summary>
public sealed record SalesRequote(long TransactionId, string TransactionNo, string TransactionStatus, long FromQuotationId, string FromQuotationNo,
    long FromPlanId, decimal FromTotalPrice, string FromScheduleJson, long ToPlanId, decimal PriceExVat, decimal DiscountTotal, decimal NetPriceExVat,
    decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal TotalPrice, IReadOnlyList<SalesRequoteInstallment> Schedule,
    IReadOnlyList<SalesRequotePolicy> Policies, bool RequiresDiscountApproval, string? ApproverRole, string Fingerprint, string? AcceptedChannel)
{
    /// <summary>The price formula of the new method that set <see cref="NetPriceExVat"/> (ADR-092); null = list price − sales policies.</summary>
    public SalesPriceFormula? PriceFormula { get; init; }
}

/// <summary>The configured price formula used by a recomputed quotation (ADR-092): code, version, result (price after discount ex VAT), the price
/// the sales policies alone gave, and the step trace of the evaluation (nothing stored yet).</summary>
public sealed record SalesPriceFormula(string Code, long VersionId, int VersionNo, decimal NetPriceExVat, decimal PolicyNetPriceExVat,
    IReadOnlyList<FormulaTraceStep> Trace);

/// <summary>M09 side of a payment method change (ADR-090). No permission check: M11 checks its own permission and the project scope.</summary>
public interface ISalesPaymentMethodChange
{
    /// <summary>Recomputes the accepted quotation with <paramref name="toPlanId"/>. Throws SAL_NO_ACCEPTED_QUOTATION, SAL_QUOTATION_STALE_PRICE (the
    /// price list changed), SAL_PAYMENT_PLAN_NOT_AVAILABLE, COL_CAP_EXCEEDED, SAL_DISCOUNT_EXCEEDS_LIMIT, RULE_NOT_CONFIGURED. Nothing is stored.</summary>
    Task<SalesRequote> RequoteAsync(long transactionId, long toPlanId, CancellationToken ct = default);

    /// <summary>
    /// In the caller's database transaction: recomputes again (a result other than <paramref name="fingerprint"/> ⇒ SAL_QUOTATION_STALE_PRICE),
    /// the accepted quotation becomes SUPERSEDED and a new quotation with the new method is created as accepted on the deal (created by the
    /// requester, approved by the approver when the discount needs approval, accepted through <paramref name="consentChannel"/>); promotion
    /// reservations follow the new quotation. Returns the new quotation id.
    /// </summary>
    /// <param name="selfApproved">ADR-129: the approval workflow allowed the requester to approve (the new quotation is marked SelfApproved);
    /// otherwise <paramref name="requestedBy"/> = <paramref name="approvedBy"/> is refused (WF_SELF_APPROVAL).</param>
    Task<long> ReplaceAcceptedQuotationAsync(long transactionId, long fromQuotationId, long toPlanId, string fingerprint, string changeNo,
        long requestedBy, long approvedBy, string consentChannel, long? evidenceDocumentId, CancellationToken ct = default, bool selfApproved = false);
}

// ---------------------------------------------------------------------------------------------------------------- repricing seam (ADR-090 → ADR-091)

/// <summary>What a payment method change asks to be repriced: the deal, its unit, the quotation accepted now and the new method (with the
/// method version the requester saw, so a newer version is noticed). <paramref name="AsOf"/> = the business date of the calculation.
/// <paramref name="SourceType"/> / <paramref name="SourceId"/> (ADR-092): the document the result is stored on – a configured formula then stores
/// its evaluation snapshot for it.</summary>
public sealed record RepriceInput(long TransactionId, long PropertyId, long FromQuotationId, long ToPlanId, int? ToPlanVersionNo, DateOnly AsOf,
    string? SourceType = null, long? SourceId = null);

/// <summary>One price line of the before / after comparison (list price, discount, net, VAT, maintenance fee, total …).</summary>
public sealed record RepricePriceLine(string Code, string Label, decimal Before, decimal After);

/// <summary>
/// The reprice of a payment method change. <see cref="Requote"/> carries the new price, schedule and policy evaluation; <see cref="PriceLines"/>
/// and <see cref="Explanation"/> say what changed and how it was computed. <see cref="RepricerCode"/> names the implementation;
/// <see cref="FormulaCode"/> / <see cref="FormulaVersionNo"/> the configured formula that was used – both null for the default implementation,
/// which uses the quotation calculator. The change request stores all of it so an old result stays traceable.
/// </summary>
/// <param name="FormulaSnapshotId">The stored evaluation (core.FormulaEvaluation) when a source document was given (ADR-092).</param>
/// <param name="FormulaTrace">The step trace of the formula evaluation (ADR-092), for the preview.</param>
public sealed record RepriceResult(SalesRequote Requote, IReadOnlyList<RepricePriceLine> PriceLines, string Explanation, string RepricerCode,
    string? FormulaCode, int? FormulaVersionNo, long? FormulaSnapshotId = null, IReadOnlyList<FormulaTraceStep>? FormulaTrace = null);

/// <summary>
/// Narrow pricing seam of a payment method change (ADR-090). The default implementation (<c>SALES_QUOTATION_DEFAULT</c>) reproduces exactly what
/// a new quotation with the new method computes today – same price list line, same calculator, same sales-policy evaluation – and adds no pricing
/// rule. A tenant-configurable formula (ADR-091) plugs in by registering another implementation; it must return the formula code and version it
/// used. Nothing is stored and nothing is posted to accounting.
/// </summary>
public interface IPaymentMethodRepricer
{
    Task<RepriceResult> RepriceAsync(RepriceInput input, CancellationToken ct = default);
}
