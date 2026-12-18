import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useIdempotentMutation } from '../../platform/http/idempotency';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import type { Paged } from './api';

/**
 * Late-payment penalty (ADR-082, BQ-18 open): no default policy; a policy version is approved by workflow LATE_PENALTY_POLICY by someone other than
 * its author. "Tính thử" stores nothing; a notice is stored only when a person runs it, approved by a second person, then issued. Nothing here
 * charges the customer, changes a receivable or posts to the ledger.
 */
export const RATE_TYPES = ['PCT_PER_DAY', 'PCT_PER_YEAR_ACT365', 'FIXED_PER_DAY', 'NONE'] as const;
export const GRACE_SOURCES = ['POLICY', 'INSTALLMENT'] as const;
export const START_RULES = ['AFTER_DUE', 'AFTER_GRACE'] as const;
export const CAP_BASES = ['NONE', 'PCT_OF_OVERDUE', 'PCT_OF_CONTRACT_VALUE'] as const;
export const PENALTY_COMPONENTS = ['DEPOSIT', 'PRINCIPAL', 'MAINTENANCE_FEE', 'CERTIFICATE_FEE', 'OTHER'] as const;
export const NOTICE_STATUSES = ['DRAFT', 'APPROVED', 'ISSUED', 'WAIVE_PENDING', 'WAIVED', 'CANCELLED'] as const;

export type PenaltyPolicy = {
  id: number; legalEntityId: number; projectId: number | null; policyName: string; versionNo: number; rateType: string; ratePct: number | null;
  fixedAmountPerDay: number | null; graceDays: number; graceSource: string; startRule: string; capBasis: string; capPct: number | null; components: string;
  contractTemplateCode: string | null; clauseReference: string | null; legalReference: string | null; effectiveFrom: string; effectiveTo: string | null;
  status: string; createdBy: number | null; createdAt: string; submittedBy: number | null; submittedAt: string | null; approvedBy: number | null;
  approvedAt: string | null; note: string | null;
  /** ADR-095: contract penalty (% of the amount overdue at the end of the grace), separate from late interest. */
  contractPenaltyPct?: number | null;
};
export type PenaltyPolicyInput = {
  projectId?: number; policyName: string; rateType: string; ratePct?: number; fixedAmountPerDay?: number; graceDays: number; graceSource: string;
  startRule: string; capBasis: string; capPct?: number; components: string[]; contractTemplateCode?: string; clauseReference?: string;
  legalReference?: string; effectiveFrom: string; effectiveTo?: string; note?: string; contractPenaltyPct?: number;
};
/** ADR-095 (BQ-175): legal caps (system-level, read-only) and the business's late-penalty settings. */
export type LegalLimit = { limitCode: string; limitName: string; valuePct: number; effectiveFrom: string; effectiveTo: string | null; legalReference: string };
export type PenaltyLimits = {
  lateInterestMax: LegalLimit | null; lateInterestUnagreed: LegalLimit | null; commercialPenaltyMax: LegalLimit | null;
  settings: { basis: string; allowDepositComponent: boolean; allowMaintenanceFeeComponent: boolean; rounding: string };
};
/** Annual % of a late-interest rate (null for a fixed amount per day). */
export function annualPct(rateType: string, ratePct: number | null | undefined): number | null {
  if (rateType === 'NONE') return 0;
  if (ratePct == null || Number.isNaN(ratePct)) return null;
  if (rateType === 'PCT_PER_DAY') return ratePct * 365;
  if (rateType === 'PCT_PER_YEAR_ACT365') return ratePct;
  return null;
}
export type PenaltySegment = { from: string; to: string; days: number; balance: number; amount: number };
export type PenaltyPreviewLine = {
  installmentId: number; seqNo: number; installmentName: string; component: string; dueDate: string | null; principal: number; policyId: number | null;
  policyName: string | null; policyVersion: number | null; outcome: string; accrualFrom: string | null; accrualDays: number; overdueAtEnd: number;
  uncapped: number; cumulative: number; capApplied: boolean; previouslyAssessed: number; newAmount: number; periodFrom: string | null;
  segments: PenaltySegment[]; interestAmount?: number; contractPenaltyAmount?: number; legalCapApplied?: boolean;
};
export type PenaltyPreview = { transactionId: number; transactionNo: string | null; asOf: string; trialPolicyId: number | null; totalCumulative: number;
  totalNew: number; lines: PenaltyPreviewLine[] };
export type PenaltyNoticeLine = { id: number; installmentId: number; seqNo: number; installmentName: string; policyId: number; periodFrom: string;
  periodTo: string; accrualDays: number; overdueAtPeriodEnd: number; cumulativeAmount: number; previouslyAssessed: number; amount: number;
  capApplied: boolean; detailJson: string };
export type PenaltyNotice = {
  id: number; noticeNo: string; legalEntityId: number; transactionId: number; transactionNo: string | null; projectId: number; periodTo: string;
  totalAmount: number; lineCount: number; status: string; createdBy: number | null; createdAt: string; approvedBy: number | null; approvedAt: string | null;
  issuedBy: number | null; issuedAt: string | null; waiveFromStatus: string | null; waiveRequestedBy: number | null; waiveRequestedAt: string | null;
  waiveReason: string | null; waiveApprovedBy: number | null; waiveApprovedAt: string | null; cancelReason: string | null; lines: PenaltyNoticeLine[];
  /** ADR-095: partial waivers (four-eyes, with a reason). */
  waivedAmount?: number; waiveRequestAmount?: number | null; outstandingAmount?: number;
};
export type PenaltyRunResult = { periodTo: string; created: PenaltyNotice[]; skipped: { transactionId: number; transactionNo: string | null; reason: string }[] };
export type NoticeAction = 'approve' | 'issue' | 'cancel' | 'waive-request' | 'waive-approve' | 'waive-reject';

/** Buttons a user may see for a notice (the server re-checks permission and the four-eyes rule). */
export function noticeActions(status: string, can: { manage: boolean; approve: boolean; waive: boolean }): NoticeAction[] {
  const a: NoticeAction[] = [];
  if (status === 'DRAFT') {
    if (can.approve) a.push('approve');
    if (can.manage) a.push('cancel');
  }
  if (status === 'APPROVED' && can.manage) a.push('issue');
  if ((status === 'APPROVED' || status === 'ISSUED') && can.manage) a.push('waive-request');
  if (status === 'WAIVE_PENDING' && can.waive) a.push('waive-approve', 'waive-reject');
  return a;
}
export const actionNeedsReason = (a: NoticeAction) => a === 'cancel' || a === 'waive-request' || a === 'waive-reject';

const useLe = () => useLegalEntityStore((s) => s.current);

export function usePenaltyPolicies(params: { projectId?: number; status?: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['col', 'penalty', 'policies', le, params],
    queryFn: ({ signal }) => http.get<PenaltyPolicy[]>('/col/penalties/policies', params, signal) });
}
export function usePenaltyPreview(params: { transactionId: number; asOf?: string; policyId?: number } | null) {
  const le = useLe();
  return useQuery({ queryKey: ['col', 'penalty', 'preview', le, params], enabled: params != null,
    queryFn: ({ signal }) => http.get<PenaltyPreview>('/col/penalties/preview', params ?? undefined, signal) });
}
export function usePenaltyNotices(params: { projectId?: number; transactionId?: number; status?: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['col', 'penalty', 'notices', le, params],
    queryFn: ({ signal }) => http.get<PenaltyNotice[]>('/col/penalties/notices', params, signal) });
}
export function usePenaltyLimits(projectId?: number) {
  const le = useLe();
  return useQuery({ queryKey: ['col', 'penalty', 'limits', le, projectId],
    queryFn: ({ signal }) => http.get<PenaltyLimits>('/col/penalties/limits', projectId ? { projectId } : undefined, signal) });
}
export function usePenaltyProjects() {
  const le = useLe();
  return useQuery({ queryKey: ['col', 'penalty', 'projects', le],
    queryFn: ({ signal }) => http.get<Paged<{ id: number; projectCode: string; projectName: string }>>('/prj/projects', { pageSize: 200 }, signal) });
}

function usePenaltyMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['col', 'penalty'] }) });
}
export const useCreatePenaltyPolicy = () => usePenaltyMutation((v: PenaltyPolicyInput) => http.post<PenaltyPolicy>('/col/penalties/policies', v));
export const usePenaltyPolicyAction = () =>
  usePenaltyMutation((v: { id: number; action: 'submit' | 'retire' }) => http.post<PenaltyPolicy>(`/col/penalties/policies/${v.id}/${v.action}`, {}));
export const useRunPenaltyNotices = () =>
  useIdempotentMutation((v: { projectId?: number; transactionId?: number; periodTo?: string }, idempotencyKey) =>
    http.post<PenaltyRunResult>('/col/penalties/notices/run', v, { idempotencyKey }), [['col', 'penalty']]);
export const usePenaltyNoticeAction = () =>
  usePenaltyMutation((v: { id: number; action: NoticeAction; reason?: string; amount?: number }) =>
    http.post<PenaltyNotice>(`/col/penalties/notices/${v.id}/${v.action}`,
      actionNeedsReason(v.action) ? { reason: v.reason, ...(v.action === 'waive-request' && v.amount != null ? { amount: v.amount } : {}) } : {}));
