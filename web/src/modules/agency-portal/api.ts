import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { Line, Statement } from '../../domain-ui/CommissionLines';
import { http } from '../../platform/http/client';

/** Agency portal API (ADR-044): the signed-in agency's own contracts, allocated units and deals; the server filters by the partner. */
export type AgencyContract = { id: number; contractNo: string; projectId: number; validFrom: string; validTo: string; maxActiveHolds: number | null;
  status: string; inForce: boolean };
export type AgencyUnit = { propertyId: number; propertyCode: string; projectId: number; subdivisionId: number; salesStatus: string; available: boolean;
  contractNo: string; isExclusive: boolean };
export type AgencyDeal = { id: number; transactionNo: string; projectId: number; propertyId: number; propertyCode: string | null; primaryCustomerId: number;
  customerName: string | null; status: string; isActive: boolean; statusChangedAt: string; createdAt: string };

const get = <T,>(path: string) => ({ signal }: { signal: AbortSignal }) => http.get<T>(`/agency/me${path}`, undefined, signal);
export const useAgencyContracts = () => useQuery({ queryKey: ['agency-portal', 'contracts'], queryFn: get<AgencyContract[]>('/contracts') });
export const useAgencyUnits = () => useQuery({ queryKey: ['agency-portal', 'units'], queryFn: get<AgencyUnit[]>('/units') });
export const useAgencyDeals = () => useQuery({ queryKey: ['agency-portal', 'deals'], queryFn: get<AgencyDeal[]>('/transactions') });

/** Units to show: available first, then by code; optionally only the available ones. */
export function sortUnits(units: AgencyUnit[], onlyAvailable: boolean): AgencyUnit[] {
  return units.filter((u) => !onlyAvailable || u.available)
    .sort((a, b) => Number(b.available) - Number(a.available) || a.propertyCode.localeCompare(b.propertyCode));
}

/** Agency portal (own data only; the server filters by the signed-in partner). */
export const useMyLines = () => useQuery({ queryKey: ['agency-portal', 'commission', 'lines'],
  queryFn: ({ signal }) => http.get<Line[]>('/agency/me/commission/lines', undefined, signal) });
export const useMyStatements = () => useQuery({ queryKey: ['agency-portal', 'commission', 'statements'],
  queryFn: ({ signal }) => http.get<Statement[]>('/agency/me/commission/statements', undefined, signal) });
export function useMyStatement(id: number | null) {
  return useQuery({ queryKey: ['agency-portal', 'commission', 'statement', id], enabled: id !== null,
    queryFn: ({ signal }) => http.get<Statement>(`/agency/me/commission/statements/${id}`, undefined, signal) });
}
export function useRespond() {
  const qc = useQueryClient();
  return useMutation({ mutationFn: (v: { id: number; action: 'confirm' | 'dispute'; note?: string }) =>
    http.post<Statement>(`/agency/me/commission/statements/${v.id}/${v.action}`, { note: v.note }),
  onSuccess: () => void qc.invalidateQueries({ queryKey: ['agency-portal', 'commission'] }) });
}

