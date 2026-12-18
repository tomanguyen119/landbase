import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuthStore } from '../../platform/auth/authStore';
import { API_BASE, http, refreshAccessToken } from '../../platform/http/client';
import { HttpError, type ApiEnvelope } from '../../platform/http/errors';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/** Report Studio (M19 slice 1, ADR-073): datasets are declared on the server; the client only picks whitelisted column keys. */
export type ColumnType = 'TEXT' | 'ID' | 'DATE' | 'MONTH' | 'MONEY' | 'NUMBER' | 'BOOL';
export type FilterOp = 'eq' | 'in' | 'between' | 'gte' | 'lte' | 'contains';
export type Agg = 'sum' | 'avg' | 'count';
export type DatasetColumn = { key: string; label: string; type: ColumnType; dimension: boolean; aggregations: Agg[]; filterOps: FilterOp[];
  values: string[] | null };
export type Dataset = { code: string; name: string; description: string; permission: string; columns: DatasetColumn[] };
export type Measure = { column: string; agg: Agg };
export type Filter = { column: string; op: FilterOp; value: unknown };
export type Sort = { key: string; dir: 'asc' | 'desc' };
export type StudioQuery = { dataset: string; dimensions: string[]; measures: Measure[]; filters: Filter[]; sort: Sort[]; limit: number };
export type ResultColumn = { key: string; label: string; type: ColumnType; kind: 'DIMENSION' | 'MEASURE' };
export type StudioResult = { dataset: string; columns: ResultColumn[]; rows: (string | number | boolean | null)[][]; rowCount: number; truncated: boolean;
  limit: number };
export type Definition = Omit<StudioQuery, 'dataset'>;
export type SavedReport = { id: number; name: string; description: string | null; dataset: string; datasetName: string; definition: Definition;
  visibility: 'PRIVATE' | 'SHARED'; ownerUserId: number; ownerName: string | null; isOwner: boolean; createdAt: string; updatedAt: string | null;
  rowVersion: string };

export const MAX_LIMIT = 5000;
const useLe = () => useLegalEntityStore((s) => s.current);

export function useDatasets() {
  const le = useLe();
  return useQuery({ queryKey: ['rpt', 'studio', 'datasets', le], queryFn: ({ signal }) => http.get<Dataset[]>('/rpt/studio/datasets', undefined, signal) });
}
export function useSavedReports() {
  const le = useLe();
  return useQuery({ queryKey: ['rpt', 'studio', 'reports', le], queryFn: ({ signal }) => http.get<SavedReport[]>('/rpt/studio/reports', undefined, signal) });
}
export const useRunQuery = () => useMutation({ mutationFn: (q: StudioQuery) => http.post<StudioResult>('/rpt/studio/query', q) });

function useStudioMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['rpt', 'studio', 'reports'] }) });
}
export type ReportInput = { name: string; description?: string; visibility: 'PRIVATE' | 'SHARED'; query: StudioQuery };
export const useCreateReport = () => useStudioMutation((v: ReportInput) => http.post<SavedReport>('/rpt/studio/reports', v));
export const useUpdateReport = () =>
  useStudioMutation((v: ReportInput & { id: number; rowVersion: string }) => http.put<SavedReport>(`/rpt/studio/reports/${v.id}`, v));
export const useDeleteReport = () =>
  useStudioMutation((v: { id: number; rowVersion: string }) =>
    http.del<{ id: number }>(`/rpt/studio/reports/${v.id}`, { query: { rowVersion: v.rowVersion } }));

/** Downloads the CSV export (an authenticated GET, so not a plain link); retries once after a token refresh. */
export async function downloadReportCsv(id: number, fileName: string, retried = false): Promise<void> {
  const headers: Record<string, string> = { 'X-LandBase-Client': 'web', 'Accept-Language': 'vi' };
  const token = useAuthStore.getState().accessToken;
  if (token) headers.Authorization = `Bearer ${token}`;
  const le = useLegalEntityStore.getState().current;
  if (le) headers['X-Legal-Entity-Id'] = le;
  const res = await fetch(`${API_BASE}/rpt/studio/reports/${id}/export.csv`, { headers, credentials: 'same-origin' });
  if (res.status === 401 && !retried && (await refreshAccessToken())) return downloadReportCsv(id, fileName, true);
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

/** Output key of a measure, as the server names it. */
export const measureKey = (m: Measure) => `${m.agg}_${m.column}`;

/** Sort keys offered on screen: the chosen dimensions and measures. A sort key that is no longer selected is dropped. */
export function sortOptions(q: Pick<StudioQuery, 'dimensions' | 'measures'>): string[] {
  return [...q.dimensions, ...q.measures.map(measureKey)];
}
export function pruneSort(q: StudioQuery): StudioQuery {
  const keys = sortOptions(q);
  return { ...q, sort: q.sort.filter((s) => keys.includes(s.key)) };
}

/** Parses the value typed in a filter row into what the API expects for the column type and operator; null when incomplete. */
export function filterValue(type: ColumnType, op: FilterOp, raw: string, raw2 = ''): unknown {
  const one = (s: string): unknown => {
    const v = s.trim();
    if (v === '') return null;
    if (type === 'ID' || type === 'MONEY' || type === 'NUMBER') return Number.isFinite(Number(v)) ? Number(v) : null;
    if (type === 'BOOL') return v === 'true' ? true : v === 'false' ? false : null;
    return v;
  };
  if (op === 'between') {
    const a = one(raw), b = one(raw2);
    return a === null || b === null ? null : [a, b];
  }
  if (op === 'in') {
    const list = raw.split(',').map(one).filter((x) => x !== null);
    return list.length === 0 ? null : list;
  }
  return one(raw);
}

/** Bars for the one-dimension / one-measure chart: label, value and width share (0–1) against the largest absolute value. */
export function barData(result: StudioResult, label: (v: unknown) => string): { label: string; value: number; share: number }[] | null {
  if (result.columns.length !== 2 || result.columns[0]!.kind !== 'DIMENSION' || result.columns[1]!.kind !== 'MEASURE') return null;
  const rows = result.rows.map((r) => ({ label: label(r[0]), value: Number(r[1] ?? 0) }));
  const max = Math.max(0, ...rows.map((r) => Math.abs(r.value)));
  return rows.map((r) => ({ ...r, share: max === 0 ? 0 : Math.abs(r.value) / max }));
}
