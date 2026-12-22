import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type TaskItem = {
  taskId: number; instanceId: number; documentType: string; documentId: number; documentNo: string | null; title: string; amount: number | null;
  legalEntityId: number | null; stepNo: number; stepName: string; status: string; dueAt: string | null; actedAt: string | null; submittedBy: number;
  submittedAt: string; delegatedFromUserId: number | null; instanceStatus: string; rowVersion: string; isOverdue: boolean;
};
export type InstanceTask = { id: number; stepNo: number; stepName: string; assigneeUserId: number; assigneeName: string | null; status: string; dueAt: string | null; actedAt: string | null; comment: string | null };
/** isSelfApproval (ADR-129): an APPROVE by the submitter / a person the document is about, allowed by the workflow – shown as "Tự duyệt". */
export type InstanceHistory = { id: number; action: string; actorUserId: number | null; actorName: string | null; comment: string | null; createdAt: string;
  isSelfApproval?: boolean };
export type InstanceDetail = {
  id: number; documentType: string; documentId: number; documentNo: string | null; title: string; amount: number | null; variant: string | null;
  currentStepNo: number; submittedBy: number; submittedByName: string | null; submittedAt: string; completedAt: string | null; status: string;
  tasks: InstanceTask[]; history: InstanceHistory[]; allowSelfApproval?: boolean;
};
export type TaskAction = 'APPROVE' | 'REJECT' | 'RETURN';

const useLe = () => useLegalEntityStore((s) => s.current);

export function useMyTasks(box: 'inbox' | 'done', page: number) {
  const le = useLe();
  return useQuery({
    queryKey: ['wf', 'tasks', le, box, page],
    queryFn: ({ signal }) => http.get<Paged<TaskItem>>('/wf/tasks', { box, page, pageSize: 20 }, signal),
  });
}

export function useInstance(id: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['wf', 'instance', le, id],
    queryFn: ({ signal }) => http.get<InstanceDetail>(`/wf/instances/${id}`, undefined, signal),
    enabled: id !== null,
  });
}

/** Acting on a task changes the document in its module too: every cached query is refreshed. Step-up is asked by the http client. */
export function useActTask() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { taskId: number; action: TaskAction; comment: string | null; rowVersion: string }) =>
      http.post<InstanceDetail>(`/wf/tasks/${v.taskId}/act`, { action: v.action, comment: v.comment, rowVersion: v.rowVersion }),
    onSettled: () => qc.invalidateQueries(),
  });
}

/** Where the document of a task is shown (each module owns its screen; unknown types have none yet). */
export function documentLink(documentType: string, documentId: number): string | null {
  switch (documentType) {
    case 'PRICE_LIST':
      return `/app/price-list-versions/${documentId}`;
    case 'SALES_POLICY':
      return `/app/sales-policies?id=${documentId}`;
    case 'PAYMENT_PLAN_TEMPLATE':
      return `/app/payment-plans?id=${documentId}`;
    // the workflow document id is the record's own id for these (each module's IWorkflowDocumentHandler loads it by that id)
    case 'SALE_CONTRACT':
      return `/app/contracts/${documentId}`;
    case 'HANDOVER_PLAN':
      return `/app/handover-plans/${documentId}`;
    case 'AGENCY_CONTRACT':
      return `/app/agency-contracts/${documentId}`;
    case 'BUDGET':
      return `/app/bud/budgets/${documentId}`;
    case 'PURCHASE_REQUEST':
      return `/app/pur/requests/${documentId}`;
    case 'INVESTMENT_CASE':
      return `/app/ivm/cases/${documentId}/analytics`;
    default:
      return null;
  }
}

/** Delegation of my approvals while away (ADR-011): who acts for me, for which document type (all when empty), between which dates. */
export type Delegation = { id: number; fromUserId: number; toUserId: number; documentType: string | null; startDate: string; endDate: string; status: string;
  reason: string | null; createdAt: string; fromName: string | null; toName: string | null };
export type Colleague = { id: number; userName: string; fullName: string };

export const useDelegations = (all: boolean) => useQuery({ queryKey: ['wf', 'delegations', all],
  queryFn: ({ signal }) => http.get<Delegation[]>('/wf/delegations', all ? { box: 'all' } : undefined, signal) });
export const useColleagues = (q: string) => useQuery({ queryKey: ['core', 'user-directory', q], enabled: q.trim().length >= 2,
  queryFn: ({ signal }) => http.get<Colleague[]>('/core/user-directory', { q: q.trim() }, signal) });
export const useWfDocumentTypes = () => useQuery({ queryKey: ['wf', 'document-types'],
  queryFn: ({ signal }) => http.get<{ code: string; name: string }[]>('/wf/document-types', undefined, signal) });

function useDelegationMutation<V>(fn: (v: V) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => qc.invalidateQueries({ queryKey: ['wf', 'delegations'] }) });
}
export const useCreateDelegation = () => useDelegationMutation((v: { toUserId: number; documentType: string | null; startDate: string; endDate: string;
  reason: string }) => http.post<{ id: number }>('/wf/delegations', v));
export const useCancelDelegation = () => useDelegationMutation((id: number) => http.post(`/wf/delegations/${id}/cancel`, {}));

/** Whether a delegation is in force on the given day (yyyy-mm-dd). */
export const delegationInForce = (d: Delegation, today: string) => d.status === 'ACTIVE' && d.startDate <= today && today <= d.endDate;
