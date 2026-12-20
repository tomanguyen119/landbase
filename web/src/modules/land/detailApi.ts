import { useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { useCan } from '../../platform/permissions/useCan';

/**
 * Read-only lookups for the parcel quick view and the land bank overview (wave 2 UI). They call EXISTING GET endpoints only – the same ones the
 * project, document and activity-log screens use – and run only when the user holds the permission the server checks anyway. No new API.
 * (The GIS module has its own copy: a module never imports another module's code.)
 */
export type ProjectRef = { id: number; projectCode: string; projectName: string };
export type DocumentRef = { id: number; title: string };
export type AuditItem = { id: number; createdAt: string; action: string; userFullName: string | null; userName: string | null };
type Paged<T> = { items: T[]; total: number };

export const PARCEL_ENTITY = 'land.Parcel';
const useLe = () => useLegalEntityStore((s) => s.current);

/** Project codes / names for the parcel list (GET /prj/projects, prj.project.view). Without the permission the list shows the project id only. */
export function useProjectNames() {
  const le = useLe();
  const can = useCan('prj.project.view');
  const query = useQuery({ queryKey: ['land', 'project-names', le], enabled: can, staleTime: 60_000,
    queryFn: ({ signal }) => http.get<{ items: ProjectRef[] }>('/prj/projects', { pageSize: 200 }, signal) });
  const byId = new Map((query.data?.items ?? []).map((p) => [p.id, p] as const));
  return { can, byId };
}

/** Recorded changes of one parcel from the activity log (core.audit.view). */
export function useParcelHistory(parcelId: number | null) {
  const can = useCan('core.audit.view');
  return { can, query: useQuery({ queryKey: ['land', 'history', parcelId], enabled: can && parcelId !== null,
    queryFn: ({ signal }) => http.get<Paged<AuditItem>>('/core/audit-log', { entityName: PARCEL_ENTITY, entityId: parcelId ?? undefined, page: 1, pageSize: 20 }, signal) }) };
}

/** The certificate document attached to the parcel (doc.document.view). */
export function useCertificateDocument(id: number | null) {
  const can = useCan('doc.document.view');
  return { can, query: useQuery({ queryKey: ['land', 'doc', id], enabled: can && id !== null,
    queryFn: ({ signal }) => http.get<DocumentRef>(`/doc/documents/${id}`, undefined, signal) }) };
}

/** Signed, short-lived download link (the server audits it and refuses classes the user may not read). */
export async function openDocument(id: number) {
  const link = await http.get<{ url: string }>(`/doc/documents/${id}/download-url`);
  window.open(link.url, '_blank', 'noopener');
}

/** Investment cases (GET /ivm/cases, ivm.case.view) – shared by the parcel quick view and the land bank overview. */
export function useCaseLinks() {
  const le = useLe();
  const can = useCan('ivm.case.view');
  return { can, query: useQuery({ queryKey: ['land', 'cases', le, undefined], enabled: can,
    queryFn: ({ signal }) => http.get<CaseLink[]>('/ivm/cases', { status: undefined }, signal) }) };
}
export type CaseLink = { id: number; caseNo: string; title: string; status: string; parcels: { parcelId: number }[] };

/** Link to the map workspace for one parcel. MapWorkspacePage does not read the parameter yet (integrator follow-up); /app/map still opens. */
export const mapLinkFor = (parcelCode: string) => `/app/map?parcel=${encodeURIComponent(parcelCode)}`;
