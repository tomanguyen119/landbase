import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Milestone = { id: number; projectId: number; subdivisionId: number | null; milestoneCode: string; milestoneName: string; plannedDate: string | null;
  status: string; reachedDate: string | null; evidenceDocumentId: number | null; reportedBy: number | null; confirmedBy: number | null; confirmedAt: string | null;
  installmentsDated: number; note: string | null; statusReason: string | null; rowVersion: string;
  /** LD-026: the confirmed milestone this one corrects (a confirmed milestone is never revoked) and the units whose construction status moved. */
  correctsMilestoneId?: number | null; correctionReason?: string | null; unitsUpdated?: number };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export type MilestoneAction = 'report' | 'confirm' | 'send-back' | 'cancel' | 'correct';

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
  useOpsMutation((v: { projectId: number; milestoneCode: string; milestoneName: string; plannedDate?: string; subdivisionId?: number | null;
    correctsMilestoneId?: number; correctionReason?: string }) => http.post<Milestone>('/ops/milestones', v));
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
  // LD-026: a confirmed milestone is final; a mistake is corrected by a new milestone that names it.
  if (m.status === 'CONFIRMED' && can.manage) a.push('correct');
  return a;
}

// ---- LD-026: milestone code → CONSTRUCTION status of the units in a scope (applied when the milestone is confirmed). ----
export const CONSTRUCTION_TARGETS = ['FOUNDATION', 'STRUCTURE', 'FINISHING', 'INTERNAL_INSPECTION', 'AWAITING_ACCEPTANCE', 'TECHNICALLY_ACCEPTED'] as const;
export const MAP_SCOPES = ['PROJECT', 'SUBDIVISION', 'FLOOR_RANGE', 'UNITS'] as const;
export type MilestoneMap = { id: number; projectId: number; milestoneCode: string; constructionStatus: string; scopeType: string; subdivisionId: number | null;
  floorFrom: number | null; floorTo: number | null; isActive: boolean; note: string | null; propertyIds: number[]; rowVersion: string };
export type MilestoneMapInput = { projectId: number; milestoneCode: string; constructionStatus: string; scopeType: string; subdivisionId?: number | null;
  floorFrom?: number | null; floorTo?: number | null; propertyIds?: number[]; note?: string };

export function useMilestoneMaps(projectId?: number) {
  const le = useLe();
  return useQuery({ queryKey: ['ops', 'maps', le, projectId], enabled: !!projectId,
    queryFn: ({ signal }) => http.get<MilestoneMap[]>('/ops/milestone-maps', { projectId }, signal) });
}
export const useCreateMilestoneMap = () => useOpsMutation((v: MilestoneMapInput) => http.post<MilestoneMap>('/ops/milestone-maps', v));
export const useUpdateMilestoneMap = () =>
  useOpsMutation((v: { id: number; isActive: boolean; constructionStatus: string; note: string | null; rowVersion: string }) =>
    http.put<MilestoneMap>(`/ops/milestone-maps/${v.id}`, v));

/** "12, 14 15" → [12, 14, 15]; anything else is ignored. */
export const parseIds = (text: string) => [...new Set(text.split(/[\s,;]+/).map((x) => Number(x)).filter((n) => Number.isInteger(n) && n > 0))];
