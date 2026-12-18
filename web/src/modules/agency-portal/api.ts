import { useQuery } from '@tanstack/react-query';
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
