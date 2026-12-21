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
    /// <summary>ADR-115: legal risk dashboard (documents expiring/lapsed, gates open above their dossier, mandatory conditions waived).</summary>
    public const string RiskView = "lgl.risk.view";
    /// <summary>ADR-122 (LD-014): draft, submit, withdraw a legal hold and request its lifting (legal team).</summary>
    public const string HoldManage = "lgl.hold.manage";
    /// <summary>ADR-122: approve placing / lifting a legal hold (workflow LGL_HOLD) – a second person, never AI.</summary>
    public const string HoldApprove = "lgl.hold.approve";
}

/// <summary>Rule and workflow codes of M05.</summary>
public static class LegalCodes
{
    /// <summary>Checklist per gate level (02 §2.1): {"HOLD":[{"code","name"}],"DEPOSIT":[…],"CONTRACT":[…]}; levels are cumulative.</summary>
    public const string SalesGateRequirementsRule = "SAL_GATE_REQUIREMENTS";
    public const string SalesGateWorkflow = "SALES_GATE";
    /// <summary>ADR-115: lead times of the expiry alert, {"daysBefore":[90,30,7]} (operational setting, not a legal rule; 30 days when missing).</summary>
    public const string ExpiryAlertRule = "LGL_EXPIRY_ALERT_DAYS";
    /// <summary>onLapse values of LGL_EXPIRY_ALERT_DAYS (ADR-115).</summary>
    public const string LapseRestrict = "RESTRICT";
    public const string LapseWarn = "WARN";
    /// <summary>ADR-122: workflow document type of a legal hold; variants PLACE (activate) and LIFT (lift an active hold).</summary>
    public const string HoldWorkflow = "LGL_HOLD";
    public const string HoldPlace = "PLACE";
    public const string HoldLift = "LIFT";
    /// <summary>Error code (422) of an operation refused because the unit / transaction is under an active legal hold (LD-014).</summary>
    public const string LegalHoldActive = "LEGAL_HOLD_ACTIVE";
}

/// <summary>
/// ADR-115: whether a subdivision may sell at a gate level <b>today</b>. <see cref="StoredLevel"/> is what an approved SALES_GATE decision set
/// (prj.Subdivision.SalesGateLevel); <see cref="ReadyLevel"/> is the highest level whose checklist is still complete (documents verified,
/// unexpired, not revoked; items confirmed by a second person; no legally mandatory item waived). <see cref="EffectiveLevel"/> = the lower of
/// the two. Nothing is ever eligible without an approved decision AND a complete dossier.
/// </summary>
/// <para><see cref="LapsePolicy"/> (from LGL_EXPIRY_ALERT_DAYS.onLapse, BQ-38/79 open): RESTRICT (default, fail-closed) – a lapsed dossier lowers
/// the effective level; WARN – the effective level stays at the approved level and only <see cref="DossierLapsed"/> + alerts report it.
/// Neither ever moves the approved gate itself (only an approved SALES_GATE decision does).</para>
public sealed record SalesEligibility(long SubdivisionId, long ProjectId, string StoredLevel, string ReadyLevel, string EffectiveLevel, bool RuleConfigured,
    IReadOnlyList<string> Problems, string LapsePolicy = "RESTRICT", bool DossierLapsed = false)
{
    private static readonly string[] Order = ["CLOSED", "HOLD", "DEPOSIT", "CONTRACT"];

    /// <summary>True when the effective level is at least <paramref name="level"/> (HOLD, DEPOSIT or CONTRACT).</summary>
    public bool Allows(string level) => Array.IndexOf(Order, level) is var want and > 0 && Array.IndexOf(Order, EffectiveLevel) >= want;
}

/// <summary>
/// ADR-115: read-only sales eligibility for other modules (Property guards, Sales, Contract checks). No permission check (a fact, not a
/// command); row-level security applies; an unknown/invisible subdivision is CLOSED.
/// </summary>
public interface ISalesGateEligibility
{
    Task<SalesEligibility> EvaluateAsync(long subdivisionId, CancellationToken ct = default);
}

/// <summary>ADR-122: an ACTIVE legal hold as other modules see it (no PII; the reason is the legal team's text).</summary>
/// <param name="TransactionId">null: the hold is on the unit itself (every transaction of the unit is held).</param>
public sealed record ActiveLegalHold(long Id, string HoldNo, long PropertyId, long? TransactionId, string LegalBasis, string? ReferenceNo,
    DateTime? ApprovedAt);

/// <summary>
/// ADR-122 (LD-014): read-only check of legal holds for other modules (Sales, Contract, Handover, Finance, Property). No permission check (a
/// fact, not a command); row-level security applies. A hold on a unit holds every transaction of that unit; a hold on a transaction holds only
/// that transaction (and unit-level operations of its unit, which pass <c>transactionId = null</c>).
/// </summary>
public interface ILegalHoldQuery
{
    /// <summary>ACTIVE holds that apply: on the unit, or on <paramref name="transactionId"/>; with <paramref name="transactionId"/> null, every
    /// active hold of the unit (unit-level operation such as re-release).</summary>
    Task<IReadOnlyList<ActiveLegalHold>> ActiveAsync(long propertyId, long? transactionId, CancellationToken ct = default);
}

public static class LegalHoldGuard
{
    /// <summary>Throws LEGAL_HOLD_ACTIVE (422) when an active legal hold applies to the unit / transaction; <paramref name="operation"/> names the
    /// refused operation for the message and the error details.</summary>
    public static async Task EnsureNotHeldAsync(this ILegalHoldQuery holds, long propertyId, long? transactionId, string operation,
        CancellationToken ct = default)
    {
        var active = await holds.ActiveAsync(propertyId, transactionId, ct);
        if (active.Count == 0) return;
        throw new LandBase.SharedKernel.BusinessRuleException(LegalCodes.LegalHoldActive,
            $"Căn / giao dịch đang bị phong tỏa pháp lý ({string.Join(", ", active.Select(h => h.HoldNo))}) – không thực hiện được: {operation}.",
            new Dictionary<string, string[]>
            {
                ["holdIds"] = active.Select(h => h.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray(),
                ["operation"] = [operation],
            });
    }
}
