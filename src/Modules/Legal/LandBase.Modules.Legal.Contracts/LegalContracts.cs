namespace LandBase.Modules.Legal.Contracts;

/// <summary>Permissions of M05 (05 §7, lgl.*).</summary>
public static class LegalPermissions
{
    public const string DocumentView = "lgl.document.view";
    public const string DocumentManage = "lgl.document.manage";
    /// <summary>Verify, revoke, supersede a legal document – a person, never AI; not the person who entered it.</summary>
    public const string DocumentVerify = "lgl.document.verify";
    /// <summary>Summary and file of documents stored as LEGAL_CONFIDENTIAL.</summary>
    public const string DocumentConfidentialView = "lgl.document.confidential.view";
    public const string DocTypeManage = "lgl.doctype.manage";
    public const string SalesGateView = "lgl.salesgate.view";
    public const string SalesGatePrepare = "lgl.salesgate.prepare";
    /// <summary>Second person confirming a prepared checklist item (≠ preparer).</summary>
    public const string SalesGateConfirm = "lgl.salesgate.confirm";
    public const string SalesGateSubmit = "lgl.salesgate.submit";
    /// <summary>Approve a sales-gate decision (workflow SALES_GATE) – opens/closes selling for a subdivision.</summary>
    public const string SalesGateApprove = "lgl.salesgate.approve";
}

/// <summary>Rule and workflow codes of M05.</summary>
public static class LegalCodes
{
    /// <summary>Checklist per gate level (02 §2.1): {"HOLD":[{"code","name"}],"DEPOSIT":[…],"CONTRACT":[…]}; levels are cumulative.</summary>
    public const string SalesGateRequirementsRule = "SAL_GATE_REQUIREMENTS";
    public const string SalesGateWorkflow = "SALES_GATE";
}
