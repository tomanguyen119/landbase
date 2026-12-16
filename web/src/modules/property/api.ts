import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { PropertyStatuses } from '../../domain-ui/PropertyStatusStrip';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export type SubdivisionOption = { id: number; subdivisionCode: string; subdivisionName: string; salesGateLevel: string };

export type Property = {
  id: number; legalEntityId: number; projectId: number; phaseId: number | null; subdivisionId: number; propertyCode: string; propertyTypeId: number;
  propertyTypeCode: string; category: string; floorNo: string | null; unitNo: string | null; direction: string | null; viewDescription: string | null;
  bedrooms: number | null; bathrooms: number | null; netAreaM2: number | null; grossAreaM2: number | null; landAreaM2: number | null;
  constructionAreaM2: number | null; floorAreaM2: number | null; priceAreaBasis: string; landUseTerm: string | null; landUseExpiry: string | null;
  statuses: PropertyStatuses; statusVersion: number; openDefectCount: number; openWarrantyRequestCount: number; openComplaintCount: number;
  eligibilityFailed: boolean; lockReason: string | null; foreignBuyerEligible: boolean; rowVersion: string;
};
export type GridCell = { propertyId: number; propertyCode: string; unitNo: string | null; propertyTypeCode: string; netAreaM2: number | null; statuses: PropertyStatuses; status: string; openDefectCount: number };
export type InventoryGrid = { projectId: number; subdivisionId: number | null; colorBy: string; floors: { floorNo: string; cells: GridCell[] }[]; counts: Record<string, number> };
export type StatusHistory = {
  id: number; dimension: string; fromStatus: string; toStatus: string; changeKind: string; triggerKind: string; sourceModule: string; sourceType: string | null;
  sourceId: number | null; reasonCode: string | null; reason: string | null; effectiveAt: string; createdAt: string; changedBy: number | null;
  changedByType: string; statusVersion: number;
};
export type StatusChangeResult = { propertyId: number; dimension: string; fromStatus: string; toStatus: string; statusVersion: number; warnings: { constraintCode: string; message: string }[] };

const useLe = () => useLegalEntityStore((s) => s.current);

// Projects and subdivisions are read through the prj API (08 §8.1: a module never imports another module's code).
export function useProjectOptions() {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'project-options', le],
    queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal).then((r) => r.items),
    staleTime: 60_000,
  });
}

export function useSubdivisionOptions(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'subdivision-options', le, projectId],
    queryFn: ({ signal }) => http.get<SubdivisionOption[]>(`/prj/projects/${projectId}/subdivisions`, undefined, signal),
    enabled: projectId !== null,
    staleTime: 60_000,
  });
}

export function useInventoryGrid(projectId: number | null, subdivisionId: number | null, colorBy: string) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'grid', le, projectId, subdivisionId, colorBy],
    queryFn: ({ signal }) => http.get<InventoryGrid>('/prop/inventory/grid', { projectId, subdivisionId, colorBy }, signal),
    enabled: projectId !== null,
    staleTime: 30_000,
  });
}

export function useProperties(params: Record<string, string | number | undefined>) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'properties', le, params],
    queryFn: ({ signal }) => http.get<Paged<Property>>('/prop/properties', params, signal),
  });
}

export function useProperty(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['prop', 'property', le, id], queryFn: ({ signal }) => http.get<Property>(`/prop/properties/${id}`, undefined, signal) });
}

export function useStatusHistory(id: number) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'history', le, id],
    queryFn: ({ signal }) => http.get<StatusHistory[]>(`/prop/properties/${id}/status-history`, undefined, signal),
  });
}

/** Lock / unlock (10 §5.1): reason mandatory; rowVersion guards against editing a stale view (409 CONCURRENCY_CONFLICT). */
export function useLockMutation(id: number) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { lock: boolean; reason: string; rowVersion: string }) =>
      http.post<StatusChangeResult>(`/prop/properties/${id}/${v.lock ? 'lock' : 'unlock'}`, { reason: v.reason, rowVersion: v.rowVersion }),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prop'] }),
  });
}
