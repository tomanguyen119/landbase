import { useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Kpi = { code: string; group: string; name: string; definition: string; unit: string; valueType: string; timeKind: string; value: number | null };
export type Dashboard = { from: string; to: string; asOf: string; projectId: number | null; kpis: Kpi[]; hiddenCount: number };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export const KPI_GROUPS = ['INVENTORY', 'SALES', 'CRM', 'COLLECTION', 'HANDOVER'] as const;

export function useDashboard(params: { projectId?: number; from?: string; to?: string }, enabled = true) {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['rpt', 'dashboard', le, params], enabled,
    queryFn: ({ signal }) => http.get<Dashboard>('/rpt/dashboard', params, signal) });
}
export function useProjectOptions(enabled = true) {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['rpt', 'projects', le], enabled,
    queryFn: ({ signal }) => http.get<{ items: ProjectOption[] }>('/prj/projects', { pageSize: 200 }, signal) });
}

export function formatKpi(k: Kpi): string {
  if (k.value === null) return '—';
  if (k.unit === 'VND') return `${new Intl.NumberFormat('vi-VN').format(k.value)} ₫`;
  if (k.unit === 'PERCENT') return `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(k.value)} %`;
  return new Intl.NumberFormat('vi-VN').format(k.value);
}
