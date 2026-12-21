import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type ProjectOption = { id: number; projectCode: string; projectName: string };

export type CustomerListItem = {
  id: number; customerCode: string; customerType: string; fullName: string; phoneMasked: string | null; idNumberMasked: string | null;
  segmentCode: string | null; status: string; createdAt: string; tags: string[];
};
export type Identity = { id: number; idType: string; idNumberMasked: string; issuedDate: string | null; issuedPlace: string | null; expiryDate: string | null; isPrimary: boolean; verifiedAt: string | null };
export type ContactPoint = { id: number; channel: string; addressType: string | null; valueMasked: string; isPrimary: boolean; isVerified: boolean; isActive: boolean };
export type Customer = {
  id: number; customerCode: string; customerType: string; fullName: string; dateOfBirthMasked: string | null; gender: string | null;
  nationalityCode: string | null; isForeigner: boolean; taxCode: string | null; ownerUserId: number | null; segmentCode: string | null;
  sourceChannel: string | null; status: string; legalEntityIds: number[]; identities: Identity[]; contactPoints: ContactPoint[]; createdAt: string;
  rowVersion: string; tags: string[];
  /** ADR-116: agency on whose behalf the owner holds the customer; end of the protection period. */
  ownerAgencyPartnerId?: number | null; protectedUntil?: string | null;
};
export type Consent = {
  id: number; purposeCode: string; purposeName?: string | null; policyVersion: string; granted: boolean; channel: string; evidenceDocumentId: number | null; grantedAt: string;
  withdrawnAt: string | null; withdrawnChannel: string | null;
};
/** Approved CRM_CONSENT_PURPOSES of the customer's legal entity (choices of the grant form; the server still validates). */
export type ConsentPurposeOptions = {
  configured: boolean; legalEntityId: number; policyVersion: string | null;
  purposes: { code: string; name: string; requiredFor: string[] }[];
};
export type ConsentInput = { purposeCode: string; policyVersion: string; granted: boolean; channel: string };
export type ContactInput = { channel: string; value: string; addressType?: string | null; isPrimary?: boolean };
export type IdentityInput = { idType: string; idNumber: string; issuedDate?: string | null; issuedPlace?: string | null; isPrimary?: boolean };
export type CreateCustomer = {
  customerType: string; fullName: string; dateOfBirth?: string | null; gender?: string | null; nationalityCode?: string | null;
  identities: IdentityInput[]; contactPoints: ContactInput[]; consents: ConsentInput[]; confirmNotDuplicate?: boolean;
};
export type RevealKind = 'IDENTITY' | 'CONTACT_POINT' | 'DATE_OF_BIRTH';
export type RevealResult = { items: { kind: RevealKind; id: number | null; value: string }[]; revealedAt: string; revealId: number };

export type LeadListItem = {
  id: number; leadCode: string; legalEntityId: number; projectId: number | null; fullName: string; phoneMasked: string | null; emailMasked: string | null;
  sourceChannel: string; status: string; assignedUserId: number | null; firstContactDueAt: string | null; isOverdue: boolean; createdAt: string;
  /** Additive (lead workspace 2026-12): campaign, score (null until a scoring model sets it), priority, first contact, last update, customer. */
  campaignId?: number | null; score?: number | null; priority?: string | null; firstContactedAt?: string | null; updatedAt?: string | null;
  customerId?: number | null;
};

/** Pipeline columns of the lead workspace, in order: the real crm.Lead statuses (no new enum). */
export const LEAD_STATUSES = ['NEW', 'CONTACTING', 'QUALIFIED', 'CONVERTED', 'LOST', 'UNQUALIFIED', 'DUPLICATE'] as const;
export const LEAD_SORTS = ['created', 'code', 'name', 'score', 'due', 'updated'] as const;

/**
 * GET /crm/leads/summary – aggregates over the leads the caller may see (same scope and filters as the list). The cohort is the leads CREATED in
 * [from, to] (all leads when no dates), each counted once with its CURRENT status; duplicates are left out of `total`. Funnel: contacted = first
 * contact recorded or status past NEW; qualified = QUALIFIED or CONVERTED. `previous` is the same-length period just before `from`.
 */
export type LeadSummary = {
  from: string | null; to: string | null; bucket: string;
  total: number; byStatus: Record<string, number>; overdue: number;
  previous: { from: string; to: string; total: number; byStatus: Record<string, number> } | null;
  funnel: { total: number; contacted: number; qualified: number; converted: number };
  bySource: { code: string; total: number; converted: number }[];
  byCampaign: { campaignId: number | null; total: number; qualified: number; converted: number }[];
  byAssignee: { userId: number | null; total: number; contacted: number; qualified: number; converted: number; overdue: number }[];
  series: { bucketStart: string; created: number; converted: number }[];
};
export type LeadSummaryParams = {
  projectId?: number; sourceChannel?: string; assignedUserId?: number; campaignId?: number; from?: string; to?: string;
  bucket?: 'DAY' | 'WEEK' | 'MONTH' | 'QUARTER' | 'YEAR';
};
export type Activity = {
  id: number; customerId: number | null; leadId: number | null; opportunityId: number | null; activityType: string; subject: string; content: string | null;
  dueAt: string | null; doneAt: string | null; ownerUserId: number; outcomeCode: string | null; source: string; createdAt: string;
};
export type Lead = LeadListItem & {
  customerId: number | null; interest: unknown; note: string | null; statusReason: string | null; duplicateOfLeadId: number | null; assignedAt: string | null;
  firstContactedAt: string | null; externalSource: string | null; externalRef: string | null; rowVersion: string; activities: Activity[];
  lostReasonCode: string | null;
  /** ADR-096: catalogue CRM_LEAD_UNQUALIFIED_REASON; how many times the lead was reopened; priority set by people or automation. */
  unqualifiedReasonCode?: string | null; reopenCount?: number; priority?: string | null;
};
export type CreateLead = { projectId?: number | null; fullName: string; phone?: string; email?: string; sourceChannel: string; note?: string; allowDuplicate?: boolean;
  campaignId?: number };

// Lead source and activity type / outcome are tenant catalogues (ADR-082): see platform/catalogue and domain-ui/CatalogueSelect.
export const CONSENT_CHANNELS = ['WEB_FORM', 'PAPER', 'APP', 'CALL_RECORDED', 'OTHER'] as const;
/** Transitions a person may ask for (03 §3.12); the server checks them again. */
export const LEAD_NEXT: Record<string, string[]> = {
  NEW: ['LOST'], CONTACTING: ['QUALIFIED', 'UNQUALIFIED', 'LOST'], QUALIFIED: ['LOST'], UNQUALIFIED: [], LOST: [],
};

const useLe = () => useLegalEntityStore((s) => s.current);

// Projects are read through the prj API (08 §8.1: a module never imports another module's code).
export type CampaignOption = { id: number; campaignCode: string; campaignName: string; projectId: number | null; channel: string };
/** Running campaigns a new lead may be attributed to (ADR-026); only asked for when the user can see campaigns. */
export function useCampaignOptions(enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['crm', 'campaign-options', le], enabled,
    queryFn: ({ signal }) => http.get<Paged<CampaignOption>>('/mkt/campaigns', { status: 'ACTIVE', pageSize: 200 }, signal).then((r) => r.items),
  });
}
export function useProjectOptions() {
  const le = useLe();
  return useQuery({
    queryKey: ['crm', 'project-options', le],
    queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal).then((r) => r.items),
    staleTime: 60_000,
  });
}

export function useCustomers(params: Record<string, string | number | undefined>) {
  const le = useLe();
  return useQuery({ queryKey: ['crm', 'customers', le, params], queryFn: ({ signal }) => http.get<Paged<CustomerListItem>>('/crm/customers', params, signal) });
}

export function useCustomer(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['crm', 'customer', le, id], queryFn: ({ signal }) => http.get<Customer>(`/crm/customers/${id}`, undefined, signal) });
}

export function useConsents(id: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['crm', 'consents', le, id],
    queryFn: ({ signal }) => http.get<Consent[]>(`/crm/customers/${id}/consents`, undefined, signal),
    enabled,
  });
}

function useCrmMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['crm'] }) });
}

export const useCreateCustomer = () => useCrmMutation((v: CreateCustomer) => http.post<Customer>('/crm/customers', v));
export const useAddContact = (id: number) =>
  useCrmMutation((v: ContactInput & { confirmNotDuplicate?: boolean }) => http.post<Customer>(`/crm/customers/${id}/contact-points`, v));
export const useAddIdentity = (id: number) => useCrmMutation((v: IdentityInput) => http.post<Customer>(`/crm/customers/${id}/identities`, v));
export const useDeactivateContact = (id: number) => useCrmMutation((cid: number) => http.del<Customer>(`/crm/customers/${id}/contact-points/${cid}`));
export function useConsentPurposes(id: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['crm', 'consent-purposes', le, id],
    queryFn: ({ signal }) => http.get<ConsentPurposeOptions>(`/crm/customers/${id}/consent-purposes`, undefined, signal),
    enabled,
  });
}

export const useGrantConsent = (id: number) => useCrmMutation((v: ConsentInput) => http.post<Consent>(`/crm/customers/${id}/consents`, v));
export const useWithdrawConsent = () => useCrmMutation((v: { id: number; channel: string }) => http.post<Consent>(`/crm/consents/${v.id}/withdraw`, { channel: v.channel }));

/** Full values are never cached (no query cache, response no-store); the page hides them again after 60 s (06 §3.9.1). */
export function useReveal(id: number) {
  return useMutation({
    mutationFn: (v: { items: { kind: RevealKind; id?: number | null }[]; reason: string }) => http.post<RevealResult>(`/crm/customers/${id}/pii/reveal`, v),
    gcTime: 0,
  });
}

export function useLeads(params: Record<string, string | number | undefined>) {
  const le = useLe();
  return useQuery({ queryKey: ['crm', 'leads', le, params], queryFn: ({ signal }) => http.get<Paged<LeadListItem>>('/crm/leads', params, signal) });
}

export function useLeadSummary(params: LeadSummaryParams, enabled = true) {
  const le = useLe();
  return useQuery({
    queryKey: ['crm', 'leads', 'summary', le, params], enabled,
    queryFn: ({ signal }) => http.get<LeadSummary>('/crm/leads/summary', params as Record<string, string | number | undefined>, signal),
    staleTime: 30_000,
  });
}

export function useLead(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['crm', 'lead', le, id], queryFn: ({ signal }) => http.get<Lead>(`/crm/leads/${id}`, undefined, signal) });
}

export const useCreateLead = () => useCrmMutation((v: CreateLead) => http.post<Lead>('/crm/leads', v));
export const useAssignLead = (id: number) => useCrmMutation((v: { assignedUserId: number; rowVersion: string }) => http.post<Lead>(`/crm/leads/${id}/assign`, v));
export const useLeadStatus = (id: number) =>
  useCrmMutation((v: { status: string; reason?: string | null; unqualifiedReasonCode?: string | null; rowVersion: string }) => http.post<Lead>(`/crm/leads/${id}/status`, v));
/** ADR-088: close as lost with a reason from CRM_LOST_REASON (+ optional note); reopen a lost lead (crm.lead.reopen). */
export const useCloseLeadLost = (id: number) =>
  useCrmMutation((v: { lostReasonCode: string; note?: string | null; rowVersion: string }) => http.post<Lead>(`/crm/leads/${id}/close-lost`, v));
export const useReopenLead = (id: number) =>
  useCrmMutation((v: { reason?: string | null; rowVersion: string }) => http.post<Lead>(`/crm/leads/${id}/reopen`, v));
export const useConvertLead = (id: number) =>
  useCrmMutation((v: { customerId?: number; customer?: Partial<CreateCustomer>; createOpportunity?: boolean; expectedValue?: number | null; rowVersion: string }) =>
    http.post<{ leadId: number; customerId: number; opportunityId: number | null }>(`/crm/leads/${id}/convert`, v));
export const useCreateActivity = () =>
  useCrmMutation((v: { leadId?: number; customerId?: number; activityType: string; subject: string; content?: string | null; done?: boolean;
    outcomeCode?: string; dueAt?: string | null }) =>
    http.post<Activity>('/crm/activities', v));

/** Suspected duplicate pairs found when leads / customers are created (ADR-016); resolved by a person with crm.duplicate.resolve. */
export type DuplicateCandidate = { id: number; entityType: 'LEAD' | 'CUSTOMER'; leftId: number; rightId: number; matchKeys: string; score: number; status: string;
  createdAt: string };
export const useDuplicates = (entityType: string, status: string) => {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['crm', 'duplicates', le, entityType, status],
    queryFn: ({ signal }) => http.get<DuplicateCandidate[]>('/crm/duplicates', { entityType: entityType || undefined, status }, signal) });
};
export const useDismissDuplicate = () => useCrmMutation((id: number) => http.post<DuplicateCandidate>(`/crm/duplicates/${id}/dismiss`, {}));
/** Conservative merge (ADR-061): the other customer of the pair is retired (MERGED) if it has no documents, papers or portal account; nothing is moved. */
export const useMergeCustomers = () =>
  useCrmMutation((v: { id: number; survivorId: number; reason: string }) => http.post<DuplicateCandidate>(`/crm/duplicates/${v.id}/merge`, { survivorId: v.survivorId, reason: v.reason }));
/** Marks lead `duplicateId` (must still be NEW) as a duplicate of `originalId`; reads its current row version first. */
export const useMarkLeadDuplicate = () => useCrmMutation(async (v: { duplicateId: number; originalId: number }) => {
  const lead = await http.get<Lead>(`/crm/leads/${v.duplicateId}`);
  return http.post<Lead>(`/crm/leads/${v.duplicateId}/mark-duplicate`, { duplicateOfLeadId: v.originalId, rowVersion: lead.rowVersion });
});

export type Opportunity = { id: number; opportunityCode: string; customerId: number; projectId: number; leadId: number | null; ownerUserId: number; stage: string;
  expectedValue: number | null; expectedCloseDate: string | null; createdAt: string; lostReasonCode: string | null; closeNote: string | null;
  closedAt: string | null; rowVersion: string; transactionId?: number | null; agencyPartnerId?: number | null };
/** ADR-116: stages a person moves an open opportunity between; HOLD / DEPOSIT follow the sales deal, WON / LOST are closing commands. */
export const MANUAL_STAGES = ['NEW', 'NEEDS_IDENTIFIED', 'SITE_VISIT', 'NEGOTIATION'] as const;
export const OPEN_STAGES = ['NEW', 'NEEDS_IDENTIFIED', 'SITE_VISIT', 'NEGOTIATION', 'HOLD', 'DEPOSIT'];
/** ADR-088: close an opportunity as won / lost (lost needs a CRM_LOST_REASON code) or reopen it (crm.opportunity.reopen, reason required). */
export const useCloseOpportunity = () =>
  useCrmMutation((v: { id: number; outcome: 'WON' | 'LOST'; lostReasonCode?: string; note?: string | null; rowVersion: string }) =>
    http.post<Opportunity>(`/crm/opportunities/${v.id}/${v.outcome === 'WON' ? 'close-won' : 'close-lost'}`,
      { lostReasonCode: v.lostReasonCode, note: v.note, rowVersion: v.rowVersion }));
export const useReopenOpportunity = () =>
  useCrmMutation((v: { id: number; reason: string; rowVersion: string }) =>
    http.post<Opportunity>(`/crm/opportunities/${v.id}/reopen`, { reason: v.reason, rowVersion: v.rowVersion }));

/** ADR-088: customer tags (codes of CRM_CUSTOMER_TAG); the server answers with the customer's tag codes. */
export const useAddCustomerTag = (id: number) => useCrmMutation((tagCode: string) => http.post<string[]>(`/crm/customers/${id}/tags`, { tagCode }));
export const useRemoveCustomerTag = (id: number) =>
  useCrmMutation((tagCode: string) => http.del<string[]>(`/crm/customers/${id}/tags/${encodeURIComponent(tagCode)}`));
export function useOpportunities(customerId: number, enabled: boolean) {
  return useQuery({ queryKey: ['crm', 'opportunities', customerId], enabled,
    queryFn: ({ signal }) => http.get<Opportunity[]>('/crm/opportunities', { customerId }, signal) });
}

/**
 * Relationships of a customer (wave 2): only what existing list APIs already return, read through those APIs (08 §8.1 – no import of the
 * sales / contract / customer-service modules). Transactions and tickets filter by customerId; contracts are listed per transaction of the
 * customer (the contract list filters by transactionId only). Each part is asked for only when the user holds that list's view permission.
 */
export const RELATION_PAGE = 20;
export type RelatedTransaction = { id: number; transactionNo: string; propertyCode: string | null; status: string; isActive: boolean; createdAt: string };
export type RelatedContract = { id: number; contractNo: string; transactionId: number; transactionNo: string | null; status: string;
  contractValueIncVat: number; signedDate: string | null };
export type RelatedTicket = { id: number; ticketNo: string; subject: string; category: string; status: string; createdAt: string;
  responseOverdue: boolean; resolutionOverdue: boolean };

export function useCustomerTransactions(customerId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({ queryKey: ['crm', 'rel', 'transactions', le, customerId], enabled,
    queryFn: ({ signal }) => http.get<Paged<RelatedTransaction>>('/sal/transactions', { customerId, pageSize: RELATION_PAGE }, signal) });
}
export function useCustomerTickets(customerId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({ queryKey: ['crm', 'rel', 'tickets', le, customerId], enabled,
    queryFn: ({ signal }) => http.get<Paged<RelatedTicket>>('/cs/tickets', { customerId, pageSize: RELATION_PAGE }, signal) });
}
/** Contracts of the given transactions (one list call per transaction, at most RELATION_PAGE transactions). */
export function useCustomerContracts(transactionIds: number[], enabled: boolean) {
  const le = useLe();
  const results = useQueries({
    queries: transactionIds.map((transactionId) => ({
      queryKey: ['crm', 'rel', 'contracts', le, transactionId], enabled,
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        http.get<Paged<RelatedContract>>('/ctr/contracts', { transactionId, pageSize: 50 }, signal),
    })),
  });
  return {
    items: results.flatMap((r) => r.data?.items ?? []),
    isPending: enabled && results.some((r) => r.isPending),
    error: results.find((r) => r.isError)?.error ?? null,
    refetch: () => { for (const r of results) void r.refetch(); },
  };
}

/** ADR-116: a new opportunity for a known customer (repeat buyer, another project). */
export const useCreateOpportunity = () =>
  useCrmMutation((v: { customerId: number; projectId: number; expectedValue?: number | null; expectedCloseDate?: string | null; note?: string | null }) =>
    http.post<Opportunity>('/crm/opportunities', v));
/** ADR-116: move an open opportunity between pre-deal stages (refused while a hold / deposit is active). */
export const useChangeOpportunityStage = () =>
  useCrmMutation((v: { id: number; stage: string; note?: string | null; rowVersion: string }) =>
    http.post<Opportunity>(`/crm/opportunities/${v.id}/stage`, { stage: v.stage, note: v.note, rowVersion: v.rowVersion }));
export type OpportunityInterest = { id: number; opportunityId: number; propertyId: number; propertyCode: string | null; salesStatus: string | null;
  interestLevel: string; note: string | null; createdAt: string };
export function useOpportunityInterests(id: number, enabled: boolean) {
  return useQuery({ queryKey: ['crm', 'opportunity-interests', id], enabled,
    queryFn: ({ signal }) => http.get<OpportunityInterest[]>(`/crm/opportunities/${id}/interests`, undefined, signal) });
}
export const useAddOpportunityInterest = (id: number) =>
  useCrmMutation((v: { propertyId: number; interestLevel?: string; note?: string | null }) => http.post<OpportunityInterest[]>(`/crm/opportunities/${id}/interests`, v));
export const useRemoveOpportunityInterest = (id: number) =>
  useCrmMutation((interestId: number) => http.del<OpportunityInterest[]>(`/crm/opportunities/${id}/interests/${interestId}`));
/** ADR-116: who owns the customer (crm.customer.reassign; reason required, audited). */
export const useSetCustomerOwner = (id: number) =>
  useCrmMutation((v: { ownerUserId: number; ownerAgencyPartnerId?: number | null; protectedUntil?: string | null; reason: string; rowVersion: string }) =>
    http.post<{ customerId: number; ownerUserId: number | null; ownerAgencyPartnerId: number | null; protectedUntil: string | null; rowVersion: string }>(
      `/crm/customers/${id}/owner`, v));
