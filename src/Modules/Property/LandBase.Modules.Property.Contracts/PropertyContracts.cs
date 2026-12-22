using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Property.Contracts;

/// <summary>Permissions of M06 used by slice 1 (05 §7, prop.*). Price lists, policies and payment plans come with their slices.</summary>
public static class PropertyPermissions
{
    public const string View = "prop.property.view";
    public const string Manage = "prop.property.manage";
    public const string Import = "prop.property.import";
    public const string Lock = "prop.property.lock";
    /// <summary>Suspend / resume an unsold unit (SALES = SUSPENDED, ADR-114).</summary>
    public const string Suspend = "prop.property.suspend";
    public const string Release = "prop.property.release";
    public const string Rerelease = "prop.property.rerelease";
    public const string TypeManage = "prop.propertytype.manage";
    public const string StatusChange = "prop.status.change";
    public const string StatusConfigManage = "prop.status.config.manage";
    public const string PriceListView = "prop.pricelist.view";
    /// <summary>Price-list versions that are not (or no longer) the selling price: drafts, pending, approved-not-yet-active (PRICING_UNRELEASED).</summary>
    public const string PriceListUnreleasedView = "prop.pricelist.unreleased.view";
    public const string PriceListManage = "prop.pricelist.manage";
    /// <summary>Approve a price-list version (workflow PRICE_LIST) – a person, never AI.</summary>
    public const string PriceListApprove = "prop.pricelist.approve";
    public const string SalesPolicyView = "prop.salespolicy.view";
    public const string SalesPolicyManage = "prop.salespolicy.manage";
    /// <summary>Approve a sales policy version (workflow SALES_POLICY) – a person, never AI.</summary>
    public const string SalesPolicyApprove = "prop.salespolicy.approve";
    public const string PaymentPlanView = "prop.paymentplan.view";
    public const string PaymentPlanManage = "prop.paymentplan.manage";
    /// <summary>Approve a payment plan template (workflow PAYMENT_PLAN_TEMPLATE) – a person, never AI.</summary>
    public const string PaymentPlanApprove = "prop.paymentplan.approve";
}

/// <summary>Outbox event: a sales policy or payment plan template version was approved (03 §2.1 step 15).</summary>
public sealed record SalesCatalogApproved(long TenantId, long? LegalEntityId, long ProjectId, string Kind, long DocumentId, string Code, int VersionNo,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo) : IIntegrationEvent
{
    public string EventType => Kind == "SALES_POLICY" ? "SalesPolicy.Approved" : "PaymentPlanTemplate.Approved";
    public int EventVersion => 1;
}

/// <summary>Outbox event: a price-list version became the selling price (03 §3.9). Amounts are not in the event.</summary>
public sealed record PriceListActivated(long TenantId, long? LegalEntityId, long ProjectId, long PriceListId, long PriceListVersionId, int VersionNo,
    long? SupersededVersionId, int LineCount, DateTime ActivatedAt) : IIntegrationEvent
{
    public string EventType => "PriceList.Activated";
    public int EventVersion => 1;
}

/// <summary>The seven status dimensions of a property (10 §2.1).</summary>
public static class StatusDimensions
{
    public const string Sales = "SALES";
    public const string Payment = "PAYMENT";
    public const string Construction = "CONSTRUCTION";
    public const string Handover = "HANDOVER";
    public const string Legal = "LEGAL";
    public const string Occupancy = "OCCUPANCY";
    public const string Warranty = "WARRANTY";
    public static readonly IReadOnlyList<string> All = [Sales, Payment, Construction, Handover, Legal, Occupancy, Warranty];
}

/// <summary>
/// The construction progress stages of the CONSTRUCTION dimension in order (10 §5.1). A unit moves forward one stage at a time (stages disabled for its
/// category are jumped over); HANDOVER_READY / NOT_HANDOVER_READY are set by M21, not by progress. LD-026: the targets a milestone mapping may set.
/// </summary>
public static class ConstructionProgress
{
    public static readonly IReadOnlyList<string> Steps =
        ["NOT_STARTED", "FOUNDATION", "STRUCTURE", "FINISHING", "INTERNAL_INSPECTION", "AWAITING_ACCEPTANCE", "TECHNICALLY_ACCEPTED"];

    /// <summary>Position of a status in <see cref="Steps"/>; -1 for a status outside progress (HANDOVER_READY, NOT_HANDOVER_READY).</summary>
    public static int IndexOf(string status)
    {
        for (var i = 0; i < Steps.Count; i++) if (Steps[i] == status) return i;
        return -1;
    }
}

/// <summary>A unit of a project as a milestone mapping sees it (LD-026).</summary>
public sealed record ConstructionUnit(long Id, long ProjectId, long SubdivisionId, string PropertyCode, string? FloorNo, string ConstructionStatus);

/// <summary>
/// Units of a project in a construction scope (LD-026: block / floor range / list of units), for M14. Row-level security applies; no permission
/// check (the caller checks its own). The status itself changes only through <see cref="IPropertyStatusService"/>.
/// </summary>
public interface IPropertyConstructionScope
{
    /// <param name="subdivisionIds">null: the whole project; otherwise units whose subdivision is one of these.</param>
    /// <param name="floorFrom">With <paramref name="floorTo"/>: units whose FloorNo is a whole number in the range (others are left out).</param>
    /// <param name="propertyIds">null: no filter by unit; otherwise only these units.</param>
    Task<IReadOnlyList<ConstructionUnit>> UnitsAsync(long projectId, IReadOnlyCollection<long>? subdivisionIds, int? floorFrom, int? floorTo,
        IReadOnlyCollection<long>? propertyIds, CancellationToken ct = default);
}

public static class TriggerKinds
{
    public const string Command = "COMMAND";
    public const string Event = "EVENT";
    public const string Derived = "DERIVED";
    public const string Job = "JOB";
}

/// <summary>
/// One status change of one dimension (10 §4.1). <paramref name="SourceModule"/> is the schema of the calling module (sal, col, hdo, prop…);
/// <paramref name="SourceType"/>/<paramref name="SourceId"/> the document that causes it. <paramref name="EffectiveAt"/> is the business time
/// (e.g. the actual handover date), defaulting to now. <paramref name="ExpectedStatusVersion"/> guards against a stale read.
/// </summary>
public sealed record StatusChangeCommand(long PropertyId, string Dimension, string ToStatus, string SourceModule, string TriggerKind,
    string? SourceType = null, long? SourceId = null, string? ReasonCode = null, string? Reason = null, DateTime? EffectiveAt = null,
    long? ExpectedStatusVersion = null, long? TransactionId = null, string ChangeKind = "NORMAL");

public sealed record StatusChangeResult(long PropertyId, string Dimension, string FromStatus, string ToStatus, int StatusVersion,
    IReadOnlyList<StatusWarning> Warnings);

public sealed record StatusWarning(string ConstraintCode, string Message);

/// <summary>Result of a dry run: whether the change would be accepted, and if not the error it would raise.</summary>
public sealed record StatusChangePreview(bool Allowed, string FromStatus, string? ErrorCode, string? Message, string? ConstraintCode,
    IReadOnlyList<StatusWarning> Warnings);

/// <summary>
/// The only way to change a status dimension of a property (10 §4). Call <see cref="ChangeAsync"/> inside the caller's database transaction
/// (IDbSession.InTransactionAsync), so the status changes if and only if the source document does (ADR-004). Violations raise
/// PROP_STATUS_* errors; nothing is written.
/// </summary>
public interface IPropertyStatusService
{
    Task<StatusChangeResult> ChangeAsync(StatusChangeCommand command, CancellationToken ct = default);
    Task<StatusChangePreview> PreviewAsync(StatusChangeCommand command, CancellationToken ct = default);
}

/// <summary>Published in the same transaction as every status change (outbox, ADR-003). No PII.</summary>
public sealed record PropertyStatusChanged(long TenantId, long? LegalEntityId, long PropertyId, long ProjectId, long SubdivisionId, string Dimension,
    string FromStatus, string ToStatus, string ChangeKind, string TriggerKind, string SourceModule, string? SourceType, long? SourceId,
    DateTime EffectiveAt, int StatusVersion) : IIntegrationEvent
{
    public string EventType => "Property.StatusChanged";
    public int EventVersion => 1;
}

// ------------------------------------------------------------------------------------------------ for M09 (sales, E2)

/// <summary>What M09 needs to know about a property it sells. Read without a lock; the status service locks it when the status changes.</summary>
public sealed record PropertySaleInfo(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, string PropertyCode, string SalesStatus,
    int StatusVersion, bool ForeignBuyerEligible, long? ActiveTransactionId);

/// <summary>Property type codes (prop.PropertyType.TypeCode) of properties, for the agency commission scope and overrides (ADR-076). No permission check.</summary>
public interface IPropertyTypeDirectory
{
    Task<IReadOnlyDictionary<long, string>> TypeCodesAsync(IReadOnlyCollection<long> propertyIds, CancellationToken ct = default);
}

/// <summary>Read side of properties for other modules (no permission check: the caller checks its own permission and project scope).</summary>
public interface IPropertySalesDirectory
{
    Task<PropertySaleInfo?> GetAsync(long propertyId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<long, string>> CodesAsync(IReadOnlyCollection<long> propertyIds, CancellationToken ct = default);

    /// <summary>The units with the given ids plus every unit of the given subdivisions (agency portal, ADR-044).</summary>
    Task<IReadOnlyList<PropertySaleInfo>> UnitsAsync(IReadOnlyCollection<long> propertyIds, IReadOnlyCollection<long> subdivisionIds,
        CancellationToken ct = default);

    /// <summary>The seven status dimensions of a property (M21 reads CONSTRUCTION / HANDOVER; ADR-022).</summary>
    Task<PropertyStatusSnapshot?> StatusesAsync(long propertyId, CancellationToken ct = default);

    /// <summary>Physical facts printed in generated documents (sale contract: floor, unit, areas, type; ADR-085). Null when the property does not exist.</summary>
    Task<PropertyDocumentFacts?> DocumentFactsAsync(long propertyId, CancellationToken ct = default);
}

/// <summary>What a sale contract describes of the unit (ADR-085 merge fields <c>property.*</c>); the subdivision name comes from the project module.</summary>
public sealed record PropertyDocumentFacts(long Id, long SubdivisionId, string PropertyCode, string TypeCode, string TypeName, string Category,
    string? FloorNo, string? UnitNo, string? Direction, string? ViewDescription, short? Bedrooms, short? Bathrooms, decimal? NetAreaM2,
    decimal? GrossAreaM2, decimal? LandAreaM2, decimal? FloorAreaM2, string? LandUseTerm);

/// <summary>
/// Derived counters of a property (10 §2.3) – not statuses. The open-defect counter is moved by M21 in the same transaction as the defect
/// that opens or closes (prop.usp_AdjustOpenDefectCount; never below zero). Returns the new value.
/// </summary>
public interface IPropertyCounters
{
    Task<int> AdjustOpenDefectsAsync(long propertyId, int delta, CancellationToken ct = default);

    /// <summary>Open customer complaints about the unit (M13, ADR-027; prop.usp_AdjustOpenComplaintCount).</summary>
    Task<int> AdjustOpenComplaintsAsync(long propertyId, int delta, CancellationToken ct = default);
}

public sealed record PropertyStatusSnapshot(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, string PropertyCode, string SalesStatus,
    string ConstructionStatus, string HandoverStatus, string OccupancyStatus, string WarrantyStatus, int StatusVersion, long? ActiveTransactionId);

/// <param name="Facts">Facts not taken from the property or the plan (customer.*, channel, date.sign…), by catalogue name (03 §5.2).</param>
/// <param name="ManualValues">Values for MANUAL_BOUNDED policies, by policy code.</param>
/// <param name="Usage">Quota / budget already used per policy code (ADR-083) – reserved or confirmed by M09; null = quotas not checked (preview).</param>
/// <param name="DraftPolicyIds">Simulator only (ADR-083): DRAFT / PENDING versions tried in place of the approved version of the same code. Never for a
/// stored quotation.</param>
public sealed record QuotePricingRequest(long PropertyId, long PaymentPlanTemplateId, DateOnly QuoteDate, DateOnly? ExpectedSignDate,
    IReadOnlyDictionary<string, object?> Facts, IReadOnlyDictionary<string, decimal>? ManualValues,
    IReadOnlyDictionary<string, PromotionUsage>? Usage = null, IReadOnlyCollection<long>? DraftPolicyIds = null)
{
    /// <summary>ADR-094 (BQ-197): the deal being priced, offered to the price formula as entity TRANSACTION (e.g. TRANSACTION.COLLECTED_TO_DATE).</summary>
    public long? TransactionId { get; init; }
}

/// <summary>Quota / budget of a promotion (ADR-083), counted per (project, policy code) across versions. Units are distinct transactions.</summary>
public sealed record PromotionQuota(int? MaxUnits, decimal? MaxAmount, int? PerCustomerMaxUnits, decimal? PerCustomerMaxAmount)
{
    public bool Any => MaxUnits is not null || MaxAmount is not null || PerCustomerMaxUnits is not null || PerCustomerMaxAmount is not null;
}

/// <summary>What is already used of a promotion: by everyone (Units, Amount) and by the customer of the quotation (Customer*).</summary>
public sealed record PromotionUsage(int Units, decimal Amount, int CustomerUnits, decimal CustomerAmount);

/// <summary>
/// A non-price benefit's terms (ADR-083): GIFT (declared value, a cost – never deducted from the price), INTEREST_SUPPORT (a commitment to support the
/// bank-loan interest for Months, up to MaxRatePct – not a payment), MANAGEMENT_FEE_WAIVER (management fee waived for Months – a commitment), OTHER.
/// </summary>
public sealed record PromotionBenefit(string Kind, string? Description, int? Months, decimal? MaxRatePct, decimal? MaxLoanPctOfPrice);

/// <param name="Detail">Why the policy was (not) applied, in words (ADR-083): failed condition, blocking policy / group, quota, cap.</param>
public sealed record QuotePolicyLine(long PolicyId, string PolicyCode, string PolicyName, int VersionNo, int ApplyOrder, string Effect, string Result,
    decimal? BaseAmount, decimal Amount, bool Capped, bool Manual, string? Detail = null, string? StackGroup = null, PromotionBenefit? Benefit = null,
    PromotionQuota? Quota = null, short? InstallmentSeqNo = null, short? DisplaySeqNo = null, bool Conditional = false, string? ConditionNote = null);

/// <param name="DueTermText">When the installment falls due, in the words of the payment method (ADR-089).</param>
public sealed record QuoteInstallment(short SeqNo, string LineName, string TriggerType, string Component, string? MilestoneCode, decimal PrincipalExVat,
    decimal Vat, decimal AmountDue, DateOnly? DueDate, string? DueTermText = null);

public sealed record QuoteCapLimit(string Code, decimal Amount, decimal Limit, decimal Pct, decimal MaxPct, bool Passed);

public sealed record QuoteRuleVersion(string RuleCode, long VersionId, int VersionNo);

/// <summary>
/// The result of the quotation calculator (03 §2.4 steps 1–9): every amount is computed by M06 from the ACTIVE price line, the APPROVED
/// policies and payment plan template and the approved TAX_VAT / MAINTENANCE_FUND / PRICE_ROUNDING / COL_PAYMENT_CAPS rules – never taken
/// from a client or an AI. Identities: NetPriceExVat = PriceExVat − DiscountTotal; TotalPrice = NetPriceExVat + VatAmount + MaintenanceFee.
/// </summary>
/// <summary>
/// The configured price formula that priced a quotation (ADR-092): the formula of group PRICE_BY_PAYMENT_METHOD named by the payment method returns
/// the price after discount ex VAT (<see cref="Value"/>), in place of list price − sales policies (<see cref="PolicyNetPriceExVat"/>, offered to the
/// formula as QUOTE.POLICY_NET_PRICE_EX_VAT). <see cref="SystemValues"/>, <see cref="AsOf"/> and the entity ids reproduce the evaluation so the
/// caller can store its snapshot; <see cref="Inputs"/> / <see cref="Trace"/> show how it was computed.
/// </summary>
public sealed record QuotePriceFormula(string Code, long VersionId, int VersionNo, DateOnly AsOf, decimal Value, decimal PolicyNetPriceExVat,
    long LegalEntityId, long ProjectId, long PropertyId, long PaymentPlanTemplateId, IReadOnlyDictionary<string, object?> SystemValues,
    IReadOnlyDictionary<string, FormulaInputValue> Inputs, IReadOnlyList<FormulaTraceStep> Trace)
{
    public const string SourceQuotation = "sal.Quotation";

    /// <summary>ADR-094: the deal (entity TRANSACTION of the formula's system fields), when priced for one.</summary>
    public long? TransactionId { get; init; }
    /// <summary>ADR-094 (BQ-198): the formula price is above the list price by this % (allowed by PROP_PRICE_FORMULA_SETTINGS); null otherwise.</summary>
    public decimal? AboveListPct { get; init; }
    /// <summary>ADR-094 (BQ-198): how the business books the surcharge (information only – no posting).</summary>
    public string? SurchargeAccounting { get; init; }

    /// <summary>The engine request that reproduces this evaluation, storing a snapshot for the given document.</summary>
    public FormulaEvaluationRequest Request(string? sourceType = null, long? sourceId = null) => new(Code, AsOf, new Dictionary<string, object?>(),
        LegalEntityId, ProjectId, EntityRefs(PropertyId, PaymentPlanTemplateId, TransactionId), sourceType, sourceId, SystemValues);

    /// <summary>The system-field entities of a price formula: product, payment method and (ADR-094) the deal when there is one.</summary>
    public static Dictionary<string, long> EntityRefs(long propertyId, long planId, long? transactionId)
    {
        var refs = new Dictionary<string, long> { ["PROPERTY"] = propertyId, ["PAYMENT_PLAN"] = planId };
        if (transactionId is { } t) refs["TRANSACTION"] = t;
        return refs;
    }
}

public sealed record QuotePricing(long PropertyId, long ProjectId, long LegalEntityId, long PriceListLineId, long PriceListVersionId,
    long PaymentPlanTemplateId, string PlanCode, string PlanType, int PlanVersionNo, decimal PriceExVat, decimal DiscountTotal, decimal DiscountPctOfList,
    bool HasManualDiscount, decimal NetPriceExVat, decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal TotalPrice,
    IReadOnlyList<QuotePolicyLine> Policies, IReadOnlyList<QuoteInstallment> Schedule, string CapBasis, decimal CapBasisAmount,
    IReadOnlyList<QuoteCapLimit> Caps, IReadOnlyList<QuoteRuleVersion> Rules, IReadOnlyDictionary<string, object?> Facts, string CalcEngineVersion,
    decimal NonPriceBenefitTotal = 0m, decimal? MaxTotalDiscountPct = null, bool ExceedsMaxTotal = false, string? ExceedApproverRole = null)
{
    public bool CapsPassed => Caps.All(c => c.Passed);
    /// <summary>The payment method's name (ADR-089).</summary>
    public string? PlanName { get; init; }
    /// <summary>The price formula of the payment method that set <see cref="NetPriceExVat"/> (ADR-092); null = list price − sales policies.</summary>
    public QuotePriceFormula? PriceFormula { get; init; }
    /// <summary>ADR-094 (BQ-199): the discount % that decides the SAL_DISCOUNT_APPROVAL tier – without the part due to the payment method's
    /// formula unless PROP_PRICE_FORMULA_SETTINGS counts it; null = <see cref="DiscountPctOfList"/>.</summary>
    public decimal? ApprovalDiscountPctOfList { get; init; }
}

/// <summary>The current version of a promotion (sales policy) of a project, with its quota (ADR-083 reporting).</summary>
public sealed record PromotionInfo(long Id, string PolicyCode, string PolicyName, string PolicyType, int VersionNo, string Status, DateOnly EffectiveFrom,
    DateOnly? EffectiveTo, string? StackGroup, string Effect, PromotionQuota? Quota);

/// <summary>Read side of M06 sales policies for M09 reports (no permission check: the caller checks its own).</summary>
public interface IPromotionCatalog
{
    /// <summary>Per policy code, the highest APPROVED or RETIRED version.</summary>
    Task<IReadOnlyList<PromotionInfo>> CurrentAsync(long projectId, CancellationToken ct = default);
}

/// <summary>The deterministic quotation calculator of M06, used by M09 for preview, draft, issue and the stale-price check.</summary>
public interface IQuotationPricing
{
    /// <summary>Throws PROP_PRICE_NOT_ACTIVE (no active price line), SAL_PAYMENT_PLAN_NOT_AVAILABLE, RULE_NOT_CONFIGURED.</summary>
    Task<QuotePricing> PriceAsync(QuotePricingRequest request, CancellationToken ct = default);

    /// <summary>Id of the line of the ACTIVE price-list version for the property, or null.</summary>
    Task<long?> ActivePriceLineIdAsync(long propertyId, CancellationToken ct = default);

    /// <summary>
    /// Inputs of the rule engine at a sales extension point (LD-060): the property type and the list price ex VAT of the ACTIVE price line
    /// (null when the unit has no active price). Null when the property does not exist. Pure read, no permission check (the caller checked).
    /// </summary>
    Task<PropertyRuleFacts?> RuleFactsAsync(long propertyId, CancellationToken ct = default);
}

/// <param name="ListPriceExVat">Giá niêm yết chưa VAT of the active price line (before any sales policy); null without an active price.</param>
public sealed record PropertyRuleFacts(long PropertyId, long PropertyTypeId, string PropertyTypeCode, long? PriceListLineId, decimal? ListPriceExVat);

/// <summary>Inputs of a contract schedule (03 §2.6.1): the values of the contract, its payment plan, the deposits already paid and the signing date.</summary>
public sealed record ContractScheduleRequest(long ProjectId, long LegalEntityId, long PaymentPlanTemplateId, decimal NetPriceExVat, decimal VatAmount,
    decimal MaintenanceFee, decimal DepositsPaid, DateOnly SignDate);

/// <summary>One installment of a contract schedule. AmountDue is after the deposit deduction; CoveredByDeposit = nothing left to collect.
/// DueTermText: when it falls due in words, copied from the payment method version (ADR-089) – null only in snapshots taken before it existed.</summary>
public sealed record ContractInstallment(short SeqNo, string LineName, string TriggerType, string Component, string? MilestoneCode, decimal PrincipalExVat,
    decimal Vat, decimal AmountDue, DateOnly? DueDate, short GraceDays, bool CoveredByDeposit, string? DueTermText = null);

/// <param name="PaymentMethodName">Name of the payment method version (ADR-089).</param>
/// <param name="PenaltyPolicyId">The late-penalty policy version the payment method references (ADR-089); null = none (the general policy of the
/// legal entity / project applies, if any).</param>
public sealed record ContractSchedule(IReadOnlyList<ContractInstallment> Items, string CapBasis, decimal CapBasisAmount, IReadOnlyList<QuoteCapLimit> Caps,
    IReadOnlyList<QuoteRuleVersion> Rules, string? PaymentMethodName = null, long? PenaltyPolicyId = null)
{
    public bool CapsPassed => Caps.All(c => c.Passed);
}

/// <summary>
/// A payment method version as shown on a quotation, a contract or the customer portal (ADR-089): name, type, version and the late-penalty terms it
/// references (null = the method references none). Read-only.
/// </summary>
/// <param name="PriceFormulaCode">The price formula of the method (ADR-092), null = priced by the quotation calculator alone.</param>
public sealed record PaymentMethodSummary(long Id, string PlanCode, string PlanName, string PlanType, int VersionNo, string Status,
    PaymentPenaltyTerms? Penalty, string? PriceFormulaCode = null);

/// <summary>The late-penalty terms of a policy version (col.PenaltyPolicy), for display.</summary>
public sealed record PaymentPenaltyTerms(long PolicyId, string PolicyName, int VersionNo, string Status, string RateType, decimal? RatePct,
    decimal? FixedAmountPerDay, short GraceDays, string GraceSource, string StartRule, string CapBasis, decimal? CapPct, DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

/// <summary>Read side of payment methods for M09 / M11 (no permission check: the caller checks its own).</summary>
public interface IPaymentMethodDirectory
{
    /// <summary>The method version with its penalty terms, or null when it does not exist.</summary>
    Task<PaymentMethodSummary?> GetAsync(long paymentPlanTemplateId, CancellationToken ct = default);
}

/// <summary>The schedule algorithm of M06 for contracts (same code as quotations), with PRICE_ROUNDING and COL_PAYMENT_CAPS effective on the signing date.</summary>
public interface IContractScheduling
{
    /// <summary>Throws SAL_PAYMENT_PLAN_NOT_AVAILABLE (plan of another project or never approved), RULE_NOT_CONFIGURED.</summary>
    Task<ContractSchedule> ScheduleAsync(ContractScheduleRequest request, CancellationToken ct = default);

    /// <summary>ADR-094 (BQ-187): the approved COL_PAYMENT_CAPS of the project in force on the date (RULE_NOT_CONFIGURED otherwise – never a
    /// default). The ceilings are parameters with effective dates; no number is in code.</summary>
    Task<PaymentLegalCaps> LegalCapsAsync(long legalEntityId, long projectId, DateOnly asOf, CancellationToken ct = default);
}

/// <summary>The legal collection ceilings of COL_PAYMENT_CAPS (ADR-094): % of the contract value by stage, on the rule's basis.</summary>
public sealed record PaymentLegalCaps(string RuleCode, long RuleVersionId, int RuleVersionNo, DateOnly EffectiveFrom, string Basis, decimal FirstPaymentMaxPct,
    decimal BeforeHandoverMaxPct, decimal BeforeCertificateMaxPct, bool DepositCountsInFirst, bool MaintenanceFeeExcluded, decimal? DepositMaxPct,
    decimal? ForeignInvestedBeforeHandoverMaxPct, string? LegalReference);
