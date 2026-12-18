using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Contract.Contracts;

/// <summary>Permissions of M11 slice 1 (05 §7 ctr.*; ADR-020).</summary>
public static class ContractPermissions
{
    public const string TemplateView = "ctr.template.view";
    /// <summary>Create a template version (uploaded file), submit, discard, retire.</summary>
    public const string TemplateManage = "ctr.template.manage";
    /// <summary>Approve a contract template (workflow CONTRACT_TEMPLATE) – legal, a person, never AI; not the author.</summary>
    public const string TemplateApprove = "ctr.template.approve";
    public const string ContractView = "ctr.contract.view";
    /// <summary>Draft a contract from a deposited deal, add versions, cancel a draft.</summary>
    public const string ContractCreate = "ctr.contract.create";
    /// <summary>Run the ten contract checks (read-only result).</summary>
    public const string ContractCheck = "ctr.contract.check";
    /// <summary>Legal review of a contract version: approve for approval or send back. Not the author.</summary>
    public const string ContractLegalReview = "ctr.contract.legalreview";
    /// <summary>Approve a contract (workflow SALE_CONTRACT) – a person, never AI; not the author, the legal reviewer or the deal's sales person.</summary>
    public const string ContractApprove = "ctr.contract.approve";
    /// <summary>Record that the paper contract was signed (date + scanned signed copy).</summary>
    public const string ContractSignRecord = "ctr.contract.sign.record";
    /// <summary>Verify the signed copy against the approved version and make the contract effective – not the recorder; a person, never AI.</summary>
    public const string ContractSignVerify = "ctr.contract.sign.verify";
    /// <summary>Request a payment method change of a deal after its quotation was accepted (ADR-090): preview, submit, withdraw.</summary>
    public const string PaymentMethodChangeRequest = "ctr.paymentmethod.change.request";
    /// <summary>Approve a payment method change (workflow PAYMENT_METHOD_CHANGE) – a person, never AI; not the requester or the deal's sales person.</summary>
    public const string PaymentMethodChangeApprove = "ctr.paymentmethod.change.approve";
}

/// <summary>Rule codes of M11 (02 §2.1). No default value.</summary>
public static class ContractRules
{
    /// <summary>How deposits paid are offset in the contract schedule (BQ-65). Only PRINCIPAL_IN_SEQUENCE is implemented.</summary>
    public const string DepositOffset = "SAL_DEPOSIT_OFFSET";
    /// <summary>ADR-094 (BQ-200): settings of payment method changes per legal entity / project – {"maxBackdateDays": int}. Not configured ⇒ 30.</summary>
    public const string PaymentMethodChangeSettings = "CTR_PAYMENT_METHOD_CHANGE_SETTINGS";
}

/// <summary>Outbox event: a sale contract was signed and verified; the deal is CONTRACT_SIGNED and the contract schedule is active.</summary>
public sealed record ContractSigned(long TenantId, long? LegalEntityId, long ContractId, string ContractNo, long TransactionId, long PropertyId,
    decimal ContractValueIncVat, DateOnly SignedDate, long ScheduleId, DateTime VerifiedAt) : IIntegrationEvent
{
    public string EventType => "Contract.Signed";
    public int EventVersion => 1;
}

/// <summary>Outbox event: a contract was approved (workflow SALE_CONTRACT) and may be printed for signing.</summary>
public sealed record ContractApproved(long TenantId, long? LegalEntityId, long ContractId, string ContractNo, long TransactionId, int VersionNo,
    DateTime ApprovedAt) : IIntegrationEvent
{
    public string EventType => "Contract.Approved";
    public int EventVersion => 1;
}

/// <summary>Read side of M11 for other modules (M21 handover eligibility, ADR-022). No permission check: the caller checks its own.</summary>
public interface IContractDirectory
{
    Task<ContractInfo?> GetAsync(long contractId, CancellationToken ct = default);
}

public sealed record ContractInfo(long Id, string ContractNo, long LegalEntityId, long TransactionId, long ProjectId, long PropertyId, string Status,
    decimal ContractValueIncVat, DateOnly? SignedDate, DateOnly? EffectiveDate, DateTime? SignedVerifiedAt);
