import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../../platform/http/client';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';
import type { Line, Statement } from '../../../domain-ui/CommissionLines';

/** Configurable agency commission (ADR-076). Every amount is VND before VAT; the system only calculates and keeps statements – no payment, no ledger posting. */
export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export const BASES = ['LIST_PRICE_EX_VAT', 'NET_PRICE_EX_VAT', 'NET_PRICE_EX_VAT_EX_LAND', 'NET_PRICE_INC_VAT', 'TOTAL_PRICE'] as const;
export const TRIGGERS = ['DEPOSIT_PAID', 'CONTRACT_SIGNED', 'PAID_PCT', 'HANDOVER_COMPLETED'] as const;
export const CLAWBACK_MODES = ['NONE', 'REVERSE_UNEARNED', 'REVERSE_ALL'] as const;
export const POLICY_STATUSES = ['DRAFT', 'PENDING_APPROVAL', 'ACTIVE', 'RETIRED'] as const;
export const LINE_STATUSES = ['PENDING', 'EARNED', 'IN_STATEMENT', 'PAID', 'REVERSED'] as const;
export const LINE_TYPES = ['STAGE', 'ADJUSTMENT', 'BONUS', 'CLAWBACK', 'MANUAL'] as const;
export const STATEMENT_STATUSES = ['DRAFT', 'SUBMITTED', 'APPROVED', 'PAID', 'CANCELLED'] as const;

export type Tier = { from: number; pct: number };
export type Component =
  | { type: 'PERCENT'; pct: number }
  | { type: 'FIXED'; amount: number; byPropertyType?: Record<string, number> }
  | { type: 'TIERED'; measure: 'UNITS' | 'REVENUE'; mode: 'WHOLE' | 'MARGINAL'; tiers: Tier[] }
  | { type: 'BONUS'; measure: 'UNITS' | 'REVENUE'; threshold: number; amount?: number; pct?: number };
export type Override = { projectId?: number; propertyType?: string; pct?: number; fixedAmount?: number };
export type Rules = {
  base: string; components: Component[]; overrides?: Override[]; caps?: { perTransaction?: number; perPeriod?: number };
  period?: { countOn: 'DEPOSIT_PAID' | 'CONTRACT_SIGNED'; kind: 'MONTH' | 'QUARTER' | 'CUSTOM'; from?: string; to?: string };
  rounding: { mode: 'DOWN' | 'HALF_UP'; unit: number };
};
export type Stage = { trigger: string; pct: number; paidPct?: number };
export type Scope = { projectIds?: number[]; propertyTypes?: string[]; partnerIds?: number[]; distributionContractIds?: number[]; salesChannel?: string };

export type Policy = {
  id: number; legalEntityId: number; policyCode: string; policyName: string; versionNo: number; effectiveFrom: string; effectiveTo: string | null;
  priority: number; scope: Scope; rules: Rules; stages: Stage[]; clawbackMode: string; description: string | null; status: string;
  submittedBy: number | null; approvedBy: number | null; approvedAt: string | null; retiredAt: string | null; retireReason: string | null;
  createdBy: number | null; createdAt: string; rowVersion: string;
};
export type PolicyInput = {
  legalEntityId: number; policyCode: string; policyName: string; effectiveFrom: string; effectiveTo?: string | null; priority: number;
  scope: Scope; rules: Rules; stages: Stage[]; clawbackMode: string; description?: string | null;
};
export type SimDealInput = { label?: string; projectId?: number; propertyType?: string; listPriceExVat: number; discountTotal?: number;
  landValueDeductible?: number; vatAmount?: number; maintenanceFee?: number; countDate?: string };
export type SimItem = { type: string; rate: number | null; amount: number; note: string };
export type SimStage = { key: string; trigger: string; paidPct: number | null; pct: number; amount: number };
export type DealResult = { transactionId: number; baseCode: string; baseAmount: number; periodKey: string | null; periodVolume: number | null;
  provisional: boolean; items: SimItem[]; rawTotal: number; cappedPerTransaction: boolean; cappedPerPeriod: boolean; total: number; stages: SimStage[] };
export type BonusResult = { index: number; periodKey: string; periodStart: string; periodEnd: string; measure: string; threshold: number; volume: number;
  met: boolean; amount: number };
export type Simulation = { policyId: number; policyCode: string; versionNo: number; status: string; asOf: string;
  deals: { ref: number; label: string; countDate: string | null; result: DealResult }[]; bonuses: BonusResult[]; total: number; note: string };

export type { Line, Statement, UnitTotal } from '../../../domain-ui/CommissionLines';
export type RecalcResult = { partners: number; deals: number; created: number; updated: number; reversed: number;
  issues: { transactionId: number; transactionNo: string; code: string; message: string }[] };

const useLe = () => useLegalEntityStore((s) => s.current);
const base = '/agy/commission';

export function usePolicies(status?: string) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'policies', le, status], queryFn: ({ signal }) => http.get<Policy[]>(`${base}/policies`, { status }, signal) });
}
export function usePolicy(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'policy', le, id], enabled: id !== null,
    queryFn: ({ signal }) => http.get<Policy>(`${base}/policies/${id}`, undefined, signal) });
}
export type LineFilter = { partnerId?: number; transactionId?: number; status?: string; lineType?: string; statementId?: number; from?: string; to?: string;
  page?: number; pageSize?: number };
export function useLines(f: LineFilter) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'lines', le, f], queryFn: ({ signal }) => http.get<Paged<Line>>(`${base}/lines`, f, signal) });
}
export function useStatements(f: { partnerId?: number; status?: string; page?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'statements', le, f], queryFn: ({ signal }) => http.get<Paged<Statement>>(`${base}/statements`, f, signal) });
}
export function useStatement(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'statement', le, id], enabled: id !== null,
    queryFn: ({ signal }) => http.get<Statement>(`${base}/statements/${id}`, undefined, signal) });
}

function useCm<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['agy-commission'] }) });
}
export const useCreatePolicy = () => useCm((v: PolicyInput) => http.post<Policy>(`${base}/policies`, v));
export const useUpdatePolicy = () =>
  useCm((v: { id: number; body: PolicyInput & { rowVersion: string } }) => http.put<Policy>(`${base}/policies/${v.id}`, v.body));
export const usePolicyAction = () =>
  useCm((v: { id: number; action: 'submit' | 'retire'; rowVersion: string; reason?: string }) =>
    http.post<Policy>(`${base}/policies/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useNewVersion = () => useCm((v: { id: number }) => http.post<Policy>(`${base}/policies/${v.id}/versions`, {}));
/** Read-only: nothing is saved. */
export const useSimulate = () =>
  useMutation({ mutationFn: (v: { id: number; deals?: SimDealInput[]; partnerId?: number; asOf?: string }) =>
    http.post<Simulation>(`${base}/policies/${v.id}/simulate`, { deals: v.deals, partnerId: v.partnerId, asOf: v.asOf }) });
export const useRecalculate = () => useCm((v: { partnerId?: number; from?: string; to?: string }) => http.post<RecalcResult>(`${base}/recalculate`, v));
export const useGenerateStatement = () =>
  useCm((v: { partnerId: number; legalEntityId: number; periodFrom: string; periodTo: string }) => http.post<Statement>(`${base}/statements`, v));
export const useAdjust = () =>
  useCm((v: { id: number; amount: number; reason: string; transactionId?: number; rowVersion: string }) =>
    http.post<Statement>(`${base}/statements/${v.id}/adjustments`, v));
export const useRemoveAdjustment = () =>
  useCm((v: { id: number; lineId: number; rowVersion: string; reason?: string }) =>
    http.post<Statement>(`${base}/statements/${v.id}/adjustments/${v.lineId}/remove`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useStatementAction = () =>
  useCm((v: { id: number; action: 'submit' | 'cancel'; rowVersion: string; reason?: string }) =>
    http.post<Statement>(`${base}/statements/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useMarkPaid = () =>
  useCm((v: { id: number; rowVersion: string; paymentReference: string; paidDate: string }) => http.post<Statement>(`${base}/statements/${v.id}/mark-paid`, v));

/** Client-side checks mirroring the server (the server is the authority): stages add up to 100, tiers start at 0 and ascend. */
export function validatePolicy(p: Pick<PolicyInput, 'rules' | 'stages'>): string[] {
  const errs: string[] = [];
  const sum = p.stages.reduce((s, x) => s + (Number(x.pct) || 0), 0);
  if (p.stages.length === 0 || Math.abs(sum - 100) > 1e-9) errs.push('commission.err.stagesSum');
  if (p.stages.some((s) => s.trigger === 'PAID_PCT' && !(Number(s.paidPct) > 0 && Number(s.paidPct) <= 100))) errs.push('commission.err.paidPct');
  if (p.rules.components.length === 0) errs.push('commission.err.noComponent');
  for (const c of p.rules.components) {
    if (c.type === 'TIERED' && (c.tiers.length === 0 || c.tiers[0]?.from !== 0 || c.tiers.some((x, i) => i > 0 && x.from <= (c.tiers[i - 1]?.from ?? 0))))
      errs.push('commission.err.tiers');
    if (c.type === 'BONUS' && (c.amount === undefined) === (c.pct === undefined)) errs.push('commission.err.bonus');
  }
  const needsPeriod = p.rules.components.some((c) => c.type === 'TIERED' || c.type === 'BONUS') || p.rules.caps?.perPeriod !== undefined;
  if (needsPeriod && !p.rules.period) errs.push('commission.err.period');
  return errs;
}

/** Totals by status for the lines screen. */
export function sumByStatus(lines: Line[]): Record<string, number> {
  const out: Record<string, number> = {};
  for (const l of lines) out[l.status] = (out[l.status] ?? 0) + l.amount;
  return out;
}
