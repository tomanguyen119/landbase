import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/** Investment analytics (ADR-102): cash-flow schedule, computed snapshots (frozen on approval), comparison of cases. */
export type Scenario = 'BASE' | 'OPTIMISTIC' | 'PESSIMISTIC';
export const SCENARIOS: Scenario[] = ['BASE', 'OPTIMISTIC', 'PESSIMISTIC'];
export type Direction = 'INFLOW' | 'OUTFLOW';
export type PeriodUnit = 'MONTH' | 'QUARTER' | 'YEAR';
export type CashFlowLine = { scenario: Scenario; periodNo: number; direction: Direction; categoryCode: string; description: string | null; amount: number };
export type CashFlow = { caseId: number; status: string; periodUnit: PeriodUnit | null; startDate: string | null; discountRatePct: number | null;
  financeRatePct: number | null; reinvestRatePct: number | null; unitsTotal: number | null; revision: number; rowVersion: string; lines: CashFlowLine[];
  costCodes: { code: string; description: string; inApprovedBudget: boolean }[]; unbudgetedCodes: string[] };
export type PeriodRow = { periodNo: number; inflow: number; outflow: number; net: number; cumulative: number; discountedCumulative: number };
export type ScenarioMetrics = { scenario: Scenario; inflow: number; outflow: number; profit: number; marginPct: number | null; roiPct: number | null; npv: number;
  irrStatus: 'OK' | 'NO_SOLUTION' | 'MULTIPLE' | 'NOT_CONVERGED'; irrPeriodPct: number | null; irrAnnualPct: number | null; irrRootsAnnualPct: number[];
  mirrAnnualPct: number | null; paybackPeriods: number | null; paybackYears: number | null; discountedPaybackPeriods: number | null;
  discountedPaybackYears: number | null; breakEvenSellThroughPct: number | null; breakEvenUnits: number | null; npvBreakEvenSellThroughPct: number | null;
  peakFunding: number; peakFundingPeriod: number | null; periods: PeriodRow[]; categories: { direction: Direction; categoryCode: string; amount: number }[] };
export type SensitivityCell = { pricePct: number; speedPct: number; npv: number; profit: number; irrStatus: string; irrAnnualPct: number | null };
export type AnalyticsResult = { periodUnit: PeriodUnit; periodsPerYear: number; discountRatePct: number; periodDiscountRatePct: number; scenarios: ScenarioMetrics[];
  priceSteps: number[]; speedSteps: number[]; sensitivity: SensitivityCell[] };
export type Snapshot = { id: number; caseId: number; revision: number; isCurrent: boolean; computedAt: string; computedBy: number; isFrozen: boolean;
  frozenAt: string | null; result: AnalyticsResult };
export type CaseAnalytics = { caseId: number; caseNo: string; title: string; status: string; revision: number; latest: Snapshot | null; approved: Snapshot | null;
  history: { id: number; revision: number; computedAt: string; isFrozen: boolean; baseNpv: number | null; baseIrrAnnualPct: number | null; baseIrrStatus: string | null }[] };
export type CaseComparison = { caseId: number; caseNo: string; title: string; status: string; frozen: boolean; stale: boolean; base: ScenarioMetrics | null;
  periodUnit: PeriodUnit | null; discountRatePct: number | null };

const useLe = () => useLegalEntityStore((s) => s.current);
export function useCashFlow(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['land', 'cashflow', le, id], queryFn: ({ signal }) => http.get<CashFlow>(`/ivm/cases/${id}/cashflow`, undefined, signal) });
}
export function useCaseAnalytics(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['land', 'analytics', le, id], queryFn: ({ signal }) => http.get<CaseAnalytics>(`/ivm/cases/${id}/analytics`, undefined, signal) });
}
export function useCompareCases(ids: number[]) {
  const le = useLe();
  return useQuery({ queryKey: ['land', 'compare', le, ids], enabled: ids.length > 0,
    queryFn: ({ signal }) => http.get<CaseComparison[]>('/ivm/analytics/compare', { caseIds: ids.join(',') }, signal) });
}
function useLandMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['land'] }) });
}
export const useSaveCashFlow = () => useLandMutation((v: { id: number; body: Record<string, unknown> }) => http.put<CashFlow>(`/ivm/cases/${v.id}/cashflow`, v.body));
export const useCompute = () => useLandMutation((v: { id: number; priceSteps: number[]; speedSteps: number[] }) =>
  http.post<Snapshot>(`/ivm/cases/${v.id}/analytics/compute`, { priceSteps: v.priceSteps, speedSteps: v.speedSteps }));
export const useImportCashFlow = () => useMutation({ mutationFn: (v: { id: number; file: File }) => {
  const f = new FormData();
  f.append('file', v.file);
  return http.upload<{ lines: CashFlowLine[]; errors: { line: number; code: string; message: string }[] }>(`/ivm/cases/${v.id}/cashflow/import`, f);
} });

/** A grid row: one direction + category of one scenario, amounts by period. */
export type GridRow = { direction: Direction; categoryCode: string; description: string | null; amounts: number[] };

/** Lines of one scenario → grid rows (inflows first), padded to <paramref name="periods"/> columns. */
export function toGrid(lines: CashFlowLine[], scenario: Scenario, periods: number): GridRow[] {
  const rows = new Map<string, GridRow>();
  for (const l of lines.filter((x) => x.scenario === scenario)) {
    const key = `${l.direction}|${l.categoryCode}`;
    const r = rows.get(key) ?? { direction: l.direction, categoryCode: l.categoryCode, description: l.description, amounts: Array(periods).fill(0) };
    while (r.amounts.length <= l.periodNo) r.amounts.push(0);
    r.amounts[l.periodNo] = (r.amounts[l.periodNo] ?? 0) + l.amount;
    rows.set(key, r);
  }
  return [...rows.values()].sort((a, b) => (a.direction === b.direction ? a.categoryCode.localeCompare(b.categoryCode) : a.direction === 'INFLOW' ? -1 : 1));
}

/** Grid rows of one scenario → lines (zero cells dropped), merged with the other scenarios' lines. */
export function fromGrid(rows: GridRow[], scenario: Scenario, others: CashFlowLine[]): CashFlowLine[] {
  const mine = rows.flatMap((r) => r.amounts.map((amount, periodNo) => ({ scenario, periodNo, direction: r.direction,
    categoryCode: r.categoryCode.trim().toUpperCase(), description: r.description, amount })).filter((l) => l.amount > 0 && l.categoryCode));
  return [...others.filter((l) => l.scenario !== scenario), ...mine];
}

export const periodCount = (lines: CashFlowLine[]) => lines.reduce((m, l) => Math.max(m, l.periodNo + 1), 0);

/** "-10; 10" / "-10, 10" → [-10, 10]; nothing typed → [] (no default steps). */
export function parseSteps(s: string): number[] {
  return s.split(/[;,\s]+/).map((x) => x.replace('−', '-').trim()).filter(Boolean).map(Number).filter((n) => Number.isFinite(n));
}

/** Percent with Vietnamese decimals; null → "—". */
export const pct = (v: number | null | undefined, digits = 2) =>
  v === null || v === undefined ? '—' : `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: digits }).format(v)} %`;
