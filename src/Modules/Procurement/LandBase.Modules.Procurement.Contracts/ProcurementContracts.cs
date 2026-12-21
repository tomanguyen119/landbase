namespace LandBase.Modules.Procurement.Contracts;

/// <summary>Permissions of M15 slice 1 (05 §7 pur.*; ADR-031).</summary>
public static class ProcurementPermissions
{
    public const string SupplierView = "pur.supplier.view";
    public const string SupplierManage = "pur.supplier.manage";
    /// <summary>ADR-096: propose new bank details of a supplier (they apply only once another person approves).</summary>
    public const string SupplierBankRequest = "pur.supplier.bank.request";
    /// <summary>ADR-096: approve / reject a supplier bank change – never the requester nor anyone who created a portal account of that supplier.</summary>
    public const string SupplierBankApprove = "pur.supplier.bank.approve";
    /// <summary>See purchase requests, orders and receipts of the projects in scope.</summary>
    public const string RequestView = "pur.request.view";
    public const string RequestCreate = "pur.request.create";
    /// <summary>Approve purchase requests in workflow PURCHASE_REQUEST (people only, never the author).</summary>
    public const string RequestApprove = "pur.request.approve";
    /// <summary>Prepare purchase orders from approved requests; cancel / close them.</summary>
    public const string OrderCreate = "pur.order.create";
    /// <summary>Issue an order to the supplier (a commitment): a second person, people only.</summary>
    public const string OrderIssue = "pur.order.issue";
    /// <summary>Record goods / service receipts against issued orders.</summary>
    public const string ReceiptManage = "pur.receipt.manage";
    /// <summary>Review invoices suppliers submit on the vendor portal: documents in order (accept) or reject with a reason (ADR-075). No posting, no payment.</summary>
    public const string InvoiceReview = "pur.invoice.review";
    /// <summary>ADR-097: record a supplier / contractor invoice received outside the portal (against an order or a contractor contract); another person reviews it.</summary>
    public const string InvoiceRecord = "pur.invoice.record";

    // ADR-118 (audit A07): contractor contracts – BOQ, variations, work acceptance, payment certificates, settlement. Each approval: not the preparer.
    /// <summary>See contractor contracts of the projects in scope with their BOQ, variations, acceptances, certificates and position.</summary>
    public const string ContractView = "pur.contract.view";
    /// <summary>Prepare contractor contracts (draft BOQ), variation orders, the settlement request; cancel drafts.</summary>
    public const string ContractManage = "pur.contract.manage";
    /// <summary>Put a contract in force (signed copy), approve / reject variation orders, approve / return the settlement – never the preparer.</summary>
    public const string ContractApprove = "pur.contract.approve";
    /// <summary>Record work acceptance (khối lượng nghiệm thu) with the acceptance record.</summary>
    public const string AcceptanceManage = "pur.acceptance.manage";
    /// <summary>Approve a work acceptance (second person): accepted quantities are added to the BOQ.</summary>
    public const string AcceptanceApprove = "pur.acceptance.approve";
    /// <summary>Prepare payment certificates (advance, interim from an approved acceptance, retention release).</summary>
    public const string CertificateManage = "pur.certificate.manage";
    /// <summary>Approve a payment certificate (second person, step-up): the amount contractor invoices may reach.</summary>
    public const string CertificateApprove = "pur.certificate.approve";
}

/// <summary>Committed purchase value of a project, before VAT: issued orders (not draft / cancelled) and contractor contracts in force (current value incl.
/// approved variations; the settled value once settled – ADR-118), and what has been received / accepted so far. <see cref="OrderCount"/> counts both.</summary>
public sealed record ProjectCommitment(long ProjectId, decimal CommittedAmount, decimal ReceivedAmount, int OrderCount);

/// <summary>Issued order lines of a project grouped by cost code (null = lines without a cost code), before VAT.</summary>
public sealed record CostCodeCommitment(string? CostCode, decimal CommittedAmount, decimal ReceivedAmount);

/// <summary>Read side of M15 for other modules (no permission check: the caller checks its own permission).</summary>
public interface IProcurementCommitments
{
    Task<ProjectCommitment> ForProjectAsync(long projectId, CancellationToken ct = default);
    Task<IReadOnlyList<CostCodeCommitment>> ByCostCodeAsync(long projectId, CancellationToken ct = default);
    /// <summary>Whether the order belongs to the legal entity and goods have been received against it (an asset may refer to it).</summary>
    Task<bool> IsReceivedOrderAsync(long orderId, long legalEntityId, CancellationToken ct = default);
}

/// <summary>Legal entity and status of a supplier, for opening a vendor portal account (ADR-046). No permission check.</summary>
public sealed record SupplierInfo(long Id, long LegalEntityId, string SupplierName, string Status);

public interface ISupplierDirectory
{
    Task<SupplierInfo?> GetAsync(long supplierId, CancellationToken ct = default);
}

/// <summary>
/// An ACCEPTED supplier / contractor invoice as a payable (ADR-097). <see cref="MatchStatus"/>: MATCHED / WITHIN_TOLERANCE / MISMATCH (3-way: order,
/// receipts, invoices of the order cumulated up to this one, before VAT; tolerance of tenant setting FIN_PAYABLES) or NO_PO (contractor contract).
/// <see cref="CostCode"/> is the order lines' single cost code (null when several or none) or the one recorded on a contract invoice.
/// </summary>
public sealed record PayableInvoice(long Id, long LegalEntityId, long SupplierId, string SupplierName, string InvoiceNo, DateOnly InvoiceDate, DateOnly? DueDate,
    decimal AmountBeforeTax, decimal VatAmount, decimal TotalAmount, long? OrderId, string? OrderNo, string? ContractRef, long? ProjectId, string? CostCode,
    string Source, string MatchStatus, decimal MatchExcess);

/// <summary>Who a supplier payment goes to: the bank account in force, changed only by an approved bank change (ADR-096).</summary>
public sealed record SupplierPayee(long Id, long LegalEntityId, string SupplierCode, string SupplierName, string Status, string? BankName, string? BankAccountNo,
    string? BankAccountName, bool BankChangePending);

/// <summary>Read side of the payables for M17 (ADR-097). No permission check: the caller checks its own.</summary>
public interface IPayables
{
    /// <summary>ACCEPTED invoices of the legal entity (optionally of one supplier, or these ids), oldest first.</summary>
    Task<IReadOnlyList<PayableInvoice>> AcceptedAsync(long legalEntityId, long? supplierId = null, IReadOnlyCollection<long>? ids = null,
        CancellationToken ct = default);
    Task<SupplierPayee?> SupplierAsync(long supplierId, CancellationToken ct = default);
}
