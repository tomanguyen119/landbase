import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Milestone = { id: number; projectId: number; subdivisionId: number | null; milestoneCode: string; milestoneName: string; plannedDate: string | null;
  status: string; reachedDate: string | null; evidenceDocumentId: number | null; reportedBy: number | null; confirmedBy: number | null; confirmedAt: string | null;
  installmentsDated: number; note: string | null; statusReason: string | null; rowVersion: string };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export type MilestoneAction = 'report' | 'confirm' | 'send-back' | 'cancel';

const useLe = () => useLegalEntityStore((s) => s.current);

export function useMilestones(projectId?: number) {
  const le = useLe();
  return useQuery({ queryKey: ['ops', 'milestones', le, projectId], enabled: !!projectId,
    queryFn: ({ signal }) => http.get<Milestone[]>('/ops/milestones', { projectId }, signal) });
}
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['ops', 'projects', le], queryFn: ({ signal }) => http.get<{ items: ProjectOption[] }>('/prj/projects', { pageSize: 200 }, signal) });
}
function useOpsMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['ops'] }) });
}
export const useCreateMilestone = () =>
  useOpsMutation((v: { projectId: number; milestoneCode: string; milestoneName: string; plannedDate?: string }) => http.post<Milestone>('/ops/milestones', v));
export const useMilestoneAction = () =>
  useOpsMutation((v: { id: number; action: MilestoneAction; rowVersion: string; reason?: string; reachedDate?: string; evidenceDocumentId?: number }) =>
    http.post<Milestone>(`/ops/milestones/${v.id}/${v.action}`, v));

/** Actions offered for a milestone (the server checks again: the reporter never confirms their own report). */
export function milestoneActions(m: Pick<Milestone, 'status' | 'reportedBy'>, me: number | undefined,
  can: { manage: boolean; report: boolean; confirm: boolean }): MilestoneAction[] {
  const a: MilestoneAction[] = [];
  if (m.status === 'PLANNED') {
    if (can.report) a.push('report');
    if (can.manage) a.push('cancel');
  }
  if (m.status === 'REPORTED' && can.confirm) {
    if (m.reportedBy !== me) a.push('confirm');
    a.push('send-back');
  }
  return a;
}
