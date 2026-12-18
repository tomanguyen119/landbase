import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type ProjectOption = { id: number; projectCode: string; projectName: string };

export type CustomerListItem = {
  id: number; customerCode: string; customerType: string; fullName: string; phoneMasked: string | null; idNumberMasked: string | null;
  segmentCode: string | null; status: string; createdAt: string;
};
export type Identity = { id: number; idType: string; idNumberMasked: string; issuedDate: string | null; issuedPlace: string | null; expiryDate: string | null; isPrimary: boolean; verifiedAt: string | null };
export type ContactPoint = { id: number; channel: string; addressType: string | null; valueMasked: string; isPrimary: boolean; isVerified: boolean; isActive: boolean };
export type Customer = {
  id: number; customerCode: string; customerType: string; fullName: string; dateOfBirthMasked: string | null; gender: string | null;
  nationalityCode: string | null; isForeigner: boolean; taxCode: string | null; ownerUserId: number | null; segmentCode: string | null;
  sourceChannel: string | null; status: string; legalEntityIds: number[]; identities: Identity[]; contactPoints: ContactPoint[]; createdAt: string;
  rowVersion: string;
};
export type Consent = {
  id: number; purposeCode: string; policyVersion: string; granted: boolean; channel: string; evidenceDocumentId: number | null; grantedAt: string;
  withdrawnAt: string | null; withdrawnChannel: string | null;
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
};
export type Activity = {
  id: number; customerId: number | null; leadId: number | null; opportunityId: number | null; activityType: string; subject: string; content: string | null;
  dueAt: string | null; doneAt: string | null; ownerUserId: number; outcomeCode: string | null; source: string; createdAt: string;
};
export type Lead = LeadListItem & {
  customerId: number | null; interest: unknown; note: string | null; statusReason: string | null; duplicateOfLeadId: number | null; assignedAt: string | null;
  firstContactedAt: string | null; externalSource: string | null; externalRef: string | null; rowVersion: string; activities: Activity[];
};
export type CreateLead = { projectId?: number | null; fullName: string; phone?: string; email?: string; sourceChannel: string; note?: string; allowDuplicate?: boolean;
  campaignId?: number };

export const SOURCE_CHANNELS = ['WEBSITE', 'FACEBOOK', 'ZALO', 'GOOGLE', 'TIKTOK', 'EVENT', 'REFERRAL', 'AGENCY', 'WALK_IN', 'HOTLINE', 'OTHER'] as const;
export const ACTIVITY_TYPES = ['CALL', 'MEETING', 'SITE_VISIT', 'ZALO', 'EMAIL', 'SMS', 'NOTE', 'TASK'] as const;
export const CONSENT_CHANNELS = ['WEB_FORM', 'PAPER', 'APP', 'CALL_RECORDED', 'OTHER'] as const;
/** Transitions a person may ask for (03 §3.12); the server checks them again. */
export const LEAD_NEXT: Record<string, string[]> = {
  NEW: ['LOST'], CONTACTING: ['QUALIFIED', 'UNQUALIFIED', 'LOST'], QUALIFIED: ['LOST'], UNQUALIFIED: ['CONTACTING'], LOST: ['CONTACTING'],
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

export function useLead(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['crm', 'lead', le, id], queryFn: ({ signal }) => http.get<Lead>(`/crm/leads/${id}`, undefined, signal) });
}

export const useCreateLead = () => useCrmMutation((v: CreateLead) => http.post<Lead>('/crm/leads', v));
export const useAssignLead = (id: number) => useCrmMutation((v: { assignedUserId: number; rowVersion: string }) => http.post<Lead>(`/crm/leads/${id}/assign`, v));
export const useLeadStatus = (id: number) =>
  useCrmMutation((v: { status: string; reason?: string | null; rowVersion: string }) => http.post<Lead>(`/crm/leads/${id}/status`, v));
export const useConvertLead = (id: number) =>
  useCrmMutation((v: { customerId?: number; customer?: Partial<CreateCustomer>; createOpportunity?: boolean; expectedValue?: number | null; rowVersion: string }) =>
    http.post<{ leadId: number; customerId: number; opportunityId: number | null }>(`/crm/leads/${id}/convert`, v));
export const useCreateActivity = () =>
  useCrmMutation((v: { leadId?: number; customerId?: number; activityType: string; subject: string; content?: string | null; done?: boolean }) =>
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
  expectedValue: number | null; expectedCloseDate: string | null; createdAt: string };
export function useOpportunities(customerId: number, enabled: boolean) {
  return useQuery({ queryKey: ['crm', 'opportunities', customerId], enabled,
    queryFn: ({ signal }) => http.get<Opportunity[]>('/crm/opportunities', { customerId }, signal) });
}
