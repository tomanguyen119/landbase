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
    public static readonly string[] All = [Receipt, GoodsReceipt, Depreciation, CommissionStatement, CommissionPayment, CommissionRecognition, CommissionReversal];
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
