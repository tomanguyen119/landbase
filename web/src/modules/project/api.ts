import { useQuery } from '@tanstack/react-query';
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
};
export type Member = { id: number; projectId: number; userId: number; projectRole: string; validFrom: string; validTo: string | null };

// Query keys always carry the legal-entity context (08 §8.3).
const useLe = () => useLegalEntityStore((s) => s.current);

export function useProjects(params: { search?: string; status?: string; page?: number }) {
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
