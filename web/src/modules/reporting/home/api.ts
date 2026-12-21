import { useQuery } from '@tanstack/react-query';
import { http } from '../../../platform/http/client';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';

/**
 * Read-only fetchers of the executive home (wave 2, Agent 06). They call the SAME endpoints, with the same parameters, as the owning modules
 * (an import of another module is not allowed – architecture.test.ts) and only aggregate what the server returns: no number is invented.
 */
const useLe = () => useLegalEntityStore((s) => s.current);

/** The fields of GET /land/parcels the home needs (the list is not paged: every parcel the viewer may see, ADR-035). */
export type ParcelLite = { id: number; parcelCode: string; province: string; areaM2: number; legalStatus: string; landUsePurpose: string };
export function useParcelPortfolio(enabled: boolean) {
  const le = useLe();
  // Same key and request as the land register's unfiltered list (modules/land/api.ts useParcels({})), so the cache is shared.
  return useQuery({ queryKey: ['land', 'parcels', le, {}], enabled, queryFn: ({ signal }) => http.get<ParcelLite[]>('/land/parcels', {}, signal) });
}

export type InboxTask = { taskId: number; instanceId: number; documentType: string; documentNo: string | null; title: string; amount: number | null;
  stepName: string; dueAt: string | null; submittedAt: string; isOverdue: boolean };
/** The first page of the viewer's approval inbox (GET /wf/tasks?box=inbox) – the total is the server's count. */
export function useApprovalInbox() {
  const le = useLe();
  return useQuery({ queryKey: ['wf', 'tasks', le, 'inbox', 'home'], staleTime: 30_000,
    queryFn: ({ signal }) => http.get<{ items: InboxTask[]; total: number }>('/wf/tasks', { box: 'inbox', page: 1, pageSize: 5 }, signal) });
}

export type HomeNotification = { id: number; category: string; title: string; body: string | null; createdAt: string; readAt: string | null };
/** The notification list of the bell (same key and request, so the cache and its live refresh are shared). */
export function useNotificationsPreview() {
  return useQuery({ queryKey: ['me', 'notifications'], staleTime: 60_000,
    queryFn: ({ signal }) => http.get<{ items: HomeNotification[]; unread: number }>('/me/notifications', { take: 30 }, signal) });
}

export type Bucket = { key: string; count: number; area: number };
export type PortfolioSummary = { count: number; totalArea: number; byLegalStatus: Bucket[]; byProvince: Bucket[] };

/** Sums the parcels the server returned: count, total area (m²), and the split by legal status and by province (largest area first). */
export function summarizeParcels(parcels: ParcelLite[]): PortfolioSummary {
  const group = (key: (p: ParcelLite) => string) => {
    const m = new Map<string, Bucket>();
    for (const p of parcels) {
      const k = key(p) || '—';
      const b = m.get(k) ?? { key: k, count: 0, area: 0 };
      b.count += 1;
      b.area += Number(p.areaM2) || 0;
      m.set(k, b);
    }
    return [...m.values()].sort((a, b) => b.area - a.area || a.key.localeCompare(b.key, 'vi'));
  };
  return {
    count: parcels.length,
    totalArea: parcels.reduce((a, p) => a + (Number(p.areaM2) || 0), 0),
    byLegalStatus: group((p) => p.legalStatus),
    byProvince: group((p) => p.province?.trim() ?? ''),
  };
}

/** At most `max` buckets: the largest `max - 1` plus one "other" bucket summing the rest (no chart slot is cycled – ADR-077). */
export function foldBuckets(buckets: Bucket[], max: number, otherKey: string): Bucket[] {
  if (buckets.length <= max) return buckets;
  const rest = buckets.slice(max - 1);
  return [...buckets.slice(0, max - 1), { key: otherKey, count: rest.reduce((a, b) => a + b.count, 0), area: rest.reduce((a, b) => a + b.area, 0) }];
}

/** Projects per status, in the server's lifecycle order; unknown statuses last. */
export const PROJECT_STATUS_ORDER = ['PLANNING', 'PRE_DEVELOPMENT', 'UNDER_CONSTRUCTION', 'SELLING', 'HANDING_OVER', 'COMPLETED', 'SUSPENDED', 'CANCELLED'];
export function countByStatus(items: { status?: string | null }[]): { status: string; count: number }[] {
  const m = new Map<string, number>();
  for (const p of items) if (p.status) m.set(p.status, (m.get(p.status) ?? 0) + 1);
  const rank = (s: string) => { const i = PROJECT_STATUS_ORDER.indexOf(s); return i < 0 ? 99 : i; };
  return [...m.entries()].map(([status, count]) => ({ status, count })).sort((a, b) => rank(a.status) - rank(b.status) || a.status.localeCompare(b.status));
}

// ---------------------------------------------------------------- LD-055: KPI set by enterprise type (homeKpis.ts)

/** The parts of GET /lgl/risk-dashboard the home shows (lgl.risk.view, ADR-115) – same request as the legal risk page's default (30 days). */
export type LegalRiskSummary = { asOf: string; withinDays: number; high: number; medium: number; low: number;
  projects: { projectId: number; gatesOpen: number; gatesAboveDossier: number; pendingDecisions: number }[] };
export function useLegalRiskSummary(enabled: boolean) {
  const le = useLe();
  return useQuery({ queryKey: ['lgl', 'risk', le, null, 30], enabled,
    queryFn: ({ signal }) => http.get<LegalRiskSummary>('/lgl/risk-dashboard', { withinDays: 30 }, signal) });
}
/** Sales gates per project, added up over the projects the server returned (the legal risk page lists the same numbers per project). */
export function sumGates(projects: LegalRiskSummary['projects']) {
  return projects.reduce((a, p) => ({ open: a.open + (p.gatesOpen || 0), aboveDossier: a.aboveDossier + (p.gatesAboveDossier || 0),
    pendingDecisions: a.pendingDecisions + (p.pendingDecisions || 0) }), { open: 0, aboveDossier: 0, pendingDecisions: 0 });
}

/** The server's total of a paged list, asking for one row only (the count is the server's, nothing is summed here). */
type Total = { total: number };
/** GET /ast/assets?status=ACTIVE (ast.asset.view): assets in use. */
export function useActiveAssetCount(enabled: boolean) {
  const le = useLe();
  return useQuery({ queryKey: ['ast', 'assets', le, { status: 'ACTIVE', pageSize: 1 }], enabled,
    queryFn: ({ signal }) => http.get<Total>('/ast/assets', { status: 'ACTIVE', pageSize: 1 }, signal).then((r) => r.total) });
}
/** GET /cs/tickets?category=MAINTENANCE (cs.ticket.view): new maintenance requests and open ones past their SLA (server's `overdue`). */
export function useMaintenanceTicketCount(params: { status: 'NEW' } | { overdue: true }, enabled: boolean) {
  const le = useLe();
  const p = { category: 'MAINTENANCE', ...params, pageSize: 1 };
  return useQuery({ queryKey: ['cs', 'tickets', le, p], enabled,
    queryFn: ({ signal }) => http.get<Total>('/cs/tickets', p, signal).then((r) => r.total) });
}
