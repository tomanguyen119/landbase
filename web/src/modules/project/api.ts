import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type Phase = { id: number; projectId: number; phaseCode: string; phaseName: string; sortOrder: number; plannedStart: string | null; plannedEnd: string | null; status: string; rowVersion: string };
export type Subdivision = {
  id: number; projectId: number; phaseId: number | null; parentSubdivisionId: number | null; subdivisionCode: string; subdivisionName: string;
  subdivisionType: string; floorsAbove: number | null; floorsBelow: number | null; landAreaM2: number | null; sortOrder: number;
  salesGateLevel: string; salesGateChangedAt: string | null; status: string; rowVersion: string; children?: Subdivision[] | null;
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

/** ADR-104: change the project status (prj.project.status.change); the reason is required and audited. */
export function useChangeProjectStatus(projectId: number) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { status: string; reason: string; rowVersion: string }) => http.post<Project>(`/prj/projects/${projectId}/status`, v),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prj'] }),
  });
}
