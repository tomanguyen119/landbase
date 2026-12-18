import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuthStore } from '../../platform/auth/authStore';
import { API_BASE, http, refreshAccessToken } from '../../platform/http/client';
import { HttpError, type ApiEnvelope } from '../../platform/http/errors';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/**
 * Report Studio (M19 slice 1, ADR-073; slice 2, ADR-078): datasets are declared on the server; the client only picks whitelisted column keys.
 * Slice 2 adds date buckets ("Col:month"), more aggregations, calculated measures (a small arithmetic grammar parsed on the server), top-N,
 * pivot with totals, XLSX export and scheduled delivery.
 */
export type ColumnType = 'TEXT' | 'ID' | 'DATE' | 'MONTH' | 'QUARTER' | 'YEAR' | 'MONEY' | 'NUMBER' | 'PERCENT' | 'BOOL';
export type FilterOp = 'eq' | 'in' | 'between' | 'gte' | 'lte' | 'contains';
export type Agg = 'count' | 'count_distinct' | 'sum' | 'avg' | 'min' | 'max';
export type Bucket = 'day' | 'week' | 'month' | 'quarter' | 'year';
export const BUCKETS: Bucket[] = ['day', 'week', 'month', 'quarter', 'year'];
export type CalcFormat = 'NUMBER' | 'MONEY' | 'PERCENT';
export type Calculated = { label: string; expression: string; format: CalcFormat };
export type TopN = { key: string; n: number; dir: 'asc' | 'desc' };
/** catalogue: tenant catalogue type of the codes (labels via the catalogue API); customEntity: a custom field of that entity type (ADR-084);
 * valueLabels: labels of a SELECT custom field's codes; userRef: values are internal user ids. */
export type DatasetColumn = { key: string; label: string; type: ColumnType; dimension: boolean; aggregations: Agg[]; filterOps: FilterOp[];
  values: string[] | null; catalogue?: string | null; customEntity?: string | null; valueLabels?: Record<string, string> | null; userRef?: boolean };
export type Dataset = { code: string; name: string; description: string; permission: string; columns: DatasetColumn[] };
export type Measure = { column: string; agg: Agg };
export type Filter = { column: string; op: FilterOp; value: unknown };
export type Sort = { key: string; dir: 'asc' | 'desc' };
export type StudioQuery = { dataset: string; dimensions: string[]; measures: Measure[]; filters: Filter[]; sort: Sort[]; limit: number;
  calculated?: Calculated[] | null; top?: TopN | null; pivot?: { column: string } | null };
export type ResultColumn = { key: string; label: string; type: ColumnType; kind: 'DIMENSION' | 'MEASURE' };
type Cell = string | number | boolean | null;
export type PivotRow = { keys: Cell[]; cells: Cell[][]; total: Cell[] };
export type Pivot = { rowDimensions: ResultColumn[]; columnDimension: ResultColumn; columnValues: Cell[]; measures: ResultColumn[]; rows: PivotRow[];
  columnTotals: Cell[][]; grandTotal: Cell[] };
/** labels: per dimension key, display labels of the codes / ids in the rows (tenant catalogue, SELECT options, user names – ADR-084). */
export type StudioResult = { dataset: string; columns: ResultColumn[]; rows: Cell[][]; rowCount: number; truncated: boolean; limit: number;
  pivot?: Pivot | null; labels?: Record<string, Record<string, string>> | null };

/** The server's label of a dimension value, if any (codes stay in the rows so filters keep working). */
export function resultLabel(result: Pick<StudioResult, 'labels'> | undefined, key: string, v: unknown): string | undefined {
  if (v === null || v === undefined) return undefined;
  return result?.labels?.[key]?.[String(v)];
}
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

/** Downloads the CSV export (kept for callers of slice 1). */
export const downloadReportCsv = (id: number, fileName: string) => downloadReport(id, fileName, 'csv');

/** Downloads the CSV / XLSX export (an authenticated GET, so not a plain link); retries once after a token refresh. */
/** withCodes (ADR-096, BQ-178): each labelled column is exported as code + label, for files re-imported elsewhere. */
export async function downloadReport(id: number, fileName: string, format: 'csv' | 'xlsx', retried = false, withCodes = false): Promise<void> {
  const headers: Record<string, string> = { 'X-LandBase-Client': 'web', 'Accept-Language': 'vi' };
  const token = useAuthStore.getState().accessToken;
  if (token) headers.Authorization = `Bearer ${token}`;
  const le = useLegalEntityStore.getState().current;
  if (le) headers['X-Legal-Entity-Id'] = le;
  const res = await fetch(`${API_BASE}/rpt/studio/reports/${id}/export.${format}${withCodes ? '?withCodes=true' : ''}`, { headers, credentials: 'same-origin' });
  if (res.status === 401 && !retried && (await refreshAccessToken())) return downloadReport(id, fileName, format, true, withCodes);
  if (!res.ok) {
    const env = (await res.json().catch(() => null)) as ApiEnvelope<unknown> | null;
    throw new HttpError(res.status, env?.error?.code ?? `HTTP_${res.status}`, env?.error?.message ?? res.statusText, env?.error?.details, env?.traceId);
  }
  const url = URL.createObjectURL(await res.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = `${fileName}.${format}`;
  a.click();
  URL.revokeObjectURL(url);
}

/** Output key of a measure, as the server names it. */
export const measureKey = (m: Measure) => `${m.agg}_${m.column}`;

/** Output key of the i-th calculated measure (calc_1, calc_2, …). */
export const calcKey = (i: number) => `calc_${i + 1}`;

/** Dimension key with an optional date bucket: "SignedDate" or "SignedDate:month". */
export const dimKey = (column: string, bucket?: Bucket | null) => (bucket ? `${column}:${bucket}` : column);
export function parseDim(key: string): { column: string; bucket: Bucket | null } {
  const [column, bucket] = key.split(':');
  return { column: column!, bucket: bucket && (BUCKETS as string[]).includes(bucket) ? (bucket as Bucket) : null };
}

/** Sort keys offered on screen: the chosen dimensions, measures and calculated measures. */
export function sortOptions(q: Pick<StudioQuery, 'dimensions' | 'measures' | 'calculated'>): string[] {
  return [...q.dimensions, ...q.measures.map(measureKey), ...(q.calculated ?? []).map((_, i) => calcKey(i))];
}

/**
 * Keeps the query consistent after an edit: drops sort / top-N keys no longer selected, calculated measures that refer to a measure no longer
 * selected, and a pivot column no longer among the dimensions (or alone: a pivot needs the column dimension; it may be the only one).
 */
export function pruneSort(q: StudioQuery): StudioQuery {
  const measures = q.measures.map(measureKey);
  const calculated = (q.calculated ?? []).filter((c) => calcRefs(c.expression).every((r) => measures.includes(r)));
  const next = { ...q, calculated: calculated.length > 0 ? calculated : null };
  const keys = sortOptions(next);
  const pivot = q.pivot && q.dimensions.includes(q.pivot.column) ? q.pivot : null;
  const top = q.top && keys.includes(q.top.key) && q.dimensions.length > 0 && !pivot ? q.top : null;
  return { ...next, sort: q.sort.filter((s) => keys.includes(s.key)), pivot, top };
}

/** Measure keys a calculated expression refers to (identifiers that are not numbers). */
export function calcRefs(expression: string): string[] {
  return (expression.match(/[A-Za-z_][A-Za-z0-9_.]*/g) ?? []);
}

/** Builds a simple calculated expression "a op b" from the builder; b is a measure key or a number. Null when incomplete or not a number. */
export function buildExpression(left: string, op: '+' | '-' | '*' | '/', right: string): string | null {
  const r = right.trim().replace(',', '.');
  if (!left || !r) return null;
  if (/^[A-Za-z_]/.test(r)) return `${left} ${op} ${r}`;
  return Number.isFinite(Number(r)) ? `${left} ${op} ${Number(r)}` : null;
}

/** Display label of a calculated expression: measure keys replaced by their labels. */
export function expressionLabel(expression: string, label: (key: string) => string): string {
  return expression.replace(/[A-Za-z_][A-Za-z0-9_.]*/g, (k) => label(k)).replace(/\*/g, '×').replace(/\//g, '÷');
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

/** Scheduled delivery (ADR-078). */
export type Frequency = 'DAILY' | 'WEEKLY' | 'MONTHLY';
export type ExportFormat = 'CSV' | 'XLSX';
export type ReportSchedule = { id: number; savedReportId: number; frequency: Frequency; dayOfWeek: number | null; dayOfMonth: number | null;
  sendHour: number; format: ExportFormat; recipients: { userId: number; fullName: string | null }[]; isEnabled: boolean; nextRunAt: string;
  lastRunAt: string | null };
export type ReportDelivery = { id: number; runAt: string; isManual: boolean; recipientUserId: number; recipientName: string | null;
  status: 'SENT' | 'SKIPPED' | 'NOT_SENT' | 'FAILED'; reason: string | null; format: ExportFormat; rowCount: number | null; createdAt: string };
export type ScheduleView = { schedule: ReportSchedule | null; deliveries: ReportDelivery[] };
export type ScheduleInput = { frequency: Frequency; dayOfWeek: number | null; dayOfMonth: number | null; sendHour: number; format: ExportFormat;
  recipientUserIds: number[]; isEnabled: boolean };
export type DeliveryRun = { sent: number; skipped: number; notSent: number; failed: number };

const scheduleKey = (id: number) => ['rpt', 'studio', 'schedule', id];
export const useReportSchedule = (id: number) =>
  useQuery({ queryKey: scheduleKey(id), queryFn: ({ signal }) => http.get<ScheduleView>(`/rpt/studio/reports/${id}/schedule`, undefined, signal) });
function useScheduleMutation<V, R>(id: number, fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: scheduleKey(id) }) });
}
export const useSaveSchedule = (id: number) =>
  useScheduleMutation(id, (v: ScheduleInput) => http.put<ReportSchedule>(`/rpt/studio/reports/${id}/schedule`, v));
export const useDeleteSchedule = (id: number) => useScheduleMutation(id, () => http.del<unknown>(`/rpt/studio/reports/${id}/schedule`));
export const useRunSchedule = (id: number) =>
  useScheduleMutation(id, () => http.post<DeliveryRun>(`/rpt/studio/reports/${id}/schedule/run`, {}));
export type Colleague = { id: number; userName: string; fullName: string };
export const useColleagues = (q: string) => useQuery({ queryKey: ['core', 'user-directory', q], enabled: q.trim().length >= 2,
  queryFn: ({ signal }) => http.get<Colleague[]>('/core/user-directory', { q: q.trim() }, signal) });

/** Receivable aging buckets of the tenant (ADR-096, BQ-171): days past the due date; thresholds rising, edited with core.rule.manage. */
export type AgingSetting = { thresholds: number[]; buckets: string[]; isDefault: boolean };
export const useAgingSetting = () =>
  useQuery({ queryKey: ['rpt', 'settings', 'aging'], queryFn: ({ signal }) => http.get<AgingSetting>('/rpt/settings/aging', undefined, signal) });
export const useSaveAgingSetting = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { thresholds: number[] }) => http.put<AgingSetting>('/rpt/settings/aging', v),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['rpt'] }),
  });
};
/** "30, 60, 90" → [30, 60, 90]; null when not a rising list of 1–8 thresholds of 1–3650 days (as the server). */
export function parseThresholds(text: string): number[] | null {
  const xs = text.split(/[,;\s]+/).filter(Boolean).map(Number);
  if (xs.length === 0 || xs.length > 8 || xs.some((x) => !Number.isInteger(x) || x < 1 || x > 3650)) return null;
  return xs.every((x, i) => i === 0 || x > xs[i - 1]!) ? xs : null;
}
