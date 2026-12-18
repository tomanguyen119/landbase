namespace LandBase.Platform.Abstractions;

/// <summary>Document types generated from a .docx template (ADR-085). Each type is filled from one kind of record.</summary>
public static class GeneratedDocumentTypes
{
    /// <summary>Hợp đồng mua bán – from a sale contract (ctr.Contract).</summary>
    public const string SaleContract = "SALE_CONTRACT";
    /// <summary>Thỏa thuận đặt cọc – from a sales transaction (sal.Transaction) with a deposit.</summary>
    public const string DepositAgreement = "DEPOSIT_AGREEMENT";
    /// <summary>Phiếu báo thanh toán – from one installment (col.Installment).</summary>
    public const string PaymentNotice = "PAYMENT_NOTICE";
    /// <summary>Thông báo bàn giao – from a handover item (hdo.HandoverItem).</summary>
    public const string HandoverNotice = "HANDOVER_NOTICE";
    /// <summary>Biên bản bàn giao – from a handover item (hdo.HandoverItem).</summary>
    public const string HandoverMinutes = "HANDOVER_MINUTES";
    /// <summary>Thông báo phạt chậm thanh toán – from a penalty notice (col.PenaltyNotice).</summary>
    public const string LatePenaltyNotice = "LATE_PENALTY_NOTICE";
    /// <summary>Phụ lục đổi phương thức thanh toán – from an approved payment method change after signing (ctr.PaymentMethodChange, ADR-090).</summary>
    public const string PaymentMethodAmendment = "PAYMENT_METHOD_AMENDMENT";

    public static readonly IReadOnlyList<string> All =
        [SaleContract, DepositAgreement, PaymentNotice, HandoverNotice, HandoverMinutes, LatePenaltyNotice, PaymentMethodAmendment];
}

/// <summary>Merge fields of one repeating block row / of the document. Values are typed (string, decimal, int, DateOnly, DateTime, bool) –
/// the generator formats them (dates dd/MM/yyyy, money #,##0) and adds the amounts in words.</summary>
public sealed class MergeValues : Dictionary<string, object?>
{
    public MergeValues() : base(StringComparer.Ordinal) { }
}

/// <summary>
/// One record a document is generated from, as its owning module sees it for the current actor (ADR-085). The module has already checked its
/// own view permission and data scope (NOT_FOUND otherwise). <see cref="TransactionId"/> anchors the common deal data (parties, property, price,
/// schedule, contract) composed by the generator.
/// </summary>
public sealed record DocumentMergeRecord(string DocumentType, long RecordId, long LegalEntityId, long ProjectId, long? TransactionId,
    string AuditEntity, string Reference, MergeValues Values, IReadOnlyDictionary<string, IReadOnlyList<MergeValues>> Blocks);

/// <summary>
/// Registered (DI, several) by the module that owns the record of a document type. It never changes the record: generating a document is not a
/// business step (a contract is not signed because a document was generated).
/// </summary>
public interface IDocumentMergeSource
{
    IReadOnlyCollection<string> DocumentTypes { get; }
    Task<DocumentMergeRecord> LoadAsync(string documentType, long recordId, CancellationToken ct = default);
}

/// <summary>What a .docx template contains (ADR-085): merge fields <c>{{code}}</c> outside blocks, repeating blocks <c>{{#name}} … {{/name}}</c>
/// with the fields used inside each, and the structural errors found (unclosed field, nested / unbalanced blocks, macros).</summary>
public sealed record DocxTemplateInspection(IReadOnlyList<string> Fields, IReadOnlyDictionary<string, IReadOnlyList<string>> Blocks,
    IReadOnlyList<string> Errors);

/// <summary>Data to merge: formatted text per field and rows per block (each row: field → text; a row may also use document fields).</summary>
public sealed record DocxMergeData(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>> Blocks);

/// <summary>Merge engine over .docx (Open XML), implemented by Platform.Documents. Pure: no database, no file storage.</summary>
public interface IDocxTemplateEngine
{
    /// <summary>Inspects a template; an unreadable or macro-enabled package is reported in <see cref="DocxTemplateInspection.Errors"/>.</summary>
    DocxTemplateInspection Inspect(byte[] docx);
    /// <summary>Returns a new .docx with every field replaced and every block repeated once per row (a missing value becomes empty).</summary>
    byte[] Merge(byte[] docx, DocxMergeData data);
}

/// <summary>Facts of a legal entity printed on documents (the developer / seller party).</summary>
/// <param name="HasForeignInvestment">ADR-094 (BQ-187): the seller is an economic organisation with foreign investment – its before-handover
/// collection ceiling may differ (COL_PAYMENT_CAPS.foreignInvestedBeforeHandoverMaxPct).</param>
public sealed record LegalEntityInfo(long Id, string LegalEntityCode, string LegalName, string? ShortName, string? TaxCode, string? EnterpriseRegNo,
    string? RegisteredAddress, string? LegalRepName, string? LegalRepTitle, bool HasForeignInvestment = false);

/// <summary>Read side of core.LegalEntity for modules (no permission check; RLS limits it to the tenant).</summary>
public interface ILegalEntityDirectory
{
    Task<LegalEntityInfo?> GetAsync(long legalEntityId, CancellationToken ct = default);
}

/// <summary>A custom field definition as a document template may reference it (ADR-079 / ADR-085).</summary>
public sealed record CustomFieldMergeDefinition(string EntityType, string FieldCode, string Label, string DataType, bool IsSensitive, bool IsActive);

/// <summary>
/// Custom field values for document generation (ADR-085), implemented by the platform custom-field service. The caller has already resolved
/// the record through its own module; sensitive fields are never returned (they are refused in templates), values come formatted
/// (dates dd/MM/yyyy, numbers #,##0, options by label).
/// </summary>
public interface ICustomFieldMergeReader
{
    Task<IReadOnlyList<CustomFieldMergeDefinition>> DefinitionsAsync(string entityType, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, string>> ValuesAsync(string entityType, long entityId, CancellationToken ct = default);
}
