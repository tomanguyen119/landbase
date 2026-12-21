import { useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import type { TargetComparison } from './targets/api';

export type Kpi = { code: string; group: string; name: string; definition: string; unit: string; valueType: string; timeKind: string; value: number | null;
  /** ADR-102: plan vs actual when the viewer may see targets and the metric can have one. */
  target?: TargetComparison | null };
export type Dashboard = { from: string; to: string; asOf: string; projectId: number | null; kpis: Kpi[]; hiddenCount: number };
/** GET /prj/projects (first 200): the picker fields plus the lifecycle status the home counts (the response also carries the total). */
export type ProjectOption = { id: number; projectCode: string; projectName: string; status?: string };
export const KPI_GROUPS = ['INVENTORY', 'SALES', 'CRM', 'COLLECTION', 'HANDOVER'] as const;

export function useDashboard(params: { projectId?: number; from?: string; to?: string }, enabled = true) {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['rpt', 'dashboard', le, params], enabled,
    queryFn: ({ signal }) => http.get<Dashboard>('/rpt/dashboard', params, signal) });
}
export function useProjectOptions(enabled = true) {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['rpt', 'projects', le], enabled,
    queryFn: ({ signal }) => http.get<{ items: ProjectOption[]; total?: number }>('/prj/projects', { pageSize: 200 }, signal) });
}

export function formatKpi(k: Kpi): string {
  if (k.value === null) return '—';
  if (k.unit === 'VND') return `${new Intl.NumberFormat('vi-VN').format(k.value)}\u00a0₫`;
  if (k.unit === 'PERCENT') return `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(k.value)} %`;
  return new Intl.NumberFormat('vi-VN').format(k.value);
}

export type CashFlowMonth = { month: string; expectedInflow: number | null; committedOutflow: number | null; net: number | null };
export type CashFlow = { asOf: string; projectId: number | null; overdueInflow: number | null; overdueOutflow: number | null; months: CashFlowMonth[];
  inflowVisible: boolean; outflowVisible: boolean };

export function useCashFlow(params: { projectId?: number; months: number }) {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['rpt', 'cash-flow', le, params],
    queryFn: ({ signal }) => http.get<CashFlow>('/rpt/cash-flow', params, signal) });
}

/** Running balance of net flows (starting from zero, overdue amounts excluded); null as soon as one side is hidden. */
export function cumulativeNet(months: CashFlowMonth[]): (number | null)[] {
  let acc: number | null = 0;
  return months.map((m) => (acc = acc === null || m.net === null ? null : acc + m.net));
}
