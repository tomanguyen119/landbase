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
    /// <summary>Reopen a LOST lead (back to CONTACTING) – ADR-088; closing as lost stays with crm.lead.update.</summary>
    public const string LeadReopen = "crm.lead.reopen";
    public const string DuplicateResolve = "crm.duplicate.resolve";
    /// <summary>Retire a duplicate customer record into another (ADR-061: only a record with no documents, nothing is moved).</summary>
    public const string CustomerMerge = "crm.customer.merge";
    public const string OpportunityView = "crm.opportunity.view";
    public const string OpportunityManage = "crm.opportunity.manage";
    /// <summary>Reopen a WON / LOST opportunity (back to the stage it was closed from) – ADR-088.</summary>
    public const string OpportunityReopen = "crm.opportunity.reopen";
    /// <summary>Change who owns a customer (sales person, agency) and the protection period – ADR-116; always audited with a reason.</summary>
    public const string CustomerReassign = "crm.customer.reassign";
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
    /// <summary>LD-006: customer protection {scope: NONE|SALE|AGENCY, protectionDays: 1–365, extendOnActivity}. Not configured = NONE (no protection).</summary>
    public const string ProtectionPolicy = "CRM_PROTECTION_POLICY";
    /// <summary>LD-007 (b): {enabled: bool} – an opportunity becomes WON when its deal's sale contract is signed. Not configured = enabled.</summary>
    public const string OpportunityAutoWon = "CRM_OPPORTUNITY_AUTO_WON";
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

/// <summary>Outbox event: a lead was created (codes only, no personal data) – automation trigger LEAD_CREATED (ADR-081).</summary>
public sealed record LeadCreated(long TenantId, long? LegalEntityId, long LeadId, string LeadCode, long? ProjectId, string SourceChannel, long? CampaignId)
    : IIntegrationEvent
{
    public string EventType => "Lead.Created";
    public int EventVersion => 1;
}

/// <summary>Outbox event: a lead was assigned or reassigned to a salesperson (ADR-081).</summary>
public sealed record LeadAssigned(long TenantId, long? LegalEntityId, long LeadId, long AssignedUserId, long? PreviousAssignedUserId) : IIntegrationEvent
{
    public string EventType => "Lead.Assigned";
    public int EventVersion => 1;
}

/// <summary>Outbox event: a lead changed status by a person, by its first contact or as a duplicate (conversion has its own event) – ADR-081.</summary>
public sealed record LeadStatusChanged(long TenantId, long? LegalEntityId, long LeadId, string FromStatus, string ToStatus) : IIntegrationEvent
{
    public string EventType => "Lead.StatusChanged";
    public int EventVersion => 1;
}

/// <summary>Outbox event: an opportunity was closed as WON / LOST or reopened (ADR-088). Codes only.</summary>
public sealed record OpportunityStageChanged(long TenantId, long? LegalEntityId, long OpportunityId, long CustomerId, long ProjectId, string FromStage,
    string ToStage, string? LostReasonCode) : IIntegrationEvent
{
    public string EventType => "Opportunity.StageChanged";
    public int EventVersion => 1;
}

/// <summary>What M09 needs about a customer (no masked or encrypted PII; the name is shown on the deal as in CRM lists).</summary>
public sealed record CustomerSaleInfo(long Id, string CustomerCode, string FullName, string CustomerType, bool IsForeigner, string? SegmentCode,
    string Status, long? OwnerUserId, long? OwnerAgencyPartnerId, DateTime? ProtectedUntil, bool HasIdentity, bool HasVerifiedIdentity);

/// <summary>Actions of other modules that CRM_CONSENT_PURPOSES can make a purpose mandatory for (requiredFor).</summary>
public static class ConsentActions
{
    public const string CustomerCreate = "CUSTOMER_CREATE";
    public const string LeadConvert = "LEAD_CONVERT";
    /// <summary>A customer becomes a party of a sales transaction (hold, co-buyer) – M09.</summary>
    public const string TransactionCreate = "TRANSACTION_CREATE";
    /// <summary>A payment-due reminder is sent to the customer by SMS / Zalo (M12, ADR-065).</summary>
    public const string PaymentReminder = "PAYMENT_REMINDER";
    /// <summary>An automated birthday greeting by SMS / Zalo (ADR-066).</summary>
    public const string BirthdayGreeting = "BIRTHDAY_GREETING";
    /// <summary>An automated reminder of a handover appointment by SMS / Zalo (ADR-066).</summary>
    public const string HandoverReminder = "HANDOVER_REMINDER";
    /// <summary>A customer-care message of a tenant-configured automation rule (ADR-081); the purposes declared for it must be granted.</summary>
    public const string AutomationService = "AUTOMATION_SERVICE";
    /// <summary>A marketing message of an automation rule (ADR-081): refused unless a purpose is declared for it and granted (fail closed).</summary>
    public const string AutomationMarketing = "AUTOMATION_MARKETING";
}

/// <summary>
/// LD-006: customer protection, owned by CRM (crm.CustomerProtection under CRM_PROTECTION_POLICY). A customer registered by / assigned to a sales person
/// (scope SALE) or brought by an agency (scope AGENCY) is protected until the row's end; someone else does not open a deal for that customer until a
/// transfer (crm.customer.reassign) ends the protection. No permission check (the calling module checked its own); answers yes / no only – never who.
/// </summary>
public interface ICustomerProtection
{
    /// <summary>
    /// True when no active, unexpired protection of the customer belongs to someone else: scope SALE – <paramref name="sellerUserId"/> is the protected
    /// sales person; scope AGENCY – <paramref name="agencyPartnerId"/> is the protected agency. Policy NONE (the default) writes no rows, so always true.
    /// </summary>
    Task<bool> CanTransactAsync(long customerId, long sellerUserId, long? agencyPartnerId, CancellationToken ct = default);
}

/// <summary>LD-006 helpers for the modules that open deals (M09).</summary>
public static class CustomerProtectionExtensions
{
    public const string ErrorCode = "CUSTOMER_PROTECTED";

    /// <summary>Throws 422 CUSTOMER_PROTECTED when the customer is protected for someone else. The message names nobody (no personal data).</summary>
    public static async Task EnsureCanTransactAsync(this ICustomerProtection protection, long customerId, long sellerUserId, long? agencyPartnerId,
        CancellationToken ct = default)
    {
        if (!await protection.CanTransactAsync(customerId, sellerUserId, agencyPartnerId, ct))
            throw new LandBase.SharedKernel.BusinessRuleException(ErrorCode,
                "Khách hàng đang trong thời hạn bảo vệ của người bán / đại lý khác – cần chuyển giao khách hàng có duyệt trước khi giao dịch.");
    }
}

/// <summary>
/// Read side of CRM for other modules. Visibility follows CRM (BQ-37): a customer is known to a legal entity only through its link.
/// Also answers <see cref="ICustomerProtection"/> (LD-006), so a module that already reads customers checks protection without a new dependency.
/// </summary>
public interface ICustomerDirectory : ICustomerProtection
{
    /// <summary>The customer if linked to <paramref name="legalEntityId"/>, else null (never says whether it exists elsewhere).</summary>
    Task<CustomerSaleInfo?> GetAsync(long customerId, long legalEntityId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> customerIds, CancellationToken ct = default);

    /// <summary>Throws RULE_NOT_CONFIGURED (no approved CRM_CONSENT_PURPOSES) or CRM_CONSENT_REQUIRED (a purpose required for the action is
    /// not granted). Records the rule version used on <paramref name="entityType"/>/<paramref name="entityId"/> when given.</summary>
    Task RequireConsentAsync(long customerId, long legalEntityId, string action, DateOnly date, string? entityType = null, long? entityId = null,
        CancellationToken ct = default);

    /// <summary>
    /// The phone to message an ACTIVE customer linked to the legal entity (active PHONE contact first, then ZALO; primary first), decrypted for sending
    /// only – never for display; null when there is none. The send itself is logged by the message gateway.
    /// </summary>
    Task<string?> ContactPhoneAsync(long customerId, long legalEntityId, CancellationToken ct = default);

    /// <summary>Links the customer to the project (idempotent), as CRM does when a lead converts.</summary>
    Task LinkProjectAsync(long customerId, long projectId, long legalEntityId, string reason, CancellationToken ct = default);
}

/// <summary>Lead counts of one marketing campaign (no personal data): all leads, still open, converted to customers, lost / unqualified / duplicate.</summary>
public sealed record CampaignLeadStats(long CampaignId, int Leads, int Open, int Converted, int Closed);

/// <summary>Aggregates of M08 leads for M07 (ADR-026). No permission check: the caller checks its own (the campaign's visibility).</summary>
public interface ILeadStatistics
{
    Task<IReadOnlyDictionary<long, CampaignLeadStats>> ByCampaignAsync(IReadOnlyCollection<long> campaignIds, CancellationToken ct = default);
}

/// <summary>
/// ADR-096 (BQ-180): an opportunity is won only with a deposited deal – an active sales transaction of the opportunity (or the one linked to it) in
/// DEPOSITED or a later stage. Implemented by M09; without it closing as won is refused (fail closed).
/// </summary>
public interface IOpportunityDealCheck
{
    /// <summary>The id of the deposited deal, or null when there is none.</summary>
    Task<long?> DepositedDealAsync(long opportunityId, long? transactionId, CancellationToken ct = default);

    /// <summary>ADR-116: the id of an active (not closed) deal of the opportunity – hold, booked, deposited or later – or null.</summary>
    Task<long?> ActiveDealAsync(long opportunityId, long? transactionId, CancellationToken ct = default);
}

/// <summary>Tenant catalogues owned by M08 (ADR-082). Lead source is shared with M07 campaigns (a lead picks up its campaign's channel).</summary>
public static class CrmCatalogues
{
    public const string LeadSource = "CRM_LEAD_SOURCE";
    public const string ActivityType = "CRM_ACTIVITY_TYPE";
    public const string ActivityOutcome = "CRM_ACTIVITY_OUTCOME";
    public const string CustomerSegment = "CRM_CUSTOMER_SEGMENT";
    /// <summary>Why a lead or an opportunity was lost (2 levels; required when closing as lost) – ADR-088.</summary>
    public const string LostReason = "CRM_LOST_REASON";
    /// <summary>Tags on customers (many-to-many through crm.CustomerTag, colour shown as a chip) – ADR-088.</summary>
    public const string CustomerTag = "CRM_CUSTOMER_TAG";
    /// <summary>Tags on leads (crm.LeadTag) – set by users or by the whitelisted SET_FIELD automation action (ADR-096).</summary>
    public const string LeadTag = "CRM_LEAD_TAG";
    /// <summary>Why a lead was marked unqualified – mandatory (ADR-096, BQ-180).</summary>
    public const string LeadUnqualifiedReason = "CRM_LEAD_UNQUALIFIED_REASON";
}

/// <summary>Personal data of a party printed on a generated document (ADR-085) – only when the template needs it and the caller holds crm.customer.pii.view.</summary>
public sealed record CustomerDocumentPii(string? IdType, string? IdNumber, DateOnly? IdIssuedDate, string? IdIssuedPlace, DateOnly? DateOfBirth,
    string? Address, string? Phone, string? Email);

/// <summary>A party of a deal as printed on a document: name and code always; <see cref="Pii"/> only when asked for (null otherwise).</summary>
public sealed record CustomerDocumentParty(long Id, string CustomerCode, string FullName, string CustomerType, bool IsForeigner, string? NationalityCode,
    CustomerDocumentPii? Pii);

/// <summary>
/// Party data for document generation (ADR-085). Customers must be linked to the legal entity (BQ-37). With <c>includePii</c> the implementation
/// requires crm.customer.pii.view itself (step-up included), decrypts the primary identity, date of birth, permanent address, phone and e-mail,
/// and writes one audit entry per customer naming the document source (never the values). Never used by AI tools.
/// </summary>
public interface ICustomerDocumentData
{
    Task<IReadOnlyList<CustomerDocumentParty>> PartiesAsync(IReadOnlyCollection<long> customerIds, long legalEntityId, bool includePii, string sourceEntity,
        long sourceId, CancellationToken ct = default);
}

/// <summary>What M09 needs about an opportunity linked to a deal (ADR-116).</summary>
public sealed record OpportunityDealInfo(long Id, string OpportunityCode, long LegalEntityId, long CustomerId, long ProjectId, long OwnerUserId,
    long? AgencyPartnerId, string Stage, long? TransactionId);

/// <summary>
/// ADR-116: the CRM side of a sales deal. M09 reads the opportunity given on a hold (it must be open and belong to the same customer and project)
/// and moves it forward when the deal moves (HOLD on a hold, DEPOSIT on a deposit) in the caller's database transaction. Never moves an opportunity
/// backwards or closes it: that stays a person's decision in CRM. No permission check (the calling module checked its own).
/// </summary>
public interface IOpportunityDeals
{
    Task<OpportunityDealInfo?> GetAsync(long opportunityId, CancellationToken ct = default);

    /// <summary>Links <paramref name="transactionId"/> and raises the stage to <paramref name="stage"/> (HOLD or DEPOSIT) when it is earlier; audited.</summary>
    Task AdvanceForDealAsync(long opportunityId, long transactionId, string stage, CancellationToken ct = default);
}

/// <summary>CRM part of the sales funnel (ADR-116): counts only, created in [from, to] (business dates), within the given projects.</summary>
public sealed record CrmFunnelCounts(int Leads, int LeadsQualified, int LeadsConverted, int LeadsLost, int Opportunities, int OpportunitiesWon,
    int OpportunitiesLost, int SiteVisits);

/// <summary>Read side of M08 for the sales funnel report (no permission check: the caller checks its own; row-level security applies).</summary>
public interface ICrmFunnelSource
{
    /// <param name="projectIds">null = every project (and leads without a project); otherwise only these projects.</param>
    Task<CrmFunnelCounts> CountsAsync(IReadOnlyCollection<long>? projectIds, DateOnly from, DateOnly to, CancellationToken ct = default);
}
