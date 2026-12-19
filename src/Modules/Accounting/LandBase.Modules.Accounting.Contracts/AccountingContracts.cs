namespace LandBase.Modules.Accounting.Contracts;

/// <summary>Permissions of M17 slice 1 (05 §7 gl.*; ADR-030). Posting and locking are done by people only (HumanOnly).</summary>
public static class AccountingPermissions
{
    public const string AccountView = "gl.account.view";
    /// <summary>Declare / import accounts of the chart, change names, parent, status.</summary>
    public const string AccountManage = "gl.account.manage";
    public const string PeriodManage = "gl.period.manage";
    /// <summary>Lock a period (final in this slice).</summary>
    public const string PeriodLock = "gl.period.lock";
    public const string JournalView = "gl.journal.view";
    /// <summary>Prepare entries (draft, edit, submit, cancel) and reversal drafts.</summary>
    public const string JournalCreate = "gl.journal.create";
    /// <summary>Post or return a submitted entry prepared by someone else.</summary>
    public const string JournalPost = "gl.journal.post";
    /// <summary>Declare / deactivate automatic posting rules (source document → debit / credit account).</summary>
    public const string PostingRuleManage = "gl.postingrule.manage";
}

/// <summary>Source document types that can get an automatic journal draft (ADR-041).</summary>
public static class PostingSourceTypes
{
    public const string Receipt = "RECEIPT";
    public const string GoodsReceipt = "GOODS_RECEIPT";
    public const string Depreciation = "DEPRECIATION";
    // Agency commission (ADR-080): accounts come only from the rules accountants declare – the variants name the economic event, never an account.
    public const string CommissionStatement = "COMMISSION_STATEMENT";
    public const string CommissionPayment = "COMMISSION_PAYMENT";
    public const string CommissionRecognition = "COMMISSION_RECOGNITION";
    public const string CommissionReversal = "COMMISSION_REVERSAL";
    // ADR-097: accepted supplier / contractor invoices (payables), payments to suppliers, refunds paid to customers (variant = CASH / BANK_TRANSFER).
    public const string SupplierInvoice = "SUPPLIER_INVOICE";
    public const string SupplierPayment = "SUPPLIER_PAYMENT";
    public const string CustomerRefund = "CUSTOMER_REFUND";
    public static readonly string[] All = [Receipt, GoodsReceipt, Depreciation, CommissionStatement, CommissionPayment, CommissionRecognition, CommissionReversal,
        SupplierInvoice, SupplierPayment, CustomerRefund];
}

/// <summary>Permissions of cash, payables and payments (ADR-097, fin.*). Approving and paying are done by people only.</summary>
public static class FinancePermissions
{
    /// <summary>Cash books and bank accounts, running balances, statements, actual cash flow.</summary>
    public const string CashView = "fin.cash.view";
    /// <summary>Declare cash books / bank accounts of a legal entity (opening balance, linked ledger account), deactivate them.</summary>
    public const string CashManage = "fin.cash.manage";
    /// <summary>Import bank statements (CSV / XLSX) and confirm / ignore the suggested matches.</summary>
    public const string StatementManage = "fin.statement.manage";
    /// <summary>Payables: open invoices, AP aging, supplier ledger.</summary>
    public const string PayableView = "fin.payable.view";
    /// <summary>See payment requests, payments and refunds.</summary>
    public const string PaymentView = "fin.payment.view";
    /// <summary>Prepare, submit and cancel payment requests (allocation to invoices).</summary>
    public const string PaymentRequest = "fin.payment.request";
    /// <summary>Approve a payment request in workflow PAYMENT_REQUEST – never its author; people only, step-up.</summary>
    public const string PaymentApprove = "fin.payment.approve";
    /// <summary>Pay an approved request (phiếu chi / ủy nhiệm chi) from a cash book / bank account, reverse a payment; people only, step-up.</summary>
    public const string PaymentExecute = "fin.payment.execute";
    /// <summary>Prepare, submit and cancel customer refund requests.</summary>
    public const string RefundRequest = "fin.refund.request";
    /// <summary>Approve a refund in workflow CUSTOMER_REFUND – never its author; people only, step-up.</summary>
    public const string RefundApprove = "fin.refund.approve";
    /// <summary>Tenant settings of payables: 3-way match tolerance and budget check (warn / block).</summary>
    public const string SettingsManage = "fin.settings.manage";
}

/// <summary>Tenant setting FIN_PAYABLES (core.TenantSetting, ADR-097). Missing = exact match (no tolerance) and budget overrun only warns.</summary>
/// <param name="MatchTolerancePct">Allowed excess of invoiced over ordered / received value, % of that value; null = not used.</param>
/// <param name="MatchToleranceAmount">Allowed excess in đồng; null = not used. With both set the stricter applies; with none the match is exact.</param>
/// <param name="BudgetCheck">WARN (record and show) or BLOCK (refuse to submit) when a payment request goes over the approved budget of its cost code.</param>
public sealed record PayablesSettings(decimal? MatchTolerancePct, decimal? MatchToleranceAmount, string BudgetCheck)
{
    public const string Key = "FIN_PAYABLES";
    public static readonly PayablesSettings Default = new(null, null, "WARN");
    public static readonly string[] BudgetChecks = ["WARN", "BLOCK"];

    public bool IsValid => MatchTolerancePct is null or (>= 0 and <= 100) && MatchToleranceAmount is null or >= 0 && BudgetChecks.Contains(BudgetCheck);

    public static PayablesSettings Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Default;
        try
        {
            var s = System.Text.Json.JsonSerializer.Deserialize<PayablesSettings>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            return s is { IsValid: true } ? s : Default;
        }
        catch (System.Text.Json.JsonException) { return Default; }
    }

    /// <summary>Excess allowed over <paramref name="basis"/>: the stricter of the configured limits; 0 when none is configured.</summary>
    public decimal Allowed(decimal basis)
    {
        decimal? pct = MatchTolerancePct is { } p ? Math.Round(basis * p / 100m, 0, MidpointRounding.AwayFromZero) : null;
        return (pct, MatchToleranceAmount) switch
        {
            (null, null) => 0m,
            ({ } a, null) => a,
            (null, { } b) => b,
            ({ } a, { } b) => Math.Min(a, b),
        };
    }
}

/// <summary>Cash books / bank accounts for other modules (a receipt names the account the money went into). No permission check.</summary>
public interface ICashAccountDirectory
{
    /// <summary>Whether the account is ACTIVE and belongs to the legal entity.</summary>
    Task<bool> IsActiveAsync(long cashAccountId, long legalEntityId, CancellationToken ct = default);
}

/// <summary>A final source document (confirmed receipt, goods receipt, depreciation run line …) that can be journalised once.</summary>
/// <param name="Variant">Sub-type the rule may depend on (e.g. the receipt channel); null when the source has none.</param>
public sealed record PostingCandidate(string SourceType, long SourceId, string SourceNo, string? Variant, DateOnly Date, decimal Amount, long? ProjectId,
    string Description);

/// <summary>Read side a module offers to the ledger: its final documents of a legal entity dated in a range (no permission check: the ledger checks its own).</summary>
public interface IPostingSource
{
    string SourceType { get; }
    Task<IReadOnlyList<PostingCandidate>> ListAsync(long legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default);
}

/// <summary>Where a source document stands in the ledger: its live journal entry (if any) and whether an active posting rule covers it.</summary>
public sealed record PostingSourceState(string SourceType, long SourceId, string? Variant, string? EntryNo, string? EntryStatus, bool RuleConfigured);

/// <summary>Read side of the ledger for source modules (ADR-080): no permission check – the caller shows the state on its own document only.</summary>
public interface IPostingSourceStatus
{
    Task<IReadOnlyList<PostingSourceState>> StatesAsync(long legalEntityId, IReadOnlyCollection<(string SourceType, string Variant, long SourceId)> sources,
        CancellationToken ct = default);
}
