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
  eligibilityFailed: boolean; lockReason: string | null; foreignBuyerEligible: boolean; attributes?: unknown; rowVersion: string;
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

// ---- Property create/edit (03 §3.8) ----
export type PropertyType = { id: number; typeCode: string; typeName: string; category: string; isResidential: boolean; defaultAreaBasis: string; status: string; rowVersion: string };
export type PropertyInput = {
  projectId: number; phaseId: number | null; subdivisionId: number; propertyCode: string; propertyTypeId: number; floorNo: string | null; unitNo: string | null;
  direction: string | null; viewDescription: string | null; bedrooms: number | null; bathrooms: number | null; netAreaM2: number | null; grossAreaM2: number | null;
  landAreaM2: number | null; constructionAreaM2: number | null; floorAreaM2: number | null; priceAreaBasis: string | null; landUseTerm: string | null;
  landUseExpiry: string | null; foreignBuyerEligible: boolean; attributes?: unknown; rowVersion?: string;
};
export const AREA_BASES = ['NET', 'GROSS', 'LAND', 'FLOOR', 'LUMPSUM'] as const;

export function usePropertyTypes() {
  const le = useLe();
  return useQuery({ queryKey: ['prop', 'types', le], queryFn: ({ signal }) => http.get<PropertyType[]>('/prop/property-types', undefined, signal), staleTime: 60_000 });
}

export function useSaveProperty() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id?: number; body: PropertyInput }) =>
      v.id ? http.put<Property>(`/prop/properties/${v.id}`, v.body) : http.post<Property>('/prop/properties', v.body),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prop'] }),
  });
}

// ---- Price lists (03 §3.9) ----
export type PriceVersion = {
  id: number; priceListId: number; projectId: number; versionNo: number; effectiveFrom: string; effectiveTo: string | null; status: string;
  submittedBy: number | null; submittedAt: string | null; approvedBy: number | null; approvedAt: string | null; activatedAt: string | null;
  pricingNote: string | null; lineCount: number; totalValueExVat: number | null; totalPrice: number | null; ruleVersionsJson: string | null;
  calculatedAt: string | null; createdBy: number | null; masked: boolean; rowVersion: string;
};
export type PriceList = {
  id: number; legalEntityId: number; projectId: number; priceListCode: string; priceListName: string; subdivisionId: number | null; currencyCode: string;
  status: string; activeVersionId: number | null; activeVersionNo: number | null; rowVersion: string; versions?: PriceVersion[] | null;
};
export type PriceLine = {
  id: number; propertyId: number; propertyCode: string; floorNo: string | null; unitNo: string | null; priceAreaBasis: string; area: number | null;
  unitPriceExVat: number | null; priceExVat: number; landValueDeductible: number; vatBase: number; vatAmount: number; priceIncVat: number;
  maintenanceFee: number; totalPrice: number; salesStatus: string; note: string | null;
};
export type PriceLineInput = { propertyId: number; unitPriceExVat: number | null; priceExVat: number | null; landValueDeductible: number | null; note: string | null };
export type ActivePrice = {
  propertyId: number; priceListId: number; priceListCode: string; priceListVersionId: number; versionNo: number; effectiveFrom: string;
  unitPriceExVat: number | null; priceExVat: number; landValueDeductible: number; vatAmount: number; priceIncVat: number; maintenanceFee: number; totalPrice: number;
};
export type ReleaseResult = { propertyId: number; fromStatus: string; toStatus: string; statusVersion: number };

export function usePriceLists(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'price-lists', le, projectId],
    queryFn: ({ signal }) => http.get<PriceList[]>('/prop/price-lists', { projectId }, signal),
    enabled: projectId !== null,
  });
}

export function usePriceList(id: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'price-list', le, id],
    queryFn: ({ signal }) => http.get<PriceList>(`/prop/price-lists/${id}`, undefined, signal),
    enabled: id !== null,
  });
}

export function usePriceVersion(vid: number) {
  const le = useLe();
  return useQuery({ queryKey: ['prop', 'price-version', le, vid], queryFn: ({ signal }) => http.get<PriceVersion>(`/prop/price-list-versions/${vid}`, undefined, signal) });
}

export function usePriceLines(vid: number) {
  const le = useLe();
  return useQuery({ queryKey: ['prop', 'price-lines', le, vid], queryFn: ({ signal }) => http.get<PriceLine[]>(`/prop/price-list-versions/${vid}/lines`, undefined, signal) });
}

export function useActivePrice(propertyId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'active-price', le, propertyId],
    queryFn: ({ signal }) => http.get<ActivePrice | null>(`/prop/properties/${propertyId}/price`, undefined, signal),
    enabled,
  });
}

function usePropMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSettled: () => qc.invalidateQueries({ queryKey: ['prop'] }) });
}

export const useSavePriceList = () =>
  usePropMutation((v: { id?: number; body: { projectId: number; priceListCode: string; priceListName: string; subdivisionId: number | null; status?: string; rowVersion?: string } }) =>
    v.id ? http.put<PriceList>(`/prop/price-lists/${v.id}`, v.body) : http.post<PriceList>('/prop/price-lists', v.body));
export const useCreatePriceVersion = () =>
  usePropMutation((v: { listId: number; effectiveFrom: string; pricingNote: string | null; copyFromVersionId: number | null }) =>
    http.post<PriceVersion>(`/prop/price-lists/${v.listId}/versions`, { effectiveFrom: v.effectiveFrom, pricingNote: v.pricingNote, copyFromVersionId: v.copyFromVersionId }));
export const useUpdatePriceVersion = () =>
  usePropMutation((v: { vid: number; effectiveFrom: string; pricingNote: string | null; rowVersion: string }) =>
    http.put<PriceVersion>(`/prop/price-list-versions/${v.vid}`, { effectiveFrom: v.effectiveFrom, pricingNote: v.pricingNote, rowVersion: v.rowVersion }));
export const useUpsertPriceLines = () =>
  usePropMutation((v: { vid: number; lines: PriceLineInput[] }) => http.post<PriceVersion>(`/prop/price-list-versions/${v.vid}/lines`, { lines: v.lines }));
export const useDeletePriceLine = () =>
  usePropMutation((v: { vid: number; propertyId: number }) => http.del<PriceVersion>(`/prop/price-list-versions/${v.vid}/lines/${v.propertyId}`));
export const useRecalculatePrices = () => usePropMutation((vid: number) => http.post<PriceVersion>(`/prop/price-list-versions/${vid}/recalculate`));
export const useSubmitPriceVersion = () =>
  usePropMutation((v: { vid: number; rowVersion: string }) => http.post<PriceVersion>(`/prop/price-list-versions/${v.vid}/submit`, { rowVersion: v.rowVersion }));
/** READY_FOR_SALE → AVAILABLE, all or nothing (03 §3.9). The server re-checks the gate and the active price for every unit. */
export const useReleaseProperties = () =>
  usePropMutation((v: { propertyIds: number[]; reason: string }) => http.post<ReleaseResult[]>('/prop/properties/release', v));
