import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { FormulaInputView, FormulaTraceStepView } from '../../domain-ui/FormulaPriceNote';
import type { PenaltyTermsView } from '../../domain-ui/PaymentMethodSummary';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { useIdempotentMutation } from '../../platform/http/idempotency';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type Hold = {
  id: number; holdNo: string; transactionId: number; transactionNo: string; projectId: number; propertyId: number; propertyCode: string | null;
  customerId: number; customerName: string | null; salesUserId: number; heldAt: string; expiresAt: string; remainingSeconds: number; status: string;
  extendedCount: number; closedAt: string | null; releaseReason: string | null; rowVersion: string;
};
export type TransactionListItem = {
  id: number; transactionNo: string; projectId: number; propertyId: number; propertyCode: string | null; primaryCustomerId: number;
  customerName: string | null; salesChannel: string; salesUserId: number; status: string; isActive: boolean; statusChangedAt: string;
  acceptedQuotationId: number | null; createdAt: string;
};
export type Party = { id: number; customerId: number; customerName: string | null; partyRole: string; ownershipPct: number | null; validFrom: string; validTo: string | null };
export type DocRef = { id: number; no: string; status: string; amount: number | null; at: string | null };
export type Transaction = TransactionListItem & {
  legalEntityId: number; subdivisionId: number; agencyPartnerId: number | null; opportunityId: number | null; priceListLineId: number | null;
  closeReason: string | null; parties: Party[]; holds: DocRef[]; quotations: DocRef[]; deposits: DocRef[]; rowVersion: string;
};
export type TimelineItem = { id: number; fromStatus: string | null; toStatus: string; reason: string | null; changedBy: number | null; sourceType: string | null; sourceId: number | null; createdAt: string };

export type Installment = { seqNo: number; lineName: string; triggerType: string; component: string; principalExVat: number; vat: number; amountDue: number; dueDate: string | null;
  dueTermText?: string | null };
/** ADR-089: the payment method ("phương thức thanh toán") a quote uses, with its late-payment penalty, read-only. */
export type PaymentMethodInfo = { id: number; planCode: string; planName: string; planType: string; versionNo: number; status: string;
  penalty: (PenaltyTermsView & { policyId: number }) | null };
/** Terms of a non-price promotion (ADR-083): GIFT = cost with a declared value; INTEREST_SUPPORT / MANAGEMENT_FEE_WAIVER = commitments, not payments. */
export type PromotionBenefit = { kind: string; description: string | null; months: number | null; maxRatePct: number | null; maxLoanPctOfPrice: number | null };
export type PromotionQuota = { maxUnits: number | null; maxAmount: number | null; perCustomerMaxUnits: number | null; perCustomerMaxAmount: number | null };
export type QuotePolicyLine = {
  policyCode: string; policyName?: string; effect: string; result: string; amount: number; baseAmount?: number | null; capped: boolean; manual: boolean;
  description?: string; detail?: string | null; stackGroup?: string | null; benefit?: PromotionBenefit | null; benefitKind?: string | null;
  quota?: PromotionQuota | null; installmentSeqNo?: number | null;
  /** ADR-095 (BQ-176): installment the reduction is shown against (display only – it still reduces the total price); conditional offer and its note
   * (`conditional` from the calculator, `isConditional` once stored on the quotation). */
  displaySeqNo?: number | null; conditional?: boolean; isConditional?: boolean; conditionNote?: string | null;
};
export type Pricing = {
  priceExVat: number; discountTotal: number; discountPctOfList: number; netPriceExVat: number; landValueDeductible: number; vatAmount: number;
  maintenanceFee: number; totalPrice: number; policies: QuotePolicyLine[]; schedule: Installment[]; capsPassed: boolean; planCode: string; planName?: string | null;
  nonPriceBenefitTotal?: number; maxTotalDiscountPct?: number | null; exceedsMaxTotal?: boolean; exceedApproverRole?: string | null;
};

export type DiscountDecision = { requiresApproval: boolean; approverRole: string | null; exceedsLimit: boolean };
export type PromotionSimulationInput = {
  propertyIds: number[]; paymentPlanTemplateId: number; customerId?: number | null; channel: 'DIRECT' | 'AGENCY'; agencyPartnerId?: number | null;
  draftPolicyIds?: number[]; quoteDate?: string | null; expectedSignDate?: string | null;
};
export type PromotionSimulation = {
  quoteDate: string; listPriceExVat: number; discountTotal: number; netPriceExVat: number; totalPrice: number; nonPriceBenefitTotal: number;
  warnings: string[]; note: string;
  units: { propertyId: number; pricing: Pricing | null; discountApproval: DiscountDecision | null; errorCode: string | null; error: string | null }[];
};
export type PromotionUsageRow = {
  policyCode: string; policyName: string | null; policyType: string | null; versionNo: number | null; status: string | null; effect: string | null;
  quota: PromotionQuota | null; reservedUnits: number; confirmedUnits: number; releasedUnits: number; reservedAmount: number; confirmedAmount: number;
  remainingUnits: number | null; remainingAmount: number | null;
};

/** Read-only simulator (ADR-083): nothing is stored, no quota is reserved. */
export const useSimulatePromotions = () =>
  useMutation({ mutationFn: (v: PromotionSimulationInput) => http.post<PromotionSimulation>('/sal/promotions/simulate', v) });
export function usePromotionUsage(projectId: number | null, from?: string, to?: string) {
  const le = useLe();
  return useQuery({
    queryKey: key('promotion-usage', le, projectId, from, to), enabled: projectId !== null,
    queryFn: ({ signal }) => http.get<PromotionUsageRow[]>('/sal/promotions/usage', { projectId: projectId ?? undefined, from: from || undefined, to: to || undefined }, signal),
  });
}
/** ADR-092: the payment method's price formula that set the price after discount – version used, stored snapshot (quotation) or trace (preview). */
export type QuotePriceFormula = { code: string; versionNo: number; netPriceExVat: number; policyNetPriceExVat: number | null; snapshotId: number | null;
  inputs?: Record<string, FormulaInputView> | null; trace?: FormulaTraceStepView[] | null };
export type Preview = { pricing: Pricing; discountApproval: { requiresApproval: boolean; approverRole: string | null; exceedsLimit: boolean } | null; validityHours: number | null; warnings: string[];
  paymentMethod?: PaymentMethodInfo | null; priceFormula?: QuotePriceFormula | null };
export type Quotation = {
  id: number; quotationNo: string; transactionId: number | null; projectId: number; propertyId: number; propertyCode: string | null; customerId: number | null;
  customerName: string | null; paymentPlanTemplateId: number; priceExVat: number; discountTotal: number; discountPctOfList: number; netPriceExVat: number;
  landValueDeductible: number; vatAmount: number; maintenanceFee: number; totalPrice: number; schedule: Installment[]; validUntil: string; isExpired: boolean;
  requiresApproval: boolean; approverRole: string | null; status: string; acceptedAt: string | null; cancelReason: string | null; createdAt: string;
  policyLines: QuotePolicyLine[]; rowVersion: string; paymentMethod?: PaymentMethodInfo | null; priceFormula?: QuotePriceFormula | null;
};
export type QuotationInput = { propertyId: number; paymentPlanTemplateId: number; customerId: number; transactionId: number; expectedSignDate?: string | null };
export type Deposit = {
  id: number; depositNo: string; transactionId: number; transactionNo: string; quotationId: number; amount: number; dueDate: string; signContractBy: string;
  paidAmount: number; status: string; isOverdue: boolean; createdAt: string;
  /** ADR-116: paid, no contract draft, signing deadline passed (follow-up flag only). */
  isSignOverdue?: boolean;
};
export type PlanOption = { id: number; planCode: string; planName: string; planType: string; status: string };
export type CustomerOption = { id: number; customerCode: string; fullName: string };
export type PropertyOption = { id: number; propertyCode: string; projectId: number };

/** Acceptance channels as the server checks them (SalesStatus.AcceptChannels). */
export const ACCEPT_CHANNELS = ['IN_PERSON', 'PORTAL', 'EMAIL', 'ZALO'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);
const key = (...k: unknown[]) => ['sal', ...k];

export function useHolds(params: Record<string, string | number | boolean | undefined>) {
  const le = useLe();
  return useQuery({ queryKey: key('holds', le, params), queryFn: ({ signal }) => http.get<Paged<Hold>>('/sal/holds', params, signal), refetchInterval: 60_000 });
}
export function useTransactions(params: Record<string, string | number | boolean | undefined>) {
  const le = useLe();
  return useQuery({ queryKey: key('transactions', le, params), queryFn: ({ signal }) => http.get<Paged<TransactionListItem>>('/sal/transactions', params, signal) });
}
export function useTransaction(id: number) {
  const le = useLe();
  return useQuery({ queryKey: key('transaction', le, id), queryFn: ({ signal }) => http.get<Transaction>(`/sal/transactions/${id}`, undefined, signal) });
}
export function useTimeline(id: number) {
  const le = useLe();
  return useQuery({ queryKey: key('timeline', le, id), queryFn: ({ signal }) => http.get<TimelineItem[]>(`/sal/transactions/${id}/timeline`, undefined, signal) });
}
export function useQuotations(transactionId: number) {
  const le = useLe();
  return useQuery({ queryKey: key('quotations', le, transactionId), queryFn: ({ signal }) => http.get<Paged<Quotation>>('/sal/quotations', { transactionId, pageSize: 50 }, signal) });
}
export function useQuotation(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: key('quotation', le, id), queryFn: ({ signal }) => http.get<Quotation>(`/sal/quotations/${id}`, undefined, signal), enabled: id !== null });
}
export function useDeposits(transactionId: number) {
  const le = useLe();
  return useQuery({ queryKey: key('deposits', le, transactionId), queryFn: ({ signal }) => http.get<Paged<Deposit>>('/sal/deposits', { transactionId, pageSize: 20 }, signal) });
}

// Other modules are read only through their APIs (08 §8.1).
export function usePlanOptions(projectId: number) {
  const le = useLe();
  return useQuery({
    queryKey: key('plans', le, projectId),
    queryFn: ({ signal }) => http.get<PlanOption[]>('/prop/payment-plan-templates', { projectId, status: 'APPROVED' }, signal),
    staleTime: 60_000,
  });
}
export function useCustomerOptions(search: string) {
  const le = useLe();
  return useQuery({
    queryKey: key('customer-options', le, search),
    queryFn: ({ signal }) => http.get<Paged<CustomerOption>>('/crm/customers', { search, pageSize: 20 }, signal).then((r) => r.items),
    enabled: search.trim().length >= 2,
  });
}
export function useAvailableProperties(search: string) {
  const le = useLe();
  return useQuery({
    queryKey: key('property-options', le, search),
    queryFn: ({ signal }) => http.get<Paged<PropertyOption>>('/prop/properties', { search, salesStatus: 'AVAILABLE', pageSize: 20 }, signal).then((r) => r.items),
    enabled: search.trim().length >= 1,
  });
}

/** Projects, units and draft policy versions for the promotion simulator (ADR-083); same endpoints as the property screens. */
export function usePromotionProjects() {
  const le = useLe();
  return useQuery({ queryKey: key('promo-projects', le),
    queryFn: ({ signal }) => http.get<Paged<{ id: number; projectCode: string; projectName: string }>>('/prj/projects', { pageSize: 200 }, signal).then((r) => r.items) });
}
export function usePromotionUnits(projectId: number) {
  const le = useLe();
  return useQuery({ queryKey: key('promo-units', le, projectId),
    queryFn: ({ signal }) => http.get<Paged<{ id: number; propertyCode: string }>>('/prop/properties', { projectId, pageSize: 200 }, signal) });
}
export function usePromotionPolicies(projectId: number) {
  const le = useLe();
  return useQuery({ queryKey: key('promo-policies', le, projectId),
    queryFn: ({ signal }) => http.get<{ id: number; policyCode: string; policyName: string; versionNo: number; status: string }[]>('/prop/sales-policies', { projectId }, signal) });
}

function useSalMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['sal'] }) });
}

/** Active agency partners to place a hold for (M10); the server checks the contract and the allocation. */
export function useAgencyPartnerOptions(enabled: boolean) {
  const le = useLe();
  return useQuery({ queryKey: key('agency-partners', le), enabled,
    queryFn: ({ signal }) => http.get<Paged<{ id: number; partnerCode: string; partnerName: string }>>('/agy/partners', { status: 'ACTIVE', pageSize: 200 }, signal) });
}
export const usePlaceHold = () =>
  useIdempotentMutation((v: { propertyId: number; customerId: number; note?: string; agencyPartnerId?: number }, idempotencyKey) =>
    http.post<Hold>('/sal/holds', { ...v, salesChannel: v.agencyPartnerId ? 'AGENCY' : 'DIRECT' }, { idempotencyKey }), [['sal']]);
export const useReleaseHold = () => useSalMutation((v: { id: number; rowVersion: string; reason: string }) => http.post<Hold>(`/sal/holds/${v.id}/release`, v));
export const useExtendHold = () => useSalMutation((v: { id: number; rowVersion: string; reason: string }) => http.post<Hold>(`/sal/holds/${v.id}/extend`, v));
export const useCalculateQuotation = () => useMutation({ mutationFn: (v: QuotationInput) => http.post<Preview>('/sal/quotations/calculate', v) });
export const useCreateQuotation = () =>
  useIdempotentMutation((v: QuotationInput, idempotencyKey) => http.post<Quotation>('/sal/quotations', v, { idempotencyKey }), [['sal']]);
export const useIssueQuotation = () => useSalMutation((v: { id: number; rowVersion: string }) => http.post<Quotation>(`/sal/quotations/${v.id}/issue`, v));
export const useAcceptQuotation = () =>
  useSalMutation((v: { id: number; rowVersion: string; acceptanceChannel: string }) => http.post<Quotation>(`/sal/quotations/${v.id}/accept`, v));
export const useCancelQuotation = () => useSalMutation((v: { id: number; rowVersion: string; reason: string }) => http.post<Quotation>(`/sal/quotations/${v.id}/cancel`, v));
export const PARTY_ROLES = ['BUYER', 'CO_BUYER', 'REPRESENTATIVE', 'AUTHORIZED_PERSON', 'GUARANTOR'] as const;
export type PartyDraft = { customerId: number; customerName: string; partyRole: string; ownershipPct: number | null };
/** Client check mirroring the server (SAL_PARTY_SHARE_INVALID): one BUYER = the transaction's customer; shares only for owners, summing to 100. */
export function partiesProblem(parties: PartyDraft[], primaryCustomerId: number): string | null {
  if (parties.length === 0 || parties.length > 10) return 'count';
  const buyers = parties.filter((p) => p.partyRole === 'BUYER');
  if (buyers.length !== 1 || buyers[0]!.customerId !== primaryCustomerId) return 'buyer';
  if (new Set(parties.map((p) => `${p.customerId}:${p.partyRole}`)).size !== parties.length) return 'duplicate';
  for (const p of parties) {
    const owning = p.partyRole === 'BUYER' || p.partyRole === 'CO_BUYER';
    if (owning !== (p.ownershipPct !== null) || (p.ownershipPct !== null && (p.ownershipPct <= 0 || p.ownershipPct > 100))) return 'share';
  }
  const sum = parties.reduce((a, p) => a + (p.ownershipPct ?? 0), 0);
  return Math.abs(sum - 100) < 1e-9 ? null : 'sum';
}
export const useSetParties = () =>
  useSalMutation((v: { id: number; rowVersion: string; parties: PartyDraft[] }) => http.put<Transaction>(`/sal/transactions/${v.id}/parties`,
    { rowVersion: v.rowVersion, parties: v.parties.map((p) => ({ customerId: p.customerId, partyRole: p.partyRole, ownershipPct: p.ownershipPct })) }));
export const useCreateDeposit = () =>
  useIdempotentMutation((v: { transactionId: number; amount: number; dueDate: string; signContractBy: string; note?: string }, idempotencyKey) =>
    http.post<Deposit>('/sal/deposits', v, { idempotencyKey }), [['sal']]);

// ------------------------------------------------------------------ cancellation and unit swap (ADR-018)
export type Cancellation = {
  id: number; cancellationNo: string; transactionId: number; transactionNo: string; propertyId: number; cancelType: string; reason: string; fromStatus: string;
  collectedAmount: number; penaltyAmount: number; refundAmount: number; status: string; submittedAt: string | null; approvedAt: string | null;
  completedAt: string | null; discardReason: string | null; createdAt: string; rowVersion: string;
};
export type UnitSwap = {
  id: number; swapNo: string; fromTransactionId: number; fromTransactionNo: string; toTransactionId: number; toTransactionNo: string; fromPropertyId: number;
  fromPropertyCode: string | null; toPropertyId: number; toPropertyCode: string | null; reason: string; fromStatus: string; fromTotalPrice: number | null;
  toQuotationId: number | null; toTotalPrice: number | null; approvalVariant: string | null; status: string; submittedAt: string | null; approvedAt: string | null;
  discardReason: string | null; createdAt: string; rowVersion: string;
};

/** Cancellation types as the server checks them (CancellationService.CancelTypes). */
export const CANCEL_TYPES = ['CUSTOMER_REQUEST', 'PAYMENT_DEFAULT', 'DEVELOPER_DECISION', 'OTHER'] as const;

export function useCancellations(transactionId: number, enabled = true) {
  const le = useLe();
  return useQuery({
    queryKey: key('cancellations', le, transactionId),
    queryFn: ({ signal }) => http.get<Paged<Cancellation>>('/sal/cancellations', { transactionId, pageSize: 20 }, signal),
    enabled,
  });
}
export function useSwaps(transactionId: number, enabled = true) {
  const le = useLe();
  return useQuery({
    queryKey: key('swaps', le, transactionId),
    queryFn: ({ signal }) => http.get<Paged<UnitSwap>>('/sal/swaps', { transactionId, pageSize: 20 }, signal),
    enabled,
  });
}

export const useCreateCancellation = () =>
  useIdempotentMutation((v: { transactionId: number; cancelType: string; reason: string }, idempotencyKey) =>
    http.post<Cancellation>('/sal/cancellations', v, { idempotencyKey }), [['sal']]);
export const useCancellationAction = () =>
  useSalMutation((v: { id: number; action: 'submit' | 'discard'; rowVersion: string; reason?: string }) =>
    http.post<Cancellation>(`/sal/cancellations/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useCreateSwap = () =>
  useIdempotentMutation((v: { fromTransactionId: number; toPropertyId: number; reason: string }, idempotencyKey) =>
    http.post<UnitSwap>('/sal/swaps', v, { idempotencyKey }), [['sal']]);
export const useSwapAction = () =>
  useSalMutation((v: { id: number; action: 'submit' | 'discard'; rowVersion: string; reason?: string }) =>
    http.post<UnitSwap>(`/sal/swaps/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));

/** ADR-116: sales funnel of a period (event counts), conversion rates and per-salesperson figures (sal.report.view). */
export type SalesFunnel = {
  projectId: number | null; from: string; to: string; stages: { code: string; name: string; count: number }[];
  rates: { leadToQualifiedPct: number | null; leadToCustomerPct: number | null; opportunityWinPct: number | null; holdToDepositPct: number | null;
    depositToContractPct: number | null };
  holdsReleasedOrExpired: number; cancelled: number; depositedValue: number;
  bySalesPerson: { salesUserId: number; holds: number; deposits: number; contractsSigned: number; cancelled: number; depositedValue: number }[];
  basis: string;
};
export function useSalesFunnel(f: { projectId: string; from: string; to: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['sal', 'funnel', le, f],
    queryFn: ({ signal }) => http.get<SalesFunnel>('/sal/reports/funnel', {
      projectId: f.projectId || undefined, from: f.from || undefined, to: f.to || undefined }, signal) });
}
