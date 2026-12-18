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
}
