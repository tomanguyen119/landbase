import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type BudgetLine = { id: number; seq: number; costCode: string; description: string; amount: number };
export type Budget = { id: number; budgetNo: string; projectId: number; versionNo: number; title: string; note: string | null; totalAmount: number; status: string;
  createdBy: number | null; approvedAt: string | null; statusReason: string | null; rowVersion: string; lines: BudgetLine[] };
/** LD-020 measures (one definition, M18): Budget (approved version), Committed, Actual, Paid; Remaining = Budget − max(Committed, Actual). */
export type Comparison = { projectId: number; budgetId: number | null; versionNo: number | null; budgetAmount: number; committedAmount: number;
  actualAmount: number; paidAmount: number; receivedAmount: number; remainingAmount: number; committedPercent: number | null; orderCount: number;
  overBudget: boolean; lines: CostCodeLine[] };
export type CostCodeLine = { costCode: string | null; description: string | null; budgetAmount: number; committedAmount: number; actualAmount: number;
  paidAmount: number; receivedAmount: number; remainingAmount: number; inBudget: boolean; overBudget: boolean };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export type LineInput = { costCode: string; description: string; amount: string };
export type BudgetAction = 'submit' | 'cancel';

const useLe = () => useLegalEntityStore((s) => s.current);

export function useBudgets(projectId?: number) {
  const le = useLe();
  return useQuery({ queryKey: ['bud', 'budgets', le, projectId], enabled: !!projectId,
    queryFn: ({ signal }) => http.get<Budget[]>('/bud/budgets', { projectId }, signal) });
}
export function useBudget(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['bud', 'budget', le, id], queryFn: ({ signal }) => http.get<Budget>(`/bud/budgets/${id}`, undefined, signal) });
}
export function useComparison(projectId?: number) {
  const le = useLe();
  return useQuery({ queryKey: ['bud', 'comparison', le, projectId], enabled: !!projectId,
    queryFn: ({ signal }) => http.get<Comparison>(`/bud/projects/${projectId}/comparison`, undefined, signal) });
}
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['bud', 'projects', le], queryFn: ({ signal }) => http.get<{ items: ProjectOption[] }>('/prj/projects', { pageSize: 200 }, signal) });
}

function useBudMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['bud'] }) });
}
export const useCreateBudget = () =>
  useBudMutation((v: { projectId: number; title: string; note?: string; lines: ReturnType<typeof toLines> }) => http.post<Budget>('/bud/budgets', v));
export const useBudgetAction = () =>
  useBudMutation((v: { id: number; action: BudgetAction; rowVersion: string; reason?: string }) =>
    http.post<Budget>(`/bud/budgets/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));

const num = (s: string) => Number(s.replace(/\s/g, '').replace(/\./g, '').replace(',', '.')) || 0;

/** Budget rows as sent to the server: empty rows dropped, codes upper-cased, amounts rounded to the đồng like the server. */
export function toLines(rows: LineInput[]) {
  return rows.filter((r) => r.costCode.trim() && r.description.trim())
    .map((r) => ({ costCode: r.costCode.trim().toUpperCase(), description: r.description.trim(), amount: Math.round(num(r.amount)) }));
}
export const linesTotal = (rows: LineInput[]) => toLines(rows).reduce((s, x) => s + x.amount, 0);
export const duplicateCode = (rows: LineInput[]) => {
  const seen = new Set<string>();
  return toLines(rows).find((l) => (seen.has(l.costCode) ? true : (seen.add(l.costCode), false)))?.costCode;
};

export function budgetActions(status: string, canManage: boolean): BudgetAction[] {
  if (!canManage) return [];
  return status === 'DRAFT' ? ['submit', 'cancel'] : status === 'PENDING_APPROVAL' ? ['cancel'] : [];
}
