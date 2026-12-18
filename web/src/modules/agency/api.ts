import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type Partner = {
  id: number; partnerCode: string; partnerName: string; taxCode: string; address: string | null; representative: string | null; contactPhone: string | null;
  contactEmail: string | null; status: string; activatedBy: number | null; activatedAt: string | null; statusReason: string | null; createdBy: number | null;
  createdAt: string; activeContracts: number; rowVersion: string;
};
export type Allocation = {
  id: number; subdivisionId: number | null; subdivisionCode: string | null; propertyId: number | null; propertyCode: string | null; isExclusive: boolean;
  validFrom: string; validTo: string | null; status: string; revokeReason: string | null;
};
export type AgencyContract = {
  id: number; contractNo: string; partnerId: number; partnerCode: string; partnerName: string; projectId: number; validFrom: string; validTo: string;
  signedDocumentId: number | null; commissionTermsJson: string; maxActiveHolds: number | null; note: string | null; status: string; approvedBy: number | null;
  approvedAt: string | null; statusReason: string | null; createdBy: number | null; rowVersion: string; allocations: Allocation[];
};
export type CommissionTerms = { basis: string; ratePct?: number | null; fixedAmountPerUnit?: number | null; paymentCondition: string; contractClause?: string | null };

export const PARTNER_STATUSES = ['DRAFT', 'ACTIVE', 'SUSPENDED', 'TERMINATED'] as const;
export const CONTRACT_STATUSES = ['DRAFT', 'PENDING_APPROVAL', 'ACTIVE', 'SUSPENDED', 'EXPIRED', 'TERMINATED', 'CANCELLED'] as const;
export const BASES = ['NET_EX_VAT', 'LIST_EX_VAT', 'NET_INC_VAT', 'OTHER'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);

export function usePartners(params: { status?: string; q?: string; page?: number }, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['agy', 'partners', le, params], enabled,
    queryFn: ({ signal }) => http.get<Paged<Partner>>('/agy/partners', params, signal) });
}
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['agy', 'projects', le], queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal) });
}
export function useContracts(params: { status?: string; partnerId?: number; page?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['agy', 'contracts', le, params], queryFn: ({ signal }) => http.get<Paged<AgencyContract>>('/agy/contracts', params, signal) });
}
export function useContract(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['agy', 'contract', le, id], queryFn: ({ signal }) => http.get<AgencyContract>(`/agy/contracts/${id}`, undefined, signal) });
}

function useAgyMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => { for (const k of ['agy', 'sal']) void qc.invalidateQueries({ queryKey: [k] }); } });
}

export type PartnerInput = { partnerCode: string; partnerName: string; taxCode: string; address?: string; representative?: string; contactPhone?: string;
  contactEmail?: string };
export const useCreatePartner = () => useAgyMutation((v: PartnerInput) => http.post<Partner>('/agy/partners', v));
export const usePartnerAction = () =>
  useAgyMutation((v: { id: number; action: 'activate' | 'suspend' | 'terminate'; rowVersion: string; reason?: string }) =>
    http.post<Partner>(`/agy/partners/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export type ContractInput = { partnerId: number; projectId: number; validFrom: string; validTo: string; signedDocumentId?: number;
  commissionTerms: CommissionTerms; maxActiveHolds?: number; note?: string };
export const useCreateContract = () => useAgyMutation((v: ContractInput) => http.post<AgencyContract>('/agy/contracts', v));
export const useUpdateContract = () =>
  useAgyMutation((v: { id: number; body: ContractInput & { rowVersion: string } }) => http.put<AgencyContract>(`/agy/contracts/${v.id}`, v.body));
export type ContractAction = 'submit' | 'cancel' | 'suspend' | 'resume' | 'terminate';
export const useContractAction = () =>
  useAgyMutation((v: { id: number; action: ContractAction; rowVersion: string; reason?: string }) =>
    http.post<AgencyContract>(`/agy/contracts/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useAllocate = () =>
  useAgyMutation((v: { id: number; propertyId?: number; subdivisionId?: number; isExclusive: boolean; validTo?: string }) =>
    http.post<AgencyContract>(`/agy/contracts/${v.id}/allocations`, v));
export const useRevoke = () =>
  useAgyMutation((v: { allocationId: number; reason: string }) => http.post<AgencyContract>(`/agy/allocations/${v.allocationId}/revoke`, { reason: v.reason }));

/** Steps a contract offers on screen; approval happens in the approval inbox (workflow AGENCY_CONTRACT). */
export function contractActions(status: string, manage: boolean, approve: boolean): ContractAction[] {
  const out: ContractAction[] = [];
  if (manage && status === 'DRAFT') out.push('submit');
  if (manage && (status === 'DRAFT' || status === 'PENDING_APPROVAL')) out.push('cancel');
  if (approve && status === 'ACTIVE') out.push('suspend');
  if (approve && status === 'SUSPENDED') out.push('resume');
  if (approve && (status === 'ACTIVE' || status === 'SUSPENDED')) out.push('terminate');
  return out;
}

export function parseTerms(json: string): CommissionTerms | null {
  try { return JSON.parse(json) as CommissionTerms; } catch { return null; }
}
