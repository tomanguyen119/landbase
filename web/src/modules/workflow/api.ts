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
export type InstanceHistory = { id: number; action: string; actorUserId: number | null; actorName: string | null; comment: string | null; createdAt: string };
export type InstanceDetail = {
  id: number; documentType: string; documentId: number; documentNo: string | null; title: string; amount: number | null; variant: string | null;
  currentStepNo: number; submittedBy: number; submittedByName: string | null; submittedAt: string; completedAt: string | null; status: string;
  tasks: InstanceTask[]; history: InstanceHistory[];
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
    default:
      return null;
  }
}
