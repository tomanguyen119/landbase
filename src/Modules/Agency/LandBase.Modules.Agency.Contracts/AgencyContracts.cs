namespace LandBase.Modules.Agency.Contracts;

/// <summary>Permissions of M10 slice 1 (05 §7 agy.*; ADR-024).</summary>
public static class AgencyPermissions
{
    public const string PartnerView = "agy.partner.view";
    /// <summary>Register agency partners and keep their contact details.</summary>
    public const string PartnerManage = "agy.partner.manage";
    /// <summary>Activate, reinstate, suspend or terminate a partner – a person other than its author.</summary>
    public const string PartnerActivate = "agy.partner.activate";
    public const string ContractView = "agy.contract.view";
    /// <summary>Draft, submit and cancel distribution contracts; copy the commission terms of the signed contract.</summary>
    public const string ContractManage = "agy.contract.manage";
    /// <summary>Approve, return, suspend, resume, terminate a distribution contract – a person other than its author.</summary>
    public const string ContractApprove = "agy.contract.approve";
    /// <summary>Allocate units / subdivisions to a distribution contract and revoke allocations.</summary>
    public const string AllocationManage = "agy.allocation.manage";

    // Commission (ADR-076)
    /// <summary>Draft commission policies (rule builder), new versions, submit for approval, run the simulator.</summary>
    public const string CommissionPolicyManage = "agy.commission.policy.manage";
    /// <summary>Approve (workflow AGENCY_COMMISSION_POLICY) and retire commission policies – a person other than the author, never AI.</summary>
    public const string CommissionPolicyApprove = "agy.commission.policy.approve";
    /// <summary>See commission policies, lines and statements.</summary>
    public const string CommissionView = "agy.commission.view";
    /// <summary>Recalculate, generate statements, manual adjustments with a reason, submit, cancel, record the payment made outside the system.</summary>
    public const string CommissionStatementManage = "agy.commission.statement.manage";
    /// <summary>Approve a commission statement (workflow AGENCY_COMMISSION_STATEMENT) – a person other than its author / submitter, never AI.</summary>
    public const string CommissionStatementApprove = "agy.commission.statement.approve";
    /// <summary>Record that an approved statement was paid (outside the system) – payment accounting only, never the sales side; not the statement's
    /// author, submitter or approver (ADR-095, BQ-173).</summary>
    public const string CommissionStatementMarkPaid = "agy.commission.statement.markpaid";
}

/// <summary>Whether an agency may sell a unit today: partner and contract ACTIVE and in force, the unit allocated to the contract.</summary>
public sealed record AgencySaleCheck(bool Allowed, string? Code, string? Message, long? ContractId, int? MaxActiveHolds);

/// <summary>Read side of M10 for other modules (no permission check: the caller checks its own permission).</summary>
public interface IAgencyDirectory
{
    Task<AgencySaleCheck> CheckSaleAsync(long partnerId, long propertyId, DateOnly onDate, CancellationToken ct = default);
    Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> partnerIds, CancellationToken ct = default);

    /// <summary>Partner codes by id – the agency.partnerCode fact of sales promotions (ADR-083).</summary>
    Task<IReadOnlyDictionary<long, string>> CodesAsync(IReadOnlyCollection<long> partnerIds, CancellationToken ct = default);

    /// <summary>Status of the partner (DRAFT, ACTIVE, SUSPENDED, TERMINATED) or null when unknown.</summary>
    Task<string?> PartnerStatusAsync(long partnerId, CancellationToken ct = default);
}

/// <summary>
/// Business rules of the commission tax & accounting mechanism (ADR-080, BQ-24). Definitions only: the chief accountant enters and approves every value
/// (versioned, effective dates); without an approved version the dependent step is refused with RULE_NOT_CONFIGURED – nothing is guessed.
/// </summary>
public static class CommissionTaxRules
{
    /// <summary>Expected VAT rate on agency invoices – only to compare with the invoice (the invoice amounts are recorded as issued).</summary>
    public const string VatExpectedRate = "COMMISSION_VAT_EXPECTED_RATE";
    /// <summary>PIT withholding rate on commission paid to individuals without a labour contract.</summary>
    public const string PitWithholdRate = "COMMISSION_PIT_WITHHOLD_RATE";
    /// <summary>Per-payment amount from which PIT is withheld.</summary>
    public const string PitWithholdThreshold = "COMMISSION_PIT_WITHHOLD_THRESHOLD";
    /// <summary>Amount from which a payment must be made without cash (VAT credit / deductible expense).</summary>
    public const string PaymentNonCashThreshold = "PAYMENT_NON_CASH_THRESHOLD";
    /// <summary>Cost recognition of commission per legal entity: DEFER_TO_REVENUE (prepaid, recognised with the unit's revenue) or EXPENSE_IMMEDIATELY.</summary>
    public const string CostRecognition = "COMMISSION_COST_RECOGNITION";
    public static readonly string[] All = [VatExpectedRate, PitWithholdRate, PitWithholdThreshold, PaymentNonCashThreshold, CostRecognition];
}
