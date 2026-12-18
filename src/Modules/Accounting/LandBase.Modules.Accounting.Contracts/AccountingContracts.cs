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
    public static readonly string[] All = [Receipt, GoodsReceipt, Depreciation];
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
