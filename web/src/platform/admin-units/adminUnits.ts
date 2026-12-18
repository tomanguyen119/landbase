import { useQuery } from '@tanstack/react-query';
import { http } from '../http/client';

/**
 * Vietnamese administrative units (ADR-093): national reference data, two tiers since 01/7/2025 – province (TINH, THANH_PHO_TRUNG_UONG) and
 * commune (XA, PHUONG, DAC_KHU). Readable by every signed-in user; versions follow the effective date, so a code that is no longer in force is
 * shown as "mã cũ / không hợp lệ" on old records and must be re-picked when the record is edited.
 */
export type AdminUnit = {
  level: 'PROVINCE' | 'COMMUNE'; code: string; name: string; fullName: string; unitType: string; parentCode: string | null;
  effectiveFrom: string; effectiveTo: string | null; isCurrent: boolean;
};

export type AddressCodeStatus = 'NONE' | 'VALID' | 'INVALID';

export function useProvinces() {
  return useQuery({
    queryKey: ['admin-units', 'provinces'],
    queryFn: ({ signal }) => http.get<AdminUnit[]>('/core/admin-units/provinces', undefined, signal),
    staleTime: 10 * 60_000,
  });
}

export function useCommunes(provinceCode: string) {
  return useQuery({
    queryKey: ['admin-units', 'communes', provinceCode],
    queryFn: ({ signal }) => http.get<AdminUnit[]>(`/core/admin-units/provinces/${encodeURIComponent(provinceCode)}/communes`, undefined, signal),
    staleTime: 10 * 60_000,
    enabled: provinceCode.trim() !== '',
  });
}

/** Lower case without accents (đ → d), single spaces – for searching "tan hiep" in "Phường Tân Hiệp". */
export function foldVi(s: string): string {
  return s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[đĐ]/g, 'd').toLowerCase().replace(/\s+/g, ' ').trim();
}

/** Units whose code starts with the query or whose full name contains it (accents ignored). */
export function filterUnits(units: readonly AdminUnit[] | undefined, query: string): AdminUnit[] {
  const q = foldVi(query);
  if (!q) return [...(units ?? [])];
  return (units ?? []).filter((u) => u.code.startsWith(q) || foldVi(u.fullName).includes(q));
}
