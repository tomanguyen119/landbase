import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/** Organisation chart of M02 slice 1 (ADR-074): departments (tree, head), positions, employee profiles (department, position, direct manager). */
export type Department = { id: number; legalEntityId: number; parentDepartmentId: number | null; departmentCode: string; departmentName: string;
  headUserId: number | null; headName: string | null; sortOrder: number; isActive: boolean; employeeCount: number; rowVersion: string };
export type Position = { id: number; positionCode: string; positionName: string; description: string | null; isActive: boolean; employeeCount: number;
  rowVersion: string };
export type Employee = { id: number; userId: number; userName: string | null; fullName: string | null; employeeCode: string; departmentId: number;
  departmentName: string; legalEntityId: number; positionId: number | null; positionName: string | null; managerUserId: number | null;
  managerName: string | null; startDate: string; status: 'ACTIVE' | 'LEFT'; leftDate: string | null; rowVersion: string };
export type Colleague = { id: number; userName: string; fullName: string };

const useLe = () => useLegalEntityStore((s) => s.current);

export function useDepartments() {
  const le = useLe();
  return useQuery({ queryKey: ['hr', 'departments', le], queryFn: ({ signal }) => http.get<Department[]>('/hr/departments', undefined, signal) });
}
export function usePositions() {
  return useQuery({ queryKey: ['hr', 'positions'], queryFn: ({ signal }) => http.get<Position[]>('/hr/positions', undefined, signal) });
}
export function useEmployees(params: { departmentId?: number; status?: string; q?: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['hr', 'employees', le, params],
    queryFn: ({ signal }) => http.get<{ items: Employee[]; total: number }>('/hr/employees', { ...params, pageSize: 200 }, signal) });
}
/** Internal colleagues by name (identity directory; names only). */
export const useColleagues = (q: string) => useQuery({ queryKey: ['core', 'user-directory', q], enabled: q.trim().length >= 2,
  queryFn: ({ signal }) => http.get<Colleague[]>('/core/user-directory', { q: q.trim() }, signal) });

function useHrMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['hr'] }) });
}
export type DepartmentForm = { parentDepartmentId: number | null; departmentCode: string; departmentName: string; headUserId: number | null;
  sortOrder: number; isActive: boolean };
export const useSaveDepartment = () =>
  useHrMutation((v: DepartmentForm & { id?: number; rowVersion?: string }) =>
    v.id ? http.put<Department>(`/hr/departments/${v.id}`, v) : http.post<Department>('/hr/departments', v));
export const useSavePosition = () =>
  useHrMutation((v: { id?: number; rowVersion?: string; positionCode: string; positionName: string; description?: string | null; isActive?: boolean }) =>
    v.id ? http.put<Position>(`/hr/positions/${v.id}`, v) : http.post<Position>('/hr/positions', v));
export type EmployeeForm = { userId: number | null; employeeCode: string; departmentId: number | null; positionId: number | null;
  managerUserId: number | null; startDate: string; status: 'ACTIVE' | 'LEFT'; leftDate: string | null };
export const useSaveEmployee = () =>
  useHrMutation((v: EmployeeForm & { id?: number; rowVersion?: string }) =>
    v.id ? http.put<Employee>(`/hr/employees/${v.id}`, v) : http.post<Employee>('/hr/employees', v));

export type TreeRow = Department & { depth: number };

/** Departments in tree order (parent before children, siblings by sort order then code) with their depth; orphans become roots. */
export function departmentTree(list: Department[]): TreeRow[] {
  const ids = new Set(list.map((d) => d.id));
  const children = new Map<number | null, Department[]>();
  for (const d of list) {
    const p = d.parentDepartmentId != null && ids.has(d.parentDepartmentId) ? d.parentDepartmentId : null;
    children.set(p, [...(children.get(p) ?? []), d]);
  }
  const out: TreeRow[] = [];
  const seen = new Set<number>();
  const walk = (parent: number | null, depth: number) => {
    const kids = (children.get(parent) ?? []).sort((a, b) => a.sortOrder - b.sortOrder || a.departmentCode.localeCompare(b.departmentCode));
    for (const d of kids) {
      if (seen.has(d.id)) continue;
      seen.add(d.id);
      out.push({ ...d, depth });
      walk(d.id, depth + 1);
    }
  };
  walk(null, 0);
  return out;
}

/** The department and all its descendants – never valid as its new parent (the server refuses the cycle too). */
export function descendantsOf(list: Department[], id: number): Set<number> {
  const out = new Set<number>([id]);
  let grew = true;
  while (grew) {
    grew = false;
    for (const d of list)
      if (d.parentDepartmentId != null && out.has(d.parentDepartmentId) && !out.has(d.id)) { out.add(d.id); grew = true; }
  }
  return out;
}

