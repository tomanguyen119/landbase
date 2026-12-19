import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../../platform/http/client';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';

/** Plans / targets (ADR-102): versioned plans approved through workflow TARGET_PLAN; only approved targets are compared with actuals. */
export type PeriodType = 'MONTH' | 'QUARTER' | 'YEAR';
export const PERIOD_TYPES: PeriodType[] = ['MONTH', 'QUARTER', 'YEAR'];
export type TargetStatus = 'OK' | 'NO_TARGET' | 'PERIOD_MISMATCH' | 'PARTIAL_PERIOD' | 'PARTIAL_SCOPE' | 'NO_DATE_RANGE' | 'NO_ACTUAL';
export type TargetComparison = { status: TargetStatus; metricCode: string; target: number | null; actual: number | null; achievementPct: number | null;
  variance: number | null; from: string | null; to: string | null };
export type TargetMetric = { code: string; group: string; name: string; definition: string; unit: string; dataset: string | null };
export type TargetLine = { id?: number; metricCode: string; metricName?: string; unit?: string; projectId: number | null; departmentId: number | null;
  agencyPartnerId: number | null; period: string; targetValue: number };
export type TargetPlan = { id: number; legalEntityId: number; planCode: string; versionNo: number; title: string; periodType: PeriodType; note: string | null;
  status: string; createdBy: number | null; statusReason: string | null; rowVersion: string; lineCount: number; lines: TargetLine[] };
export type TargetPlanInput = { legalEntityId?: number; planCode: string; title: string; periodType: PeriodType; note?: string | null; lines: TargetLine[];
  rowVersion?: string };
export type ImportResult = { lines: TargetLine[]; errors: { line: number; code: string; message: string }[] };
export type Achievement = { metricCode: string; metricName: string; unit: string; definition: string; periodType: PeriodType; projectId: number | null;
  rows: { period: string; from: string; to: string; actual: number | null; comparison: TargetComparison }[]; totalActual: number | null; total: TargetComparison };

const useLe = () => useLegalEntityStore((s) => s.current);

export function useTargetMetrics(enabled = true) {
  return useQuery({ queryKey: ['targets', 'metrics'], enabled, staleTime: 3_600_000,
    queryFn: ({ signal }) => http.get<TargetMetric[]>('/rpt/targets/metrics', undefined, signal) });
}
export function useTargetPlans(status?: string) {
  const le = useLe();
  return useQuery({ queryKey: ['targets', 'plans', le, status], queryFn: ({ signal }) => http.get<TargetPlan[]>('/rpt/targets/plans', { status }, signal) });
}
export function useTargetPlan(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: ['targets', 'plan', le, id], enabled: id != null,
    queryFn: ({ signal }) => http.get<TargetPlan>(`/rpt/targets/plans/${id}`, undefined, signal) });
}
export function useAchievement(p: { metric?: string; periodType: PeriodType; from?: string; to?: string; projectId?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['targets', 'achievement', le, p], enabled: !!p.metric && !!p.from && !!p.to,
    queryFn: ({ signal }) => http.get<Achievement>('/rpt/targets/achievement', p, signal) });
}
function useTargetMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['targets'] }) });
}
export const useSavePlan = () => useTargetMutation((v: { id?: number; body: TargetPlanInput }) =>
  v.id ? http.put<TargetPlan>(`/rpt/targets/plans/${v.id}`, v.body) : http.post<TargetPlan>('/rpt/targets/plans', v.body));
export const usePlanAction = () => useTargetMutation((v: { id: number; action: 'submit' | 'cancel' | 'new-version'; rowVersion?: string; reason?: string }) =>
  http.post<TargetPlan>(`/rpt/targets/plans/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useImportTargets = () => useMutation({ mutationFn: (v: { file: File; periodType: PeriodType; legalEntityId?: number }) => {
  const f = new FormData();
  f.append('file', v.file);
  f.append('periodType', v.periodType);
  if (v.legalEntityId) f.append('legalEntityId', String(v.legalEntityId));
  return http.upload<ImportResult>('/rpt/targets/import', f);
} });

/** Actions offered by status (the server checks again; approval happens in the approval inbox, never by the author). */
export function planActions(status: string, canManage: boolean): ('submit' | 'cancel' | 'new-version')[] {
  if (!canManage) return [];
  if (status === 'DRAFT') return ['submit', 'cancel'];
  if (status === 'PENDING_APPROVAL') return ['cancel'];
  if (status === 'APPROVED') return ['new-version'];
  return [];
}

/** A period label for the plan's type from a date (yyyy-MM-dd): 2027-03, 2027-Q1, 2027. */
export function periodLabel(type: PeriodType, date: string): string {
  const [y, m] = date.split('-');
  if (type === 'MONTH') return `${y}-${m}`;
  if (type === 'QUARTER') return `${y}-Q${Math.floor((Number(m) - 1) / 3) + 1}`;
  return y ?? '';
}

/** Tone of an achievement: ≥ 100 % good, 80–100 % warning, below bad (display only – no business rule). */
export function achievementTone(pct: number | null): 'good' | 'warn' | 'bad' | null {
  if (pct === null) return null;
  return pct >= 100 ? 'good' : pct >= 80 ? 'warn' : 'bad';
}
