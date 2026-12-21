import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { FloorLayout } from '../../domain-ui/InventoryGrid';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type Phase = { id: number; projectId: number; phaseCode: string; phaseName: string; sortOrder: number; plannedStart: string | null; plannedEnd: string | null; status: string; rowVersion: string };
export type Subdivision = {
  id: number; projectId: number; phaseId: number | null; parentSubdivisionId: number | null; subdivisionCode: string; subdivisionName: string;
  subdivisionType: string; floorsAbove: number | null; floorsBelow: number | null; landAreaM2: number | null; sortOrder: number;
  salesGateLevel: string; salesGateChangedAt: string | null; status: string; rowVersion: string; children?: Subdivision[] | null;
  /** V180: floor layout (wings / corridor) of a building, or null. */
  layout?: FloorLayout | null;
};
export type Project = {
  id: number; legalEntityId: number; projectCode: string; projectName: string; shortName: string | null; projectType: string; provinceCode: string;
  wardCode: string | null; address: string | null; landAreaM2: number | null; grossFloorAreaM2: number | null; plannedUnits: number | null;
  projectDirectorUserId: number | null; startDate: string | null; expectedHandoverDate: string | null; status: string; description: string | null;
  createdAt: string; rowVersion: string; phases?: Phase[] | null; subdivisions?: Subdivision[] | null;
  /** ADR-093: names from the administrative unit list in force; INVALID = old / unknown code ("mã cũ"), fixed when the project is edited. */
  provinceName?: string | null; wardName?: string | null; addressCodeStatus?: 'NONE' | 'VALID' | 'INVALID' | null; addressCodeProblem?: string | null;
};
export type Member = { id: number; projectId: number; userId: number; projectRole: string; validFrom: string; validTo: string | null };

// Query keys always carry the legal-entity context (08 §8.3).
const useLe = () => useLegalEntityStore((s) => s.current);

export function useProjects(params: { search?: string; status?: string; page?: number } & Record<string, string | number | undefined>) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'projects', le, params],
    queryFn: ({ signal }) => http.get<Paged<Project>>('/prj/projects', { ...params, pageSize: 50 }, signal),
  });
}

export function useProject(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['prj', 'project', le, id], queryFn: ({ signal }) => http.get<Project>(`/prj/projects/${id}`, undefined, signal) });
}

export function useSubdivisionTree(id: number) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'subdivisions', le, id, 'tree'],
    queryFn: ({ signal }) => http.get<Subdivision[]>(`/prj/projects/${id}/subdivisions`, { tree: true }, signal),
  });
}

export function useMembers(id: number, enabled: boolean) {
  const le = useLe();
  return useQuery({ queryKey: ['prj', 'members', le, id], queryFn: ({ signal }) => http.get<Member[]>(`/prj/projects/${id}/members`, undefined, signal), enabled });
}

export const PROJECT_TYPES = ['RESIDENTIAL_APARTMENT', 'LANDED_HOUSING', 'LAND_PLOTS', 'MIXED_USE', 'RESORT', 'COMMERCIAL', 'INDUSTRIAL', 'OTHER'] as const;
export const SUBDIVISION_TYPES = ['ZONE', 'BLOCK', 'TOWER', 'STREET', 'FLOOR_GROUP', 'OTHER'] as const;

export type ProjectInput = {
  projectCode?: string; projectName: string; shortName: string | null; projectType: string; provinceCode: string; wardCode: string | null; address: string | null;
  landAreaM2: number | null; grossFloorAreaM2: number | null; plannedUnits: number | null; projectDirectorUserId: number | null; startDate: string | null;
  expectedHandoverDate: string | null; description: string | null; rowVersion?: string;
};
export type SubdivisionInput = {
  subdivisionCode: string; subdivisionName: string; subdivisionType: string; parentSubdivisionId: number | null; phaseId: number | null;
  floorsAbove: number | null; floorsBelow: number | null; landAreaM2: number | null; sortOrder: number | null; status: string; rowVersion?: string;
};

/** Create / edit a project (03 §3.7). The legal entity comes from the X-Legal-Entity-Id header; status changes go through /status. */
export function useSaveProject() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id?: number; body: ProjectInput }) =>
      v.id ? http.put<Project>(`/prj/projects/${v.id}`, v.body) : http.post<Project>('/prj/projects', v.body),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prj'] }),
  });
}

export const PHASE_STATUSES = ['PLANNED', 'ACTIVE', 'COMPLETED', 'CANCELLED'] as const;
export type PhaseInput = { phaseCode: string; phaseName: string; sortOrder?: number; plannedStart?: string | null; plannedEnd?: string | null; status: string; rowVersion?: string };
/** Create / edit a phase (prj.structure.manage). */
export function useSavePhase(projectId: number) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id?: number; body: PhaseInput }) =>
      v.id ? http.put<Phase>(`/prj/projects/${projectId}/phases/${v.id}`, v.body) : http.post<Phase>(`/prj/projects/${projectId}/phases`, v.body),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prj'] }),
  });
}

/** Create / edit a subdivision. The sales gate level is not a field: only an approved M05 decision moves it. */
export function useSaveSubdivision(projectId: number) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id?: number; body: SubdivisionInput }) =>
      v.id
        ? http.put<Subdivision>(`/prj/projects/${projectId}/subdivisions/${v.id}`, v.body)
        : http.post<Subdivision>(`/prj/projects/${projectId}/subdivisions`, v.body),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prj'] }),
  });
}

export type FloorLayoutInput = { corridorLabel: string; wings: { code: string; name: string; fromUnit: string; toUnit: string; note: string | null }[] };

/** V180: saves (layout null: clears) the floor layout of a building; the grid of the inventory follows. */
export function useSaveSubdivisionLayout(projectId: number) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number; layout: FloorLayoutInput | null; rowVersion: string }) =>
      http.put<Subdivision>(`/prj/projects/${projectId}/subdivisions/${v.id}/layout`, { layout: v.layout, rowVersion: v.rowVersion }),
    onSettled: () => Promise.all([qc.invalidateQueries({ queryKey: ['prj'] }), qc.invalidateQueries({ queryKey: ['prop', 'grid'] })]),
  });
}

/** ADR-113: statuses the project may move to now – the server's machine (standard or the tenant's PRJ_STATUS_TRANSITIONS rule). */
export function useProjectStatusTargets(projectId: number) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'status-targets', le, projectId],
    queryFn: ({ signal }) => http.get<string[]>(`/prj/projects/${projectId}/status-targets`, undefined, signal),
  });
}

/** ADR-104: change the project status (prj.project.status.change); the reason is required and audited. */
export function useChangeProjectStatus(projectId: number) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { status: string; reason: string; rowVersion: string }) => http.post<Project>(`/prj/projects/${projectId}/status`, v),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prj'] }),
  });
}

// ---- Read-only facts from other modules for the project page (wave 2, a13). Existing endpoints only; each is gated by its own permission. ----
export type ProjectLegalDocument = {
  id: number; projectId: number; subdivisionId: number | null; typeName: string; category: string; documentNo: string; issuedDate: string;
  expiryDate: string | null; status: string; isExpired: boolean; daysToExpiry: number | null;
};
/** Legal documents of the project (lgl.document.view): GET /lgl/legal-documents?projectId. */
export function useProjectLegalDocuments(projectId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'legal-documents', le, projectId],
    queryFn: ({ signal }) => http.get<Paged<ProjectLegalDocument>>('/lgl/legal-documents', { projectId, page: 1, pageSize: 100 }, signal),
    enabled,
  });
}

export type ProjectBudgetComparison = {
  projectId: number; budgetId: number | null; versionNo: number | null; budgetAmount: number; committedAmount: number; actualAmount: number;
  paidAmount: number; receivedAmount: number; remainingAmount: number; committedPercent: number | null; orderCount: number; overBudget: boolean;
};
/** LD-020 budget measures of the project (bud.budget.view): GET /bud/projects/{id}/comparison. */
export function useProjectBudget(projectId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'budget-comparison', le, projectId],
    queryFn: ({ signal }) => http.get<ProjectBudgetComparison>(`/bud/projects/${projectId}/comparison`, undefined, signal),
    enabled,
  });
}

export type ProjectInvestmentCase = {
  id: number; caseNo: string; title: string; projectId: number | null; totalInvestment: number; expectedRevenue: number; expectedProfit: number;
  irrPct: number | null; paybackMonths: number | null; status: string; approvedAt: string | null;
};
/**
 * Investment cases (phương án đầu tư, ADR-035) linked to the project (ivm.case.view): GET /ivm/cases.
 * Figures are those entered from the feasibility study (BQ-151).
 */
export function useProjectInvestmentCases(projectId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'investment-cases', le, projectId],
    // A02: the server filters by projectId; the client filter stays as a guard for older servers.
    queryFn: ({ signal }) => http.get<ProjectInvestmentCase[]>('/ivm/cases', { projectId }, signal),
    select: (cases) => cases.filter((c) => c.projectId === projectId && c.status !== 'CANCELLED'),
    enabled,
  });
}

/** The approved case whose figures headline the project: the most recently approved one (cases are never summed – they are alternatives, not parts). */
export function headlineCase<T extends { status: string; approvedAt: string | null; id: number }>(cases: T[]): T | null {
  const approved = cases.filter((c) => c.status === 'APPROVED');
  approved.sort((a, b) => (b.approvedAt ?? '').localeCompare(a.approvedAt ?? '') || b.id - a.id);
  return approved[0] ?? null;
}

export type InventoryCountRow = { subdivisionId: number; subdivisionCode: string; propertyTypeId: number; propertyTypeCode: string; status: string; count: number };
/** Units of the project by current sales status (prop.property.view): GET /prop/inventory/summary?dimension=SALES. */
export function useProjectSalesMix(projectId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'sales-mix', le, projectId],
    queryFn: ({ signal }) => http.get<InventoryCountRow[]>('/prop/inventory/summary', { projectId, dimension: 'SALES' }, signal),
    enabled,
    staleTime: 30_000,
  });
}

/** Count per status of the summary rows, in descending count order. */
export function countByStatus(rows: { status: string; count: number }[]): { status: string; count: number }[] {
  const m = new Map<string, number>();
  for (const r of rows) m.set(r.status, (m.get(r.status) ?? 0) + r.count);
  return [...m.entries()].map(([status, count]) => ({ status, count })).sort((a, b) => b.count - a.count || a.status.localeCompare(b.status));
}

// ---- ADR-113 (audit A02): project lifecycle stages + gate checklist. The server enforces every rule; the UI only offers the allowed actions. ----
export type StageCheck = {
  id: number; stageId: number; projectId: number; checkCode: string; checkName: string; sortOrder: number; isRequired: boolean; requiresEvidence: boolean;
  status: 'PENDING' | 'DONE' | 'NOT_APPLICABLE' | string; evidenceDocumentId: number | null; doneBy: number | null; doneAt: string | null; note: string | null;
  rowVersion: string;
};
export type LifecycleStage = {
  id: number; projectId: number; stageCode: string; stageName: string; sortOrder: number; plannedStart: string | null; plannedEnd: string | null;
  actualStart: string | null; actualEnd: string | null; ownerUserId: number | null;
  status: 'NOT_STARTED' | 'IN_PROGRESS' | 'PENDING_APPROVAL' | 'COMPLETED' | 'SKIPPED' | string;
  completedBy: number | null; completedAt: string | null; statusReason: string | null; note: string | null; rowVersion: string; checks: StageCheck[];
  openRequiredChecks: number;
  /** LD-041: closing needs a second person; the stage this one adjusts; who asked to close it and when. */
  requiresSecondApproval?: boolean; adjustsStageId?: number | null; closeRequestedBy?: number | null; closeRequestedAt?: string | null;
};
export type Lifecycle = {
  projectId: number; projectStatus: string; stages: LifecycleStage[]; currentStageCode: string | null; completedStages: number; skippedStages: number;
  totalStages: number;
};
export type StageAction = 'START' | 'COMPLETE' | 'SKIP' | 'WITHDRAW' | 'ADJUST';

/** GET /prj/projects/{id}/lifecycle (prj.project.view). */
export function useLifecycle(projectId: number) {
  const le = useLe();
  return useQuery({
    queryKey: ['prj', 'lifecycle', le, projectId],
    queryFn: ({ signal }) => http.get<Lifecycle>(`/prj/projects/${projectId}/lifecycle`, undefined, signal),
  });
}

function useLifecycleMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSettled: () => qc.invalidateQueries({ queryKey: ['prj', 'lifecycle'] }) });
}
/** Creates the suggested stages and checks (only when the project has none – PRJ_LIFECYCLE_EXISTS). */
export const useInitLifecycle = (projectId: number) =>
  useLifecycleMutation(() => http.post<Lifecycle>(`/prj/projects/${projectId}/lifecycle/init`, {}));
/** Adds a stage of the enterprise's own (e.g. bank financing). */
export const useAddStage = (projectId: number) =>
  useLifecycleMutation((v: { stageCode: string; stageName: string; plannedStart?: string | null; plannedEnd?: string | null }) =>
    http.post<LifecycleStage>(`/prj/projects/${projectId}/lifecycle/stages`, v));
/** START | COMPLETE | SKIP | WITHDRAW; SKIP and WITHDRAW need a reason (ADJUST goes through useAdjustStage). */
export const useStageTransition = (projectId: number) =>
  useLifecycleMutation((v: { stageId: number; action: StageAction; reason?: string; rowVersion: string }) =>
    http.post<LifecycleStage>(`/prj/projects/${projectId}/lifecycle/stages/${v.stageId}/transition`, { action: v.action, reason: v.reason, rowVersion: v.rowVersion }));
/** PENDING | DONE (evidence document when required) | NOT_APPLICABLE (note required). */
export const useCheckStatus = (projectId: number) =>
  useLifecycleMutation((v: { stageId: number; checkId: number; status: string; note?: string; evidenceDocumentId?: number | null; rowVersion: string }) =>
    http.post<StageCheck>(`/prj/projects/${projectId}/lifecycle/stages/${v.stageId}/checks/${v.checkId}/status`,
      { status: v.status, note: v.note, evidenceDocumentId: v.evidenceDocumentId ?? null, rowVersion: v.rowVersion }));
/** LD-041: a closed stage is corrected by a linked adjustment stage (reason ≥ 5 characters). */
export const useAdjustStage = (projectId: number) =>
  useLifecycleMutation((v: { stageId: number; reason: string; stageName?: string }) =>
    http.post<LifecycleStage>(`/prj/projects/${projectId}/lifecycle/stages/${v.stageId}/adjustment`, { reason: v.reason, stageName: v.stageName }));

// ---- LD-041: stage templates per project type (tenant data; the standard template until customised). ----
export type StageTemplateCheck = { code: string; name: string; isRequired: boolean; requiresEvidence: boolean };
export type StageTemplateStage = {
  id: number | null; stageCode: string; stageName: string; sortOrder: number; requiresSecondApproval: boolean; isActive: boolean;
  checks: StageTemplateCheck[]; rowVersion: string | null;
};
export type StageTemplate = { projectType: string; customized: boolean; stages: StageTemplateStage[] };

export function useStageTemplate(projectType: string) {
  return useQuery({
    queryKey: ['prj', 'stage-template', projectType], enabled: !!projectType,
    queryFn: ({ signal }) => http.get<StageTemplate>(`/prj/stage-templates/${projectType}`, undefined, signal),
  });
}
function useTemplateMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSettled: () => qc.invalidateQueries({ queryKey: ['prj', 'stage-template'] }) });
}
/** Copies the standard template into the tenant's data so it can be edited. */
export const useCustomizeTemplate = () =>
  useTemplateMutation((projectType: string) => http.post<StageTemplate>(`/prj/stage-templates/${projectType}/customize`, {}));
/** Changes one stage of the tenant's template (name, order, active, second approval). */
export const useSaveTemplateStage = () =>
  useTemplateMutation((v: { id: number; stageName: string; sortOrder: number; requiresSecondApproval: boolean; isActive: boolean; rowVersion: string }) =>
    http.put<StageTemplateStage>(`/prj/stage-templates/stages/${v.id}`, v));
