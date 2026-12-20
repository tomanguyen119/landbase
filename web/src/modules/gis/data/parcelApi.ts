import { useQuery } from '@tanstack/react-query';
import { http } from '../../../platform/http/client';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';
import { useCan } from '../../../platform/permissions/useCan';

/**
 * Read-only access to EXISTING endpoints for the parcel information panel (ADR-110). A module never imports another module's code (08 §8.1),
 * so these call the same GET endpoints the land / project / legal / document / audit screens use – no new API, nothing written.
 * Every query runs only when the user holds the permission the server will check anyway.
 */
export type GisParcel = {
  id: number; parcelCode: string; parcelName: string; projectId: number | null; province: string; district: string | null; ward: string | null;
  address: string | null; mapSheetNo: string | null; parcelNo: string | null; areaM2: number; landUsePurpose: string; useTerm: string | null;
  certificateNo: string | null; certificateDocumentId: number | null; legalStatus: string; verifiedAt?: string | null; note?: string | null;
  statusReason: string | null; createdAt?: string;
};
export type GisProject = { id: number; projectCode: string; projectName: string; status: string; provinceName?: string | null; wardName?: string | null;
  address: string | null; landAreaM2: number | null };
export type GisLegalDocument = { id: number; typeName: string; documentNo: string; issuedBy: string; issuedDate: string; status: string; isExpired: boolean;
  masked: boolean };
export type GisInvestmentCase = { id: number; caseNo: string; title: string; status: string; parcels: { parcelId: number }[] };
export type GisDocument = { id: number; title: string; category: string; currentVersionNo: number };
export type GisAuditItem = { id: number; createdAt: string; action: string; userFullName: string | null; userName: string | null };
type Paged<T> = { items: T[]; total: number };

export const PARCEL_ENTITY = 'land.Parcel';
const useLe = () => useLegalEntityStore((s) => s.current);

/** Parcel register search by code, name, certificate number or recorded address (GET /land/parcels?q=). */
export function useParcelSearch(q: string) {
  const le = useLe();
  const can = useCan('land.parcel.view');
  const term = q.trim();
  return useQuery({
    queryKey: ['gis', 'parcel-search', le, term],
    queryFn: ({ signal }) => http.get<GisParcel[]>('/land/parcels', { q: term }, signal),
    enabled: can && term.length >= 2,
    staleTime: 30_000,
  });
}

export function useGisParcel(id: number | null) {
  const le = useLe();
  const can = useCan('land.parcel.view');
  return useQuery({ queryKey: ['gis', 'parcel', le, id], queryFn: ({ signal }) => http.get<GisParcel>(`/land/parcels/${id}`, undefined, signal),
    enabled: can && id !== null });
}

export function useGisProject(id: number | null) {
  const le = useLe();
  const can = useCan('prj.project.view');
  return { can, query: useQuery({ queryKey: ['gis', 'project', le, id], queryFn: ({ signal }) => http.get<GisProject>(`/prj/projects/${id}`, undefined, signal),
    enabled: can && id !== null }) };
}

/** Legal documents of the parcel's PROJECT (the legal register is kept per project / subdivision, not per parcel). */
export function useProjectLegalDocuments(projectId: number | null) {
  const le = useLe();
  const can = useCan('lgl.document.view');
  return { can, query: useQuery({ queryKey: ['gis', 'legal-docs', le, projectId],
    queryFn: ({ signal }) => http.get<Paged<GisLegalDocument>>('/lgl/legal-documents', { projectId: projectId ?? undefined, pageSize: 20 }, signal),
    enabled: can && projectId !== null }) };
}

/** Investment cases that list the parcel (GET /ivm/cases, filtered here). */
export function useParcelCases(parcelId: number | null) {
  const le = useLe();
  const can = useCan('ivm.case.view');
  return { can, query: useQuery({ queryKey: ['gis', 'cases', le],
    queryFn: ({ signal }) => http.get<GisInvestmentCase[]>('/ivm/cases', undefined, signal),
    select: (all: GisInvestmentCase[]) => all.filter((c) => c.parcels.some((p) => p.parcelId === parcelId)),
    enabled: can && parcelId !== null }) };
}

export function useGisDocument(id: number | null) {
  const can = useCan('doc.document.view');
  return { can, query: useQuery({ queryKey: ['gis', 'doc', id], queryFn: ({ signal }) => http.get<GisDocument>(`/doc/documents/${id}`, undefined, signal),
    enabled: can && id !== null }) };
}

/** Recorded changes of the parcel from the activity log (core.audit.view). */
export function useParcelHistory(parcelId: number | null) {
  const can = useCan('core.audit.view');
  return { can, query: useQuery({ queryKey: ['gis', 'history', parcelId],
    queryFn: ({ signal }) => http.get<Paged<GisAuditItem>>('/core/audit-log', { entityName: PARCEL_ENTITY, entityId: parcelId ?? undefined, page: 1, pageSize: 20 }, signal),
    enabled: can && parcelId !== null }) };
}

/** Signed, short-lived download link (the server audits it and refuses classes the user may not read). */
export async function openGisDocument(id: number) {
  const link = await http.get<{ url: string }>(`/doc/documents/${id}/download-url`);
  window.open(link.url, '_blank', 'noopener');
}
