import { useCallback } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { FloorLayout } from '../../domain-ui/InventoryGrid';
import type { PropertyStatuses } from '../../domain-ui/PropertyStatusStrip';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type ProjectOption = {
  id: number; projectCode: string; projectName: string; legalEntityId?: number; plannedUnits?: number | null;
  /** Already in the /prj/projects list response (address with the 2025 province / ward names). */
  address?: string | null; wardName?: string | null; provinceName?: string | null;
};
export type SubdivisionOption = { id: number; subdivisionCode: string; subdivisionName: string; salesGateLevel: string };

export type Property = {
  id: number; legalEntityId: number; projectId: number; phaseId: number | null; subdivisionId: number; propertyCode: string; propertyTypeId: number;
  propertyTypeCode: string; category: string; floorNo: string | null; unitNo: string | null; direction: string | null; viewDescription: string | null;
  bedrooms: number | null; bathrooms: number | null; netAreaM2: number | null; grossAreaM2: number | null; landAreaM2: number | null;
  constructionAreaM2: number | null; floorAreaM2: number | null; priceAreaBasis: string; landUseTerm: string | null; landUseExpiry: string | null;
  statuses: PropertyStatuses; statusVersion: number; openDefectCount: number; openWarrantyRequestCount: number; openComplaintCount: number;
  eligibilityFailed: boolean; lockReason: string | null; foreignBuyerEligible: boolean; attributes?: unknown; rowVersion: string;
};
export type GridCell = {
  propertyId: number; propertyCode: string; unitNo: string | null; propertyTypeCode: string; netAreaM2: number | null; statuses: PropertyStatuses; status: string;
  openDefectCount: number;
  /** V180 (additive) */
  subdivisionId?: number; bedrooms?: number | null; bathrooms?: number | null; direction?: string | null; viewDescription?: string | null; priceExVat?: number | null;
};
export type InventoryGrid = {
  projectId: number; subdivisionId: number | null; colorBy: string; floors: { floorNo: string; cells: GridCell[] }[]; counts: Record<string, number>;
  /** V180: floor layouts (wings / corridor) by subdivision id; whether the caller may see prices. */
  layouts?: Record<string, FloorLayout>; pricesVisible?: boolean;
};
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

/** Inventory board/summary refresh period (ADR-114). */
export const INVENTORY_REFRESH_MS = 30_000;

export function useInventoryGrid(projectId: number | null, subdivisionId: number | null, colorBy: string) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'grid', le, projectId, subdivisionId, colorBy],
    queryFn: ({ signal }) => http.get<InventoryGrid>('/prop/inventory/grid', { projectId, subdivisionId, colorBy }, signal),
    enabled: projectId !== null,
    staleTime: 30_000,
    // ADR-114 (audit A03): the board follows other users' holds/bookings without a manual reload – polled while the tab is visible,
    // refreshed when the user comes back to it. Every write still re-checks the status on the server (UPDLOCK + StatusVersion).
    refetchInterval: INVENTORY_REFRESH_MS,
    refetchOnWindowFocus: true,
  });
}

export type SummaryRow = { subdivisionId: number; subdivisionCode: string; propertyTypeId: number; propertyTypeCode: string; status: string; count: number };
export type SummaryPivot = { statuses: string[]; rows: { key: string; subdivisionCode: string; propertyTypeCode: string; counts: Record<string, number>; total: number }[]; totals: Record<string, number>; total: number };

/** Pivots the inventory summary (subdivision × type, one column per status present), keeping the server's order. */
export function pivotSummary(rows: SummaryRow[]): SummaryPivot {
  const statuses = [...new Set(rows.map((r) => r.status))].sort();
  const byKey = new Map<string, SummaryPivot['rows'][number]>();
  const totals: Record<string, number> = {};
  let total = 0;
  for (const r of rows) {
    const key = `${r.subdivisionId}:${r.propertyTypeId}`;
    let row = byKey.get(key);
    if (!row) byKey.set(key, (row = { key, subdivisionCode: r.subdivisionCode, propertyTypeCode: r.propertyTypeCode, counts: {}, total: 0 }));
    row.counts[r.status] = (row.counts[r.status] ?? 0) + r.count;
    row.total += r.count;
    totals[r.status] = (totals[r.status] ?? 0) + r.count;
    total += r.count;
  }
  return { statuses, rows: [...byKey.values()], totals, total };
}

export function useInventorySummary(projectId: number | null, dimension: string) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'summary', le, projectId, dimension],
    queryFn: ({ signal }) => http.get<SummaryRow[]>('/prop/inventory/summary', { projectId, dimension }, signal),
    enabled: projectId !== null,
    staleTime: 30_000,
    refetchInterval: INVENTORY_REFRESH_MS,
    refetchOnWindowFocus: true,
  });
}

export function useProperties(params: Record<string, string | number | undefined>, enabled = true) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'properties', le, params], enabled,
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

/** Manual status changes M06 offers to a user (10 §5): COMMAND transitions of source "prop" guarded by prop.status.change, from the current status. */
export function manualTargets(transitions: { dimension: string; from: string; to: string; triggerKind: string; sources: string[]; permission: string | null }[],
  statuses: PropertyStatuses): { dimension: string; to: string }[] {
  const current = (d: string) => (statuses as Record<string, string>)[d.toLowerCase()];
  return transitions.filter((x) => x.triggerKind === 'COMMAND' && x.sources.includes('prop') && x.permission === 'prop.status.change' && x.from === current(x.dimension))
    .map((x) => ({ dimension: x.dimension, to: x.to }));
}
export type StatusChangePreview = { allowed: boolean; fromStatus: string; errorCode: string | null; message: string | null; constraintCode: string | null;
  warnings: { constraintCode: string; message: string }[] };
export function useStatusChange(id: number) {
  const qc = useQueryClient();
  const preview = useMutation({ mutationFn: (v: { dimension: string; toStatus: string; reason: string }) =>
    http.post<StatusChangePreview>(`/prop/properties/${id}/status-changes/preview`, v) });
  const apply = useMutation({
    mutationFn: (v: { dimension: string; toStatus: string; reason: string; rowVersion: string }) => http.post<StatusChangeResult>(`/prop/properties/${id}/status-changes`, v),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prop'] }),
  });
  return { preview, apply };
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

/**
 * Suspend / resume (ADR-114, prop.property.suspend): only an unsold unit (not released, ready, available, locked) is suspended; resuming returns it
 * to READY_FOR_SALE (active price) or NOT_RELEASED – opening for sale again is the release command. Reason mandatory.
 */
export const SUSPENDABLE = ['NOT_RELEASED', 'READY_FOR_SALE', 'AVAILABLE', 'LOCKED'] as const;
export function useSuspendMutation(id: number) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { suspend: boolean; reason: string; rowVersion: string }) =>
      http.post<StatusChangeResult>(`/prop/properties/${id}/${v.suspend ? 'suspend' : 'resume'}`, { reason: v.reason, rowVersion: v.rowVersion }),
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

// ------------------------------------------------------------------ sales policies (03 §5) and payment plan templates (03 §2.6)

export const CATALOG_STATUSES = ['DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'RETIRED', 'REJECTED'] as const;
export const POLICY_TYPES = ['DISCOUNT', 'GIFT', 'INTEREST_SUPPORT', 'LEASEBACK', 'PAYMENT_METHOD', 'LOYALTY', 'INTERNAL', 'OTHER'] as const;
export const PLAN_TYPES = ['STANDARD', 'FAST', 'BANK_LOAN', 'CUSTOM'] as const;
export const TRIGGER_TYPES = ['ON_SIGNING', 'DAYS_AFTER_SIGNING', 'FIXED_DATE', 'MILESTONE', 'ON_HANDOVER', 'ON_CERTIFICATE'] as const;
export const BASIS_TYPES = ['PCT_OF_PRICE_EX_VAT', 'PCT_OF_PRICE_INC_VAT', 'FIXED_AMOUNT', 'MAINTENANCE_FEE', 'REMAINDER'] as const;

type CatalogAudit = {
  status: string; submittedBy: number | null; submittedAt: string | null; approvedBy: number | null; approvedAt: string | null; retiredBy: number | null;
  retiredAt: string | null; retireReason: string | null; createdBy: number | null; createdAt: string; rowVersion: string;
};
export type SalesPolicy = CatalogAudit & {
  id: number; legalEntityId: number; projectId: number; policyCode: string; policyName: string; policyType: string; versionNo: number;
  effectiveFrom: string; effectiveTo: string | null; priority: number; stackable: boolean; stackGroup: string | null; condition: unknown;
  calculation: unknown; maxValuePct: number | null; description: string | null;
};
export type SalesPolicyInput = {
  projectId: number; policyCode: string; policyName: string; policyType: string; effectiveFrom: string; effectiveTo: string | null; priority: number;
  stackable: boolean; stackGroup: string | null; condition: unknown; calculation: unknown; maxValuePct: number | null; description: string | null;
  rowVersion?: string;
};
export type PolicyLineResult = {
  policyId: number; policyCode: string; versionNo: number; applyOrder: number; effect: string; result: string; baseAmount: number | null; amount: number;
  capped: boolean; manual: boolean;
};
export type PolicyPreview = {
  listPriceExVat: number; quoteDate: string; facts: Record<string, unknown>; note: string;
  result: { lines: PolicyLineResult[]; discountTotal: number; netPriceExVat: number; discountPctOfList: number; nonPriceBenefitTotal: number; hasManualDiscount: boolean };
};
export type PolicyPreviewInput = {
  projectId: number; propertyId: number | null; listPriceExVat: number | null; quoteDate: string | null; facts: Record<string, unknown>;
  manualValues: Record<string, number>; draftPolicyIds: number[];
};

export type PlanLine = {
  seqNo: number; lineName: string; triggerType: string; daysOffset: number | null; fixedDate: string | null; milestoneCode: string | null; basisType: string;
  pct: number | null; amount: number | null; component: string; graceDays: number;
  /** ADR-089: when the installment falls due, in words ("Khi nhận bàn giao căn hộ"); suggested from the trigger, frozen with the version. */
  dueTermText?: string | null;
};
export type CapLimit = { code: string; amount: number; limit: number; pct: number; maxPct: number; passed: boolean };
export type CapCheck = { basis: string; basisAmount: number; limits: CapLimit[]; passed: boolean };
export type PaymentPlan = CatalogAudit & {
  id: number; legalEntityId: number; projectId: number; planCode: string; planName: string; planType: string; versionNo: number; effectiveFrom: string;
  effectiveTo: string | null; description: string | null; capCheck: (CapCheck & { sample?: Record<string, number>; rule?: { ruleCode: string; versionNo: number } }) | null;
  lines?: PlanLine[];
  /** ADR-089: the approved late-payment penalty policy this payment method applies; snapshotted on the contract at signing. */
  penaltyPolicyId?: number | null; penalty?: PaymentPenaltyTerms | null;
  /** ADR-092: formula (group PRICE_BY_PAYMENT_METHOD) that sets the price after discount for this method; null = the usual price. */
  priceFormulaCode?: string | null; priceFormula?: PriceFormulaOption | null;
};
/** A formula a payment method may reference: its confirmed version in force today (null = none yet – the method cannot be submitted). */
export type PriceFormulaOption = { code: string; name: string; groupCode: string; resultType: string; isActive: boolean; approvedVersionNo: number | null };
export type PaymentPenaltyTerms = {
  policyId: number; policyName: string; versionNo: number; status: string; rateType: string; ratePct: number | null; fixedAmountPerDay: number | null;
  graceDays: number; graceSource: string; startRule: string; capBasis: string; capPct: number | null; effectiveFrom: string; effectiveTo: string | null;
};
/** Approved penalty policies a method may reference (same legal entity; this project or legal-entity-wide). */
export type PenaltyPolicyOption = Omit<PaymentPenaltyTerms, 'policyId'> & { id: number; projectId: number | null };
export type PaymentPlanInput = {
  projectId: number; planCode: string; planName: string; planType: string; effectiveFrom: string; effectiveTo: string | null; description: string | null;
  lines: PlanLine[]; rowVersion?: string; penaltyPolicyId?: number | null; priceFormulaCode?: string | null;
};
export type ScheduleItem = {
  seqNo: number; lineName: string; triggerType: string; component: string; milestoneCode: string | null; principalExVat: number; vat: number; amountDue: number;
  dueDate: string | null; coveredByDeposit: boolean; dueTermText?: string | null;
};
export type SchedulePreview = {
  netPriceExVat: number; vat: number; maintenanceFee: number; depositsPaid: number; signDate: string; items: ScheduleItem[]; caps: CapCheck; capRuleVersionNo: number;
};

export function useSalesPolicies(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'sales-policies', le, projectId],
    queryFn: ({ signal }) => http.get<SalesPolicy[]>('/prop/sales-policies', { projectId }, signal),
    enabled: projectId !== null,
  });
}

export function useSalesPolicy(id: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'sales-policy', le, id],
    queryFn: ({ signal }) => http.get<SalesPolicy>(`/prop/sales-policies/${id}`, undefined, signal),
    enabled: id !== null,
  });
}

export const useSaveSalesPolicy = () =>
  usePropMutation((v: { id?: number; body: SalesPolicyInput }) =>
    v.id ? http.put<SalesPolicy>(`/prop/sales-policies/${v.id}`, v.body) : http.post<SalesPolicy>('/prop/sales-policies', v.body));
export const useValidatePolicy = () =>
  useMutation({ mutationFn: (v: { condition: unknown; calculation: unknown }) => http.post<{ valid: boolean; effect: string; type: string | null }>('/prop/sales-policies/validate', v) });
export const usePolicyPreview = () => useMutation({ mutationFn: (v: PolicyPreviewInput) => http.post<PolicyPreview>('/prop/sales-policies/preview', v) });
export const useSalesPolicyAction = () =>
  usePropMutation((v: { id: number; action: 'submit' | 'retire' | 'versions'; rowVersion?: string; reason?: string }) =>
    http.post<SalesPolicy>(`/prop/sales-policies/${v.id}/${v.action}`, v.action === 'versions' ? undefined : { rowVersion: v.rowVersion, reason: v.reason }));

export function usePaymentPlans(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'payment-plans', le, projectId],
    queryFn: ({ signal }) => http.get<PaymentPlan[]>('/prop/payment-plan-templates', { projectId }, signal),
    enabled: projectId !== null,
  });
}

export function usePaymentPlan(id: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'payment-plan', le, id],
    queryFn: ({ signal }) => http.get<PaymentPlan>(`/prop/payment-plan-templates/${id}`, undefined, signal),
    enabled: id !== null,
  });
}

export const useSavePaymentPlan = () =>
  usePropMutation((v: { id?: number; body: PaymentPlanInput }) =>
    v.id ? http.put<PaymentPlan>(`/prop/payment-plan-templates/${v.id}`, v.body) : http.post<PaymentPlan>('/prop/payment-plan-templates', v.body));
export const usePaymentPlanAction = () =>
  usePropMutation((v: { id: number; action: 'submit' | 'retire' | 'versions'; rowVersion?: string; reason?: string }) =>
    http.post<PaymentPlan>(`/prop/payment-plan-templates/${v.id}/${v.action}`, v.action === 'versions' ? undefined : { rowVersion: v.rowVersion, reason: v.reason }));
/** ADR-089: the suggested due-term wording for a trigger (the server owns the wording; nothing is stored). */
export const useDueTermSuggestion = () =>
  useMutation({
    mutationFn: (v: { projectId: number; triggerType: string; daysOffset: number | null; fixedDate: string | null; milestoneCode: string | null }) =>
      http.get<{ text: string }>('/prop/payment-plan-templates/due-term-suggestion', {
        projectId: v.projectId, triggerType: v.triggerType, daysOffset: v.daysOffset ?? undefined, fixedDate: v.fixedDate ?? undefined,
        milestoneCode: v.milestoneCode || undefined,
      }),
  });
/** ADR-092: formulas of group PRICE_BY_PAYMENT_METHOD visible to the project that a payment method may name. */
export function usePriceFormulaOptions(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'price-formula-options', le, projectId],
    queryFn: ({ signal }) => http.get<PriceFormulaOption[]>('/prop/payment-plan-templates/price-formulas', { projectId: projectId ?? undefined }, signal),
    enabled: projectId !== null,
  });
}
export function usePenaltyPolicyOptions(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'penalty-policy-options', le, projectId],
    queryFn: ({ signal }) => http.get<PenaltyPolicyOption[]>('/col/penalties/policies', { projectId: projectId ?? undefined, status: 'APPROVED' }, signal),
    enabled: projectId !== null,
  });
}
export const useScheduleCheck = () =>
  useMutation({
    mutationFn: (v: { id: number; netPriceExVat: number; vat: number; maintenanceFee: number; depositsPaid: number; signDate: string | null }) =>
      http.post<SchedulePreview>(`/prop/payment-plan-templates/${v.id}/cap-check`, v),
  });

// ------------------------------------------------------------------------------------------------ BQ-185 / BQ-186 (ADR-090)
export type DueTermTemplate = { triggerType: string; template: string; defaultTemplate: string; isDefault: boolean; catalogueItemId: number | null;
  rowVersion: string | null; sortOrder: number };
export type PaymentMethodSettings = { requirePenaltyPolicy: boolean; ruleVersionNo: number | null; ruleEffectiveFrom: string | null;
  dueTermTemplates: DueTermTemplate[] };
export const SETTINGS_RULE_CODE = 'PROP_PAYMENT_METHOD_SETTINGS';

export function usePaymentMethodSettings(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['prop', 'payment-method-settings', le, projectId],
    queryFn: ({ signal }) => http.get<PaymentMethodSettings>('/prop/payment-plan-templates/settings', { projectId: projectId ?? undefined }, signal),
    enabled: projectId !== null,
  });
}
/** A due-term phrase of the business (catalogue PROP_DUE_TERM_TEMPLATE, ADR-082): relabelled only. */
export const useSaveDueTermTemplate = () =>
  usePropMutation((v: { id: number; label: string; sortOrder: number; rowVersion: string }) =>
    http.put<{ id: number }>(`/core/catalogues/items/${v.id}`, { label: v.label, sortOrder: v.sortOrder, rowVersion: v.rowVersion }));
/** Proposes PROP_PAYMENT_METHOD_SETTINGS for the legal entity and sends it for approval (maker–checker: someone else approves). */
export const useProposePaymentMethodSettings = () =>
  usePropMutation(async (v: { legalEntityId: number; requirePenaltyPolicy: boolean; effectiveFrom: string; changeNote: string }) => {
    const created = await http.post<{ id: number }>('/core/rules/versions', { ruleCode: SETTINGS_RULE_CODE, scopeLegalEntityId: v.legalEntityId,
      value: { requirePenaltyPolicy: v.requirePenaltyPolicy }, effectiveFrom: v.effectiveFrom, changeNote: v.changeNote });
    await http.post(`/core/rules/versions/${created.id}/submit`);
    return created;
  });

// ---- Property types (ADR-104): catalogue of product types (prop.propertytype.manage) ----
export const PROPERTY_CATEGORIES = ['APARTMENT', 'SHOPHOUSE', 'TOWNHOUSE', 'VILLA', 'LAND_PLOT', 'OFFICETEL', 'CONDOTEL', 'COMMERCIAL_UNIT', 'PARKING', 'OTHER', 'OFFICE', 'WAREHOUSE'] as const;
/** Categories the server treats as residential when the box is left to the default (PropertyService.SaveTypeAsync). */
export const RESIDENTIAL_CATEGORIES: readonly string[] = ['APARTMENT', 'TOWNHOUSE', 'VILLA', 'CONDOTEL', 'OFFICETEL'];
export type PropertyTypeInput = { typeCode: string; typeName: string; category: string; isResidential: boolean; defaultAreaBasis: string; status: string; rowVersion?: string };
/** Display name of a property type code ("CH" → "Căn hộ"), from the tenant's type list; the code itself while loading or when unknown. */
export function usePropertyTypeName() {
  const q = usePropertyTypes();
  return useCallback((code: string | null | undefined) => (code ? q.data?.find((x) => x.typeCode === code)?.typeName ?? code : '—'), [q.data]);
}

export function useSavePropertyType() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id?: number; body: PropertyTypeInput }) =>
      v.id ? http.put<PropertyType>(`/prop/property-types/${v.id}`, v.body) : http.post<PropertyType>('/prop/property-types', v.body),
    onSettled: () => qc.invalidateQueries({ queryKey: ['prop', 'types'] }),
  });
}

// ------------------------------------------------------------------ ADR-122 (LD-014): legal holds of the unit (read through the lgl API, 08 §8.1)

export type LegalHoldEvent = { action: string; fromStatus: string | null; toStatus: string; actorUserId: number | null; comment: string | null; createdAt: string };
export type LegalHold = {
  id: number; holdNo: string; legalEntityId: number; projectId: number; propertyId: number; propertyCode: string | null; transactionId: number | null;
  transactionNo: string | null; reason: string; legalBasis: string; referenceNo: string | null; referenceDocumentId: number | null;
  status: 'DRAFT' | 'PENDING_APPROVAL' | 'ACTIVE' | 'LIFTED' | 'REJECTED'; liftPending: boolean; placedBy: number | null; placedAt: string | null;
  approvedBy: number | null; approvedAt: string | null; liftReason: string | null; liftRequestedBy: number | null; liftRequestedAt: string | null;
  liftedBy: number | null; liftedAt: string | null; decisionComment: string | null; createdBy: number | null; createdAt: string; rowVersion: string;
  history: LegalHoldEvent[];
};
export type LegalHoldInput = { propertyId: number; transactionId: number | null; reason: string; legalBasis: string; referenceNo: string | null };

/** Holds of a unit, newest first; the active one leads (no permission → the caller does not render the panel). */
export function useLegalHolds(propertyId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({
    queryKey: ['lgl', 'holds', le, propertyId],
    queryFn: ({ signal }) => http.get<LegalHold[]>('/lgl/legal-holds', { propertyId }, signal),
    enabled,
  });
}

export function useLegalHoldDetail(id: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['lgl', 'hold', le, id],
    queryFn: ({ signal }) => http.get<LegalHold>(`/lgl/legal-holds/${id}`, undefined, signal),
    enabled: id !== null,
  });
}

/** Create a draft, then submit / withdraw / delete / request or withdraw lifting. Approval happens in the approval inbox (workflow LGL_HOLD). */
export function useLegalHoldActions() {
  const qc = useQueryClient();
  const done = () => { void qc.invalidateQueries({ queryKey: ['lgl'] }); void qc.invalidateQueries({ queryKey: ['prop'] }); };
  const create = useMutation({ mutationFn: (v: LegalHoldInput) => http.post<LegalHold>('/lgl/legal-holds', v), onSettled: done });
  const act = useMutation({
    mutationFn: (v: { id: number; action: 'submit' | 'withdraw' | 'lift' | 'lift/withdraw'; rowVersion: string; reason?: string }) =>
      http.post<LegalHold>(`/lgl/legal-holds/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }),
    onSettled: done,
  });
  const remove = useMutation({
    mutationFn: (v: { id: number; rowVersion: string }) => http.del<unknown>(`/lgl/legal-holds/${v.id}?rowVersion=${encodeURIComponent(v.rowVersion)}`),
    onSettled: done,
  });
  return { create, act, remove };
}
