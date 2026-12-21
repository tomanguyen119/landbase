import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Parcel = { id: number; parcelCode: string; parcelName: string; projectId: number | null; province: string; district: string | null; ward: string | null;
  address: string | null; mapSheetNo: string | null; parcelNo: string | null; areaM2: number; landUsePurpose: string; useTerm: string | null;
  certificateNo: string | null; certificateDocumentId: number | null; legalStatus: string; createdBy: number | null; statusReason: string | null; rowVersion: string;
  note?: string | null;
  /** Returned by the same endpoint (ParcelDto); optional so older fixtures still type-check. */
  verifiedBy?: number | null; verifiedAt?: string | null; createdAt?: string;
  /** ADR-093: optional codes of the administrative unit list beside the free-text names (which may still name an old district). */
  provinceCode?: string | null; communeCode?: string | null; addressCodeStatus?: 'NONE' | 'VALID' | 'INVALID' | null; addressCodeProblem?: string | null };
export type InvestmentCase = { id: number; caseNo: string; title: string; projectId: number | null; totalInvestment: number; expectedRevenue: number;
  expectedProfit: number; irrPct: number | null; paybackMonths: number | null; assumptions: string | null; feasibilityDocumentId: number | null; status: string;
  createdBy: number | null; statusReason: string | null; rowVersion: string; parcels: { parcelId: number; parcelCode: string; legalStatus: string }[] };

const useLe = () => useLegalEntityStore((s) => s.current);

export function useParcels(params: { legalStatus?: string; q?: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['land', 'parcels', le, params], queryFn: ({ signal }) => http.get<Parcel[]>('/land/parcels', params, signal) });
}
export function useCases(status?: string) {
  const le = useLe();
  return useQuery({ queryKey: ['land', 'cases', le, status], queryFn: ({ signal }) => http.get<InvestmentCase[]>('/ivm/cases', { status }, signal) });
}
function useLandMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['land'] }) });
}
export const useCreateParcel = () => useLandMutation((v: Record<string, unknown>) => http.post<Parcel>('/land/parcels', v));
/** ADR-104: edit a parcel (land.parcel.manage); changed legal data of a verified parcel sends it back to UNVERIFIED (server rule). */
export const useUpdateParcel = () => useLandMutation((v: { id: number; body: Record<string, unknown> }) => http.put<Parcel>(`/land/parcels/${v.id}`, v.body));
export const useParcelAction = () =>
  useLandMutation((v: { id: number; action: 'verify' | 'dispute'; rowVersion: string; reason?: string }) =>
    http.post<Parcel>(`/land/parcels/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useCreateCase = () => useLandMutation((v: Record<string, unknown>) => http.post<InvestmentCase>('/ivm/cases', v));
/** ADR-104: edit a draft investment case (ivm.case.manage); submitted / approved cases are locked by the server (IVM_CASE_LOCKED). */
export const useUpdateCase = () => useLandMutation((v: { id: number; body: Record<string, unknown> }) => http.put<InvestmentCase>(`/ivm/cases/${v.id}`, v.body));
export const useCaseAction = () =>
  useLandMutation((v: { id: number; action: 'submit' | 'cancel'; rowVersion: string; reason?: string }) =>
    http.post<InvestmentCase>(`/ivm/cases/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));

/** A02 / ADR-113: link an approved case (no project yet) to the project it led to – once; the approved figures do not change. */
export const useLinkCaseProject = () =>
  useLandMutation((v: { id: number; projectId: number; rowVersion: string }) =>
    http.post<InvestmentCase>(`/ivm/cases/${v.id}/link-project`, { projectId: v.projectId, rowVersion: v.rowVersion }));
/** The link is offered for an approved case without a project, to someone who manages cases. */
export const canLinkProject = (c: Pick<InvestmentCase, 'status' | 'projectId'>, canManage: boolean) => canManage && c.status === 'APPROVED' && c.projectId === null;

/** Verification is offered to someone other than the author (the server checks again). */
export function parcelActions(p: Pick<Parcel, 'legalStatus' | 'createdBy'>, me: number | undefined, canVerify: boolean): ('verify' | 'dispute')[] {
  if (!canVerify) return [];
  const a: ('verify' | 'dispute')[] = [];
  if (p.legalStatus !== 'VERIFIED' && p.createdBy !== me) a.push('verify');
  if (p.legalStatus !== 'DISPUTED') a.push('dispute');
  return a;
}
export function caseActions(status: string, canManage: boolean): ('submit' | 'cancel')[] {
  if (!canManage) return [];
  return status === 'DRAFT' ? ['submit', 'cancel'] : status === 'PENDING_APPROVAL' ? ['cancel'] : [];
}
/** Money typed in billions of đồng ("1.200" → 1 200 000 000 000). */
export const billions = (s: string) => Math.round((Number(s.replace(/\s/g, '').replace(/\./g, '').replace(',', '.')) || 0) * 1_000_000_000);
