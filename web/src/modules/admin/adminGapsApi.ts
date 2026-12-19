import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** ADR-103: edit a legal entity; read-only activity log. */
export type LegalEntityDetail = { id: number; legalEntityCode: string; legalName: string; shortName: string | null; taxCode: string | null;
  enterpriseRegNo: string | null; registeredAddress: string | null; legalRepName: string | null; legalRepTitle: string | null; entityType: string;
  isDeveloper: boolean; hasForeignInvestment: boolean; baseCurrencyCode: string; accountingRegime: string; status: string; rowVersion: string };

export type LegalEntityForm = { legalName: string; shortName: string; taxCode: string; enterpriseRegNo: string; registeredAddress: string;
  legalRepName: string; legalRepTitle: string; entityType: string; isDeveloper: boolean; hasForeignInvestment: boolean };

export const LEGAL_ENTITY_TYPES = ['HOLDING', 'PROJECT_COMPANY', 'DISTRIBUTION', 'OPERATIONS', 'CONSTRUCTION', 'OTHER'] as const;

export const toLegalEntityForm = (d: LegalEntityDetail): LegalEntityForm => ({
  legalName: d.legalName, shortName: d.shortName ?? '', taxCode: d.taxCode ?? '', enterpriseRegNo: d.enterpriseRegNo ?? '',
  registeredAddress: d.registeredAddress ?? '', legalRepName: d.legalRepName ?? '', legalRepTitle: d.legalRepTitle ?? '', entityType: d.entityType,
  isDeveloper: d.isDeveloper, hasForeignInvestment: d.hasForeignInvestment,
});

/** Body of PUT /core/legal-entities/{id}: trimmed, empty text becomes null (cleared). */
export const toLegalEntityUpdate = (f: LegalEntityForm, rowVersion: string) => {
  const opt = (s: string) => (s.trim() === '' ? null : s.trim());
  return { legalName: f.legalName.trim(), shortName: opt(f.shortName), taxCode: opt(f.taxCode), enterpriseRegNo: opt(f.enterpriseRegNo),
    registeredAddress: opt(f.registeredAddress), legalRepName: opt(f.legalRepName), legalRepTitle: opt(f.legalRepTitle), entityType: f.entityType,
    isDeveloper: f.isDeveloper, hasForeignInvestment: f.hasForeignInvestment, rowVersion };
};

export const useLegalEntityDetail = (id: number | null) =>
  useQuery({ queryKey: ['admin', 'le', id], queryFn: ({ signal }) => http.get<LegalEntityDetail>(`/core/legal-entities/${id}`, undefined, signal),
    enabled: id != null });

export function useUpdateLegalEntity() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number; form: LegalEntityForm; rowVersion: string }) =>
      http.put<LegalEntityDetail>(`/core/legal-entities/${v.id}`, toLegalEntityUpdate(v.form, v.rowVersion)),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['admin'] }),
  });
}

export type AuditLogItem = { id: number; createdAt: string; userId: number | null; userName: string | null; userFullName: string | null; action: string;
  entityName: string; entityId: number | null; legalEntityId: number | null; hasBefore: boolean; hasAfter: boolean; correlationId: string | null };
export type AuditChange = { field: string; before: unknown; after: unknown };
export type AuditLogDetail = { entry: AuditLogItem; before: unknown; after: unknown; changes: AuditChange[] };
export type AuditLogFilter = { from?: string; to?: string; userId?: number; entityName?: string; entityId?: number; action?: string; page: number;
  pageSize: number };
export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export const useAuditLog = (f: AuditLogFilter) =>
  useQuery({ queryKey: ['auditLog', f], queryFn: ({ signal }) => http.get<Paged<AuditLogItem>>('/core/audit-log', f, signal) });
export const useAuditEntry = (id: number | null) =>
  useQuery({ queryKey: ['auditLog', 'entry', id], queryFn: ({ signal }) => http.get<AuditLogDetail>(`/core/audit-log/${id}`, undefined, signal),
    enabled: id != null });

/** A JSON value as one line of text for the before/after columns (null → "–"). */
export function showValue(v: unknown): string {
  if (v === null || v === undefined) return '–';
  if (typeof v === 'string') return v;
  if (typeof v === 'boolean') return v ? 'Có' : 'Không';
  return JSON.stringify(v);
}
