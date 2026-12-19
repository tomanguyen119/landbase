import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuthStore } from '../../../platform/auth/authStore';
import { API_BASE, http, refreshAccessToken } from '../../../platform/http/client';
import { HttpError, type ApiEnvelope } from '../../../platform/http/errors';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';
import type { Definition, StudioQuery, StudioResult } from '../studio';
import type { TargetComparison } from '../targets/api';

/** Dynamic dashboards (ADR-077). Widget data always comes from the server, computed with the viewer's own permissions and scope. */
export type WidgetType = 'KPI' | 'BAR' | 'LINE' | 'PIE' | 'TABLE';
export const WIDGET_TYPES: WidgetType[] = ['KPI', 'BAR', 'LINE', 'PIE', 'TABLE'];
export type DashFilterKind = 'DATE' | 'PROJECT' | 'LEGAL_ENTITY';
export type Visual = { x: string | null; series: string | null; measures: string[]; orientation: 'VERTICAL' | 'HORIZONTAL'; stacked: boolean;
  area: boolean; donut: boolean; goodWhen: 'UP' | 'DOWN'; dateColumn: string | null; comparePrevious?: boolean;
  /** ADR-102: dictionary metric whose approved target this KPI is compared with. */
  targetMetric?: string | null };
export type Widget = { id: number; title: string; type: WidgetType; savedReportId: number | null; savedReportName: string | null;
  dataset: string | null; datasetName: string | null; definition: Definition | null; visual: Visual | null; x: number; y: number; w: number; h: number;
  accessible: boolean; filters: DashFilterKind[] };
/** ADR-096 (BQ-170): private, shared with chosen people / roles / departments, or with everyone who may read the datasets. */
export type DashboardVisibility = 'PRIVATE' | 'SHARED_TARGETED' | 'SHARED_ALL';
export const DASHBOARD_VISIBILITIES: DashboardVisibility[] = ['PRIVATE', 'SHARED_TARGETED', 'SHARED_ALL'];
export type DashboardShare = { targetType: 'USER' | 'ROLE' | 'DEPARTMENT'; targetId: number; name?: string | null };
export type ShareTargets = { roles: { id: number; code: string; name: string }[]; departments: { id: number; code: string; name: string }[] };
export type DashboardSummary = { id: number; name: string; description: string | null; visibility: DashboardVisibility; ownerUserId: number;
  ownerName: string | null; isOwner: boolean; isHome: boolean; widgetCount: number; templateCode: string | null; createdAt: string; updatedAt: string | null };
export type DashboardDetail = Omit<DashboardSummary, 'widgetCount'> & { sourceDashboardId: number | null; rowVersion: string; widgets: Widget[];
  shares?: DashboardShare[] };
export type DashboardTemplate = { code: string; name: string; description: string; widgetCount: number; availableWidgetCount: number; datasets: string[] };
/** KPI vs the previous period of the same length (ADR-084), computed on the server with the viewer's scope; only with a from–to date range. */
export type Comparison = { status: 'OK' | 'NO_DATE_RANGE' | 'NOT_APPLICABLE'; from: string | null; to: string | null; previousFrom: string | null;
  previousTo: string | null; current: number | null; previous: number | null; changePercent: number | null };
export type WidgetData = { result: StudioResult; visual: Visual; appliedFilters: DashFilterKind[]; ignoredFilters: DashFilterKind[];
  comparison?: Comparison | null; target?: TargetComparison | null };
export type DashFilter = { from?: string; to?: string; projectId?: number; legalEntityId?: number };

/** A widget as sent to the server: a saved report OR an inline studio query, a visual config, a grid position. */
export type WidgetInput = { title: string; type: WidgetType; savedReportId: number | null; query: StudioQuery | null; visual: Partial<Visual>;
  x: number; y: number; w: number; h: number };
export type DashboardInput = { name: string; description?: string | null; visibility: DashboardVisibility; widgets: WidgetInput[];
  shares?: Pick<DashboardShare, 'targetType' | 'targetId'>[] };

const useLe = () => useLegalEntityStore((s) => s.current);
const KEY = ['rpt', 'dashboards'] as const;

export function useDashboards() {
  const le = useLe();
  return useQuery({ queryKey: [...KEY, 'list', le], queryFn: ({ signal }) => http.get<DashboardSummary[]>('/rpt/dashboards', undefined, signal) });
}
export function useDashboard(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: [...KEY, 'one', id, le], enabled: id !== null,
    queryFn: ({ signal }) => http.get<DashboardDetail>(`/rpt/dashboards/${id}`, undefined, signal) });
}
/** Roles and departments a dashboard can be shared with (rpt.report.manage). */
export function useShareTargets(enabled: boolean) {
  return useQuery({ queryKey: [...KEY, 'share-targets'], enabled, staleTime: 60_000,
    queryFn: ({ signal }) => http.get<ShareTargets>('/rpt/dashboards/share-targets', undefined, signal) });
}
export function useTemplates() {
  const le = useLe();
  return useQuery({ queryKey: [...KEY, 'templates', le], queryFn: ({ signal }) => http.get<DashboardTemplate[]>('/rpt/dashboards/templates', undefined, signal) });
}
export function useHomeDashboard(enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: [...KEY, 'home', le], enabled,
    queryFn: ({ signal }) => http.get<{ dashboardId: number | null }>('/rpt/dashboards/home', undefined, signal) });
}

const params = (f: DashFilter) => Object.fromEntries(Object.entries(f).filter(([, v]) => v !== undefined && v !== '')) as Record<string, string | number>;

/** One saved widget's data (view mode); auto-refresh every `refreshMs` when set; a refetch keeps the previous render. */
export function useWidgetData(dashboardId: number, widgetId: number, filter: DashFilter, refreshMs: number | false, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: [...KEY, 'data', dashboardId, widgetId, filter, le], enabled, placeholderData: keepPreviousData,
    refetchInterval: refreshMs, retry: false,
    queryFn: ({ signal }) => http.get<WidgetData>(`/rpt/dashboards/${dashboardId}/widgets/${widgetId}/data`, params(filter), signal) });
}
/** Live preview of a widget being edited (not stored). */
export function useWidgetPreview(widget: WidgetInput | null, filter: DashFilter) {
  const le = useLe();
  return useQuery({ queryKey: [...KEY, 'preview', widget, filter, le], enabled: widget !== null, placeholderData: keepPreviousData, retry: false,
    queryFn: () => http.post<WidgetData>('/rpt/dashboards/preview', { widget, ...filter }) });
}

function useDashMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: KEY }) });
}
export const useCreateDashboard = () => useDashMutation((v: DashboardInput) => http.post<DashboardDetail>('/rpt/dashboards', v));
export const useCreateFromTemplate = () =>
  useDashMutation((v: { templateCode: string; name?: string }) => http.post<DashboardDetail>('/rpt/dashboards/from-template', v));
export const useUpdateDashboard = () =>
  useDashMutation((v: DashboardInput & { id: number; rowVersion: string }) => http.put<DashboardDetail>(`/rpt/dashboards/${v.id}`, v));
export const useDeleteDashboard = () =>
  useDashMutation((v: { id: number; rowVersion: string }) => http.del<{ id: number }>(`/rpt/dashboards/${v.id}`, { query: { rowVersion: v.rowVersion } }));
export const useDuplicateDashboard = () =>
  useDashMutation((v: { id: number; name?: string }) => http.post<DashboardDetail>(`/rpt/dashboards/${v.id}/duplicate`, { name: v.name ?? null }));
export const useSetHome = () => useDashMutation((v: { dashboardId: number | null }) => http.put<{ dashboardId: number | null }>('/rpt/dashboards/home', v));

/** The stored widget back into the input shape (saving the layout sends every widget again). */
export function toInput(w: Widget): WidgetInput {
  return { title: w.title, type: w.type, savedReportId: w.savedReportId,
    query: w.savedReportId === null && w.definition && w.dataset ? { dataset: w.dataset, ...w.definition } : null,
    visual: w.visual ?? {}, x: w.x, y: w.y, w: w.w, h: w.h };
}

/** Downloads one widget's CSV as the viewer sees it (authenticated GET; one retry after a token refresh). */
export async function downloadWidgetCsv(dashboardId: number, widgetId: number, filter: DashFilter, fileName: string, retried = false): Promise<void> {
  const headers: Record<string, string> = { 'X-LandBase-Client': 'web', 'Accept-Language': 'vi' };
  const token = useAuthStore.getState().accessToken;
  if (token) headers.Authorization = `Bearer ${token}`;
  const le = useLegalEntityStore.getState().current;
  if (le) headers['X-Legal-Entity-Id'] = le;
  const qs = new URLSearchParams(Object.entries(params(filter)).map(([k, v]) => [k, String(v)])).toString();
  const res = await fetch(`${API_BASE}/rpt/dashboards/${dashboardId}/widgets/${widgetId}/export.csv${qs ? `?${qs}` : ''}`, { headers, credentials: 'same-origin' });
  if (res.status === 401 && !retried && (await refreshAccessToken())) return downloadWidgetCsv(dashboardId, widgetId, filter, fileName, true);
  if (!res.ok) {
    const env = (await res.json().catch(() => null)) as ApiEnvelope<unknown> | null;
    throw new HttpError(res.status, env?.error?.code ?? `HTTP_${res.status}`, env?.error?.message ?? res.statusText, env?.error?.details, env?.traceId);
  }
  const url = URL.createObjectURL(await res.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = `${fileName}.csv`;
  a.click();
  URL.revokeObjectURL(url);
}
