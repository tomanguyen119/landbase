import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import type { Inspection, resultPayload } from './inspection';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type HandoverPlan = {
  id: number; planNo: string; legalEntityId: number; projectId: number; planName: string; plannedStart: string; plannedEnd: string; ownerUserId: number;
  note: string | null; status: string; submittedBy: number | null; submittedAt: string | null; approvedBy: number | null; approvedAt: string | null;
  closeReason: string | null; createdBy: number | null; createdAt: string; itemCount: number; handedOverCount: number; rowVersion: string;
};
export type CheckResult = {
  requirementCode: string; groupCode: string; evaluationMode: 'AUTO' | 'MANUAL'; result: 'PASS' | 'FAIL' | 'NOT_CHECKED' | 'NOT_APPLICABLE';
  message: string | null; evidenceJson: string | null; evidenceDocumentId: number | null; shortfallAmount: number | null; note: string | null;
};
export type EligibilityCheck = {
  id: number; itemId: number; checkNo: number; asOfDate: string; outcome: 'PASS' | 'FAIL' | 'INCOMPLETE'; shortfallAmount: number;
  financialRuleVersionId: number | null; status: 'DRAFT' | 'CONFIRMED' | 'SUPERSEDED'; createdBy: number | null; createdAt: string;
  confirmedBy: number | null; confirmedAt: string | null; results: CheckResult[];
};
export type HandoverMinutes = {
  id: number; minutesNo: string; itemId: number; handoverDate: string; handoverAreaM2: number | null; electricMeterReading: number | null;
  waterMeterReading: number | null; keysCount: number | null; accessCardsCount: number | null; customerOpinion: string | null;
  developerOpinion: string | null; developerSignerUserId: number; signingAuthorityId: number | null; signatureMethod: string; signedDocumentId: number;
  outstandingDefectIdsJson: string | null; remediationCommitment: string | null;
  status: 'SIGNED' | 'VOIDED'; voidReason: string | null; voidedBy: number | null; voidedAt: string | null; createdBy: number | null; createdAt: string;
};
export type HandoverItem = {
  id: number; planId: number; planNo: string; legalEntityId: number; projectId: number; propertyId: number; propertyCode: string | null;
  transactionId: number; transactionNo: string | null; contractId: number; contractNo: string | null; customerId: number; attemptNo: number;
  plannedDate: string | null; status: string; isActive: boolean; latestEligibilityCheckId: number | null; appointmentAt: string | null;
  appointmentLocation: string | null; noticeChannel: string | null; noticeSentAt: string | null; noticeDocumentId: number | null;
  inspectionStartedAt: string | null; inspectionNote: string | null; actualHandoverAt: string | null; completedBy: number | null;
  reasonCode: string | null; reason: string | null; postponedUntil: string | null; createdBy: number | null; createdAt: string; rowVersion: string;
  latestCheck: EligibilityCheck | null; checks: EligibilityCheck[]; minutes: HandoverMinutes[];
  inspections: InspectionSummary[]; defects: DefectSummary[];
  history: { fromStatus: string; toStatus: string; reason: string | null; sourceType: string | null; sourceId: number | null; createdAt: string }[];
};
export type InspectionSummary = {
  id: number; inspectionNo: string; inspectionKind: string; status: string; outcome: string | null; startedAt: string; completedAt: string | null;
  inspectorUserId: number;
};
export type DefectSummary = {
  id: number; defectNo: string; categoryCode: string; severity: string; blocksHandover: boolean; status: string; description: string;
  dueDate: string | null; responsibleUserId: number | null;
};
export type Defect = DefectSummary & {
  propertyId: number; itemId: number | null; lastFixedBy: number | null; createdBy: number | null; isOverdue: boolean; rowVersion: string;
  locationArea: string | null; closeNote: string | null;
  actions: { seqNo: number; actionType: string; fromStatus: string | null; toStatus: string; note: string | null; performedBy: number; createdAt: string }[];
  photos: { id: number; documentId: number; phase: string; createdAt: string }[];
};
export type DefectCategory = { id: number; categoryCode: string; categoryName: string; defaultSeverity: string; slaDays: number | null; isActive: boolean };
export const SEVERITIES = ['MINOR', 'MAJOR', 'CRITICAL'] as const;
export const OPEN_DEFECT = ['NEW', 'ASSIGNED', 'IN_PROGRESS', 'AWAITING_VERIFICATION', 'DONE', 'FAILED_VERIFICATION', 'ON_HOLD'];
export type Requirement = { code: string; group: string; mode: 'AUTO' | 'MANUAL'; name: string; description: string };
export type ProjectOption = { id: number; projectCode: string; projectName: string };

export const PLAN_STATUSES = ['DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'IN_PROGRESS', 'COMPLETED', 'CANCELLED'] as const;
export const ITEM_STATUSES = [
  'PENDING_ELIGIBILITY', 'NOT_ELIGIBLE', 'ELIGIBLE', 'AWAITING_REGISTRATION', 'SCHEDULED', 'NOTIFIED', 'INSPECTING', 'MINUTES_DRAFTING', 'HANDED_OVER_WITH_DEFECTS', 'HANDED_OVER',
  'REFUSED', 'POSTPONED', 'APPOINTMENT_CANCELLED',
] as const;
export const NOTICE_CHANNELS = ['PAPER', 'EMAIL', 'SMS', 'ZALO', 'PORTAL'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);

export function usePlans(params: { projectId?: number; status?: string; page?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'plans', le, params], queryFn: ({ signal }) => http.get<Paged<HandoverPlan>>('/hdo/plans', params, signal) });
}
export function usePlan(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'plan', le, id], queryFn: ({ signal }) => http.get<HandoverPlan>(`/hdo/plans/${id}`, undefined, signal) });
}
export function useItems(params: { planId?: number; transactionId?: number; status?: string; page?: number }, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'items', le, params], queryFn: ({ signal }) => http.get<Paged<HandoverItem>>('/hdo/items', params, signal),
    enabled });
}
export function useItem(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'item', le, id], queryFn: ({ signal }) => http.get<HandoverItem>(`/hdo/items/${id}`, undefined, signal) });
}
export function useRequirements() {
  return useQuery({ queryKey: ['hdo', 'requirements'], queryFn: ({ signal }) => http.get<Requirement[]>('/hdo/requirements', undefined, signal),
    staleTime: Infinity });
}
/** Projects for the plan form (read through the API – web modules do not import each other). */
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'projects', le],
    queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal) });
}

/** Handover steps move the property, the deal and the schedule too: refresh them all. */
function useHdoMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: fn,
    onSuccess: () => {
      for (const key of ['hdo', 'prop', 'sal', 'col', 'wf']) void qc.invalidateQueries({ queryKey: [key] });
    },
  });
}

export type PlanInput = { projectId: number; planName: string; plannedStart: string; plannedEnd: string; ownerUserId: number; note?: string };
export const useCreatePlan = () => useHdoMutation((v: PlanInput) => http.post<HandoverPlan>('/hdo/plans', v));
export const usePlanAction = () =>
  useHdoMutation((v: { id: number; action: 'submit' | 'cancel'; rowVersion: string; reason?: string }) =>
    http.post<HandoverPlan>(`/hdo/plans/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useAddItem = () =>
  useHdoMutation((v: { planId: number; transactionId: number; plannedDate?: string }) =>
    http.post<HandoverItem>(`/hdo/plans/${v.planId}/items`, { transactionId: v.transactionId, plannedDate: v.plannedDate }));

export type ManualInput = { requirementCode: string; result: string; note?: string; evidenceDocumentId?: number };
export const usePrepareCheck = () =>
  useHdoMutation((v: { itemId: number; manual: ManualInput[] }) => http.post<HandoverItem>(`/hdo/items/${v.itemId}/eligibility-checks`, { manual: v.manual }));
export const useConfirmCheck = () => useHdoMutation((checkId: number) => http.post<HandoverItem>(`/hdo/eligibility-checks/${checkId}/confirm`, {}));

export type ItemStep =
  | { kind: 'invite' | 'start-inspection' | 'recheck' | 'complete'; body: Record<string, never> }
  | { kind: 'schedule'; body: { appointmentAt: string; location: string } }
  | { kind: 'notify'; body: { channel: string; sentAt: string; noticeDocumentId: number } }
  | { kind: 'finish-inspection'; body: { note?: string } }
  | { kind: 'refuse' | 'cancel-appointment'; body: { reason: string; reasonCode?: string } }
  | { kind: 'postpone'; body: { reason: string; postponedUntil?: string } }
  | { kind: 'minutes'; body: MinutesInput };
export type MinutesInput = {
  handoverDate: string; handoverAreaM2?: number; electricMeterReading?: number; waterMeterReading?: number; keysCount?: number;
  accessCardsCount?: number; customerOpinion?: string; remediationCommitment?: string; developerOpinion?: string; developerSignerUserId: number; signedDocumentId: number;
};
export const useItemStep = () =>
  useHdoMutation((v: { id: number; rowVersion: string; step: ItemStep }) =>
    http.post<HandoverItem>(`/hdo/items/${v.id}/${v.step.kind}`, { ...v.step.body, rowVersion: v.rowVersion }));
export const useVoidMinutes = () =>
  useHdoMutation((v: { minutesId: number; reason: string }) => http.post<HandoverItem>(`/hdo/minutes/${v.minutesId}/void`, { reason: v.reason }));

export function useDefect(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'defect', le, id], enabled: id !== null,
    queryFn: ({ signal }) => http.get<Defect>(`/hdo/defects/${id}`, undefined, signal) });
}
export function useDefectCategories() {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'categories', le], staleTime: 300_000,
    queryFn: ({ signal }) => http.get<DefectCategory[]>('/hdo/defect-categories', { activeOnly: true }, signal) });
}
export type DefectCreate = { itemId: number; categoryCode: string; severity: string; description: string; blocksHandover: boolean; locationArea?: string;
  photoDocumentIds: number[] };
export const useCreateDefect = () => useHdoMutation((v: DefectCreate) => http.post<Defect>('/hdo/defects', v));
export type DefectAction = 'assign' | 'start' | 'fix' | 'verify' | 'close' | 'hold' | 'resume' | 'cancel';
export const useDefectAction = () =>
  useHdoMutation((v: { id: number; action: DefectAction; body: { rowVersion: string; note?: string; responsibleUserId?: number; pass?: boolean;
    photoDocumentIds?: number[] } }) => http.post<Defect>(`/hdo/defects/${v.id}/${v.action}`, v.body));

/** Versioned inspection checklists (ADR-023): a draft is edited freely, activating it retires the previous active version of the same code. */
export type ChecklistItem = { id?: number; seqNo: number; areaCode: string; itemCode: string; itemName: string; criteria: string | null; resultType: string;
  unit: string | null; minValue: number | null; maxValue: number | null; photoRequired: string; defaultCategoryCode: string | null; isMandatory: boolean };
export type ChecklistTemplate = { id: number; templateCode: string; versionNo: number; templateName: string; purpose: string; projectId: number | null; status: string;
  activatedAt: string | null; createdAt: string; rowVersion: string; items: ChecklistItem[] };
export const useChecklistTemplates = (status: string) => useQuery({ queryKey: ['hdo', 'templates', status],
  queryFn: ({ signal }) => http.get<ChecklistTemplate[]>('/hdo/checklist-templates', { status: status || undefined }, signal) });
export const useChecklistTemplate = (id: number | null) => useQuery({ queryKey: ['hdo', 'template', id], enabled: !!id,
  queryFn: ({ signal }) => http.get<ChecklistTemplate>(`/hdo/checklist-templates/${id}`, undefined, signal) });
type TemplateInput = { templateCode: string; templateName: string; purpose: string; projectId: number | null; items: ChecklistItem[]; rowVersion?: string };
export const useSaveChecklistTemplate = () => useHdoMutation((v: { id: number | null; body: TemplateInput }) =>
  v.id ? http.put<ChecklistTemplate>(`/hdo/checklist-templates/${v.id}`, v.body) : http.post<ChecklistTemplate>('/hdo/checklist-templates', v.body));
export const useChecklistTemplateAction = () => useHdoMutation((v: { id: number; action: 'activate' | 'retire'; rowVersion: string }) =>
  http.post<ChecklistTemplate>(`/hdo/checklist-templates/${v.id}/${v.action}`, { rowVersion: v.rowVersion }));

/** A new blank checklist line numbered after the existing ones. */
export const blankChecklistItem = (items: ChecklistItem[]): ChecklistItem => ({ seqNo: items.reduce((m, x) => Math.max(m, x.seqNo), 0) + 1, areaCode: '', itemCode: '',
  itemName: '', criteria: null, resultType: 'PASS_FAIL', unit: null, minValue: null, maxValue: null, photoRequired: 'ON_FAIL', defaultCategoryCode: null, isMandatory: true });

// ---- Checklist inspections of a unit (ADR-104 screen on the existing API, hdo.inspection.perform) ----
export function useInspection(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: ['hdo', 'inspection', le, id], enabled: id !== null,
    queryFn: ({ signal }) => http.get<Inspection>(`/hdo/inspections/${id}`, undefined, signal) });
}
export const useStartInspection = () =>
  useHdoMutation((v: { itemId: number; templateId: number; inspectionKind: string; note?: string }) =>
    http.post<Inspection>(`/hdo/items/${v.itemId}/inspections`, { templateId: v.templateId, inspectionKind: v.inspectionKind, note: v.note }));
export const useRecordResults = () =>
  useHdoMutation((v: { id: number; rowVersion: string; results: ReturnType<typeof resultPayload>[] }) =>
    http.put<Inspection>(`/hdo/inspections/${v.id}/results`, { rowVersion: v.rowVersion, results: v.results }));
export const useInspectionAction = () =>
  useHdoMutation((v: { id: number; action: 'complete' | 'cancel'; rowVersion: string; note?: string; reason?: string }) =>
    http.post<Inspection>(`/hdo/inspections/${v.id}/${v.action}`, { rowVersion: v.rowVersion, note: v.note, reason: v.reason }));
