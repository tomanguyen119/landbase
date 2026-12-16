using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Crm.Contracts;

/// <summary>M08 permissions (05 §7.4; names of the lead actions as in 06 §3.9).</summary>
public static class CrmPermissions
{
    public const string CustomerView = "crm.customer.view";
    public const string CustomerCreate = "crm.customer.create";
    public const string CustomerUpdate = "crm.customer.update";
    /// <summary>Full phone / e-mail / Zalo through reveal (audited).</summary>
    public const string ContactView = "crm.customer.contact.view";
    /// <summary>Full identity number, date of birth, address through reveal (critical, step-up, audited).</summary>
    public const string PiiView = "crm.customer.pii.view";
    public const string ConsentView = "crm.consent.view";
    public const string ConsentManage = "crm.consent.manage";
    public const string LeadView = "crm.lead.view";
    public const string LeadCreate = "crm.lead.create";
    public const string LeadUpdate = "crm.lead.update";
    public const string LeadAssign = "crm.lead.assign";
    public const string LeadConvert = "crm.lead.convert";
    public const string DuplicateResolve = "crm.duplicate.resolve";
    public const string OpportunityView = "crm.opportunity.view";
    public const string OpportunityManage = "crm.opportunity.manage";
    public const string ActivityView = "crm.activity.view";
    public const string ActivityManage = "crm.activity.manage";
}

/// <summary>Rule codes owned by M08 (no default value: ADR-005).</summary>
public static class CrmRules
{
    /// <summary>Purposes of personal-data processing, the policy version the customer agrees to and when each purpose is required (BQ-31).</summary>
    public const string ConsentPurposes = "CRM_CONSENT_PURPOSES";
    /// <summary>First-contact SLA of a new lead; without the rule a lead simply has no due time.</summary>
    public const string LeadAssignment = "CRM_LEAD_ASSIGNMENT";
}

/// <summary>Outbox event: a customer was created (no personal data in the event).</summary>
public sealed record CustomerCreated(long TenantId, long? LegalEntityId, long CustomerId, string CustomerCode, string CustomerType) : IIntegrationEvent
{
    public string EventType => "Customer.Created";
    public int EventVersion => 1;
}

/// <summary>Outbox event: a qualified lead became a customer (and possibly an opportunity) – 03 §3.12.</summary>
public sealed record LeadConverted(long TenantId, long? LegalEntityId, long LeadId, long CustomerId, long? ProjectId, long? OpportunityId) : IIntegrationEvent
{
    public string EventType => "Lead.Converted";
    public int EventVersion => 1;
}
