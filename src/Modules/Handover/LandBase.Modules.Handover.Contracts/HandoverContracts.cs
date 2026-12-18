using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Handover.Contracts;

/// <summary>Permissions of M21 slices 1–2 (05 §7 hdo.*; ADR-022, ADR-023).</summary>
public static class HandoverPermissions
{
    public const string PlanView = "hdo.plan.view";
    /// <summary>Create and submit handover plans, add contracted units to an approved plan.</summary>
    public const string PlanManage = "hdo.plan.manage";
    /// <summary>Approve a handover plan (workflow HANDOVER_PLAN) – a person, not the plan's author.</summary>
    public const string PlanApprove = "hdo.plan.approve";
    /// <summary>Prepare an eligibility check (system requirements are computed, manual ones recorded with evidence).</summary>
    public const string EligibilityPrepare = "hdo.eligibility.prepare";
    /// <summary>Confirm an eligibility check – a person other than its preparer; PASS makes the unit ELIGIBLE.</summary>
    public const string EligibilityConfirm = "hdo.eligibility.confirm";
    /// <summary>Invite, schedule, notify, postpone, cancel an appointment.</summary>
    public const string AppointmentManage = "hdo.appointment.manage";
    /// <summary>Start / finish the on-site inspection, record a refusal.</summary>
    public const string InspectionPerform = "hdo.inspection.perform";
    /// <summary>Record the signed handover minutes (scan) or void them before completion.</summary>
    public const string MinutesSign = "hdo.minutes.sign";
    /// <summary>Complete the handover – a person other than the minutes' recorder; every condition is checked again on the handover date.</summary>
    public const string HandoverComplete = "hdo.handover.complete";
    /// <summary>See defects (punch list) of the units in scope.</summary>
    public const string DefectView = "hdo.defect.view";
    /// <summary>Record, assign, start, fix (with photos "after"), hold / resume a defect.</summary>
    public const string DefectManage = "hdo.defect.manage";
    /// <summary>Verify a fixed defect (not its last fixer), close it on the customer's confirmation, cancel a defect recorded by mistake.</summary>
    public const string DefectVerify = "hdo.defect.verify";
    /// <summary>Defect categories and inspection checklist templates.</summary>
    public const string ConfigManage = "hdo.config.manage";
}

/// <summary>Rule codes of M21 (02 §2.1). No default value: without an approved version financial requirements are NOT_CHECKED (BQ-53).</summary>
public static class HandoverRules
{
    public const string FinancialConditions = "HDO_FINANCIAL_CONDITIONS";
}

/// <summary>Outbox event: a unit was handed over by the completion command (ids and dates only).</summary>
/// <param name="Status">HANDED_OVER, or HANDED_OVER_WITH_DEFECTS when defects listed in the minutes remain to be fixed (ADR-023).</param>
public sealed record HandoverCompleted(long TenantId, long? LegalEntityId, long ItemId, long PlanId, long PropertyId, long TransactionId, long ContractId,
    long MinutesId, DateOnly HandoverDate, int InstallmentsDated, DateTime CompletedAt, string Status, int OutstandingDefects) : IIntegrationEvent
{
    public string EventType => "Handover.Completed";
    public int EventVersion => 2;
}

/// <summary>Outbox event: the last defect of a unit handed over with defects was closed – the handover is now HANDED_OVER (date unchanged).</summary>
public sealed record HandoverDefectsCleared(long TenantId, long? LegalEntityId, long ItemId, long PropertyId, DateTime ClearedAt) : IIntegrationEvent
{
    public string EventType => "Handover.DefectsCleared";
    public int EventVersion => 1;
}

/// <summary>Outbox event: a defect was recorded on a unit (10 §9; customer care / contractors are later consumers). No PII, no description.</summary>
public sealed record HandoverDefectRecorded(long TenantId, long? LegalEntityId, long DefectId, long PropertyId, long? ItemId, string CategoryCode,
    string Severity, bool BlocksHandover, DateTime RecordedAt) : IIntegrationEvent
{
    public string EventType => "Handover.DefectRecorded";
    public int EventVersion => 1;
}

/// <summary>Outbox event: an eligibility check was confirmed (outcome only).</summary>
public sealed record HandoverEligibilityConfirmed(long TenantId, long? LegalEntityId, long ItemId, long CheckId, long PropertyId, string Outcome,
    decimal ShortfallAmount, DateTime ConfirmedAt) : IIntegrationEvent
{
    public string EventType => "Handover.EligibilityConfirmed";
    public int EventVersion => 1;
}
