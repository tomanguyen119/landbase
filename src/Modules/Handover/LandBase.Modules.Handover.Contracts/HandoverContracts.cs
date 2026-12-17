using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Handover.Contracts;

/// <summary>Permissions of M21 slice 1 (05 §7 hdo.*; ADR-022).</summary>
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
}

/// <summary>Rule codes of M21 (02 §2.1). No default value: without an approved version financial requirements are NOT_CHECKED (BQ-53).</summary>
public static class HandoverRules
{
    public const string FinancialConditions = "HDO_FINANCIAL_CONDITIONS";
}

/// <summary>Outbox event: a unit was handed over by the completion command (ids and dates only).</summary>
public sealed record HandoverCompleted(long TenantId, long? LegalEntityId, long ItemId, long PlanId, long PropertyId, long TransactionId, long ContractId,
    long MinutesId, DateOnly HandoverDate, int InstallmentsDated, DateTime CompletedAt) : IIntegrationEvent
{
    public string EventType => "Handover.Completed";
    public int EventVersion => 1;
}

/// <summary>Outbox event: an eligibility check was confirmed (outcome only).</summary>
public sealed record HandoverEligibilityConfirmed(long TenantId, long? LegalEntityId, long ItemId, long CheckId, long PropertyId, string Outcome,
    decimal ShortfallAmount, DateTime ConfirmedAt) : IIntegrationEvent
{
    public string EventType => "Handover.EligibilityConfirmed";
    public int EventVersion => 1;
}
