import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { useIdempotentMutation } from '../../platform/http/idempotency';
import type { GeneratedDocumentType } from '../../domain-ui/documentGeneration';
import type { FormulaTraceStepView } from '../../domain-ui/FormulaPriceNote';
import type { PenaltyTermsView } from '../../domain-ui/PaymentMethodSummary';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type ContractTemplate = {
  id: number; legalEntityId: number; templateCode: string; templateName: string; contractKind: string | null; projectId: number | null; versionNo: number;
  documentId: number; documentVersionNo: number; effectiveFrom: string; effectiveTo: string | null; status: string; createdBy: number | null;
  createdAt: string; submittedBy: number | null; submittedAt: string | null; approvedBy: number | null; approvedAt: string | null;
  closeReason: string | null; rowVersion: string;
  /** ADR-085: set for .docx merge templates (approved through DOC_TEMPLATE), null for the contract file templates. */
  documentType: GeneratedDocumentType | null; mergeFields: { fields: string[]; blocks: Record<string, string[]> } | null; containsPii: boolean;
};
export type SnapshotInstallment = {
  seqNo: number; lineName: string; triggerType: string; component: string; milestoneCode: string | null; principalExVat: number; vat: number;
  amountDue: number; dueDate: string | null; graceDays: number; coveredByDeposit: boolean; dueTermText?: string | null;
};
export type ContractSnapshot = {
  transactionNo: string; quotationNo: string; templateCode: string; templateVersionNo: number; documentId: number; documentVersionNo: number;
  signerUserId: number; expectedSignDate: string; netPriceExVat: number; vatAmount: number; maintenanceFee: number; totalPrice: number;
  depositsPaid: number; depositOffset: string; parties: { customerId: number; partyRole: string; ownershipPct: number | null }[];
  schedule: SnapshotInstallment[];
  /** ADR-089: the payment method and the penalty policy agreed in this version. */
  paymentMethodName?: string | null; penaltyPolicyId?: number | null;
};
export type ContractVersion = {
  versionNo: number; documentId: number; documentVersionNo: number; contentSha256: string; changeNote: string | null; createdBy: number | null;
  createdAt: string; snapshot: ContractSnapshot;
  /** ADR-090: CONTENT, or the amendment of a signed contract recorded as its own version. */
  versionKind?: 'CONTENT' | 'PAYMENT_METHOD_AMENDMENT'; paymentMethodChangeId?: number | null;
};
export type ContractCheck = {
  runNo: number; versionNo: number; checkCode: string; result: 'PASS' | 'WARN' | 'FAIL'; message: string; detailJson: string | null; asOfDate: string;
  createdAt: string;
};
export type Contract = {
  id: number; contractNo: string; legalEntityId: number; contractKind: string; transactionId: number; transactionNo: string | null; projectId: number;
  propertyId: number; salesUserId: number; templateId: number; quotationId: number; contractValueExVat: number; landValueDeductible: number;
  vatAmount: number; maintenanceFee: number; contractValueIncVat: number; expectedSignDate: string; signerUserId: number; currentVersionNo: number;
  approvedVersionNo: number | null; lastCheckRunNo: number; status: string; legalReviewedBy: number | null; legalReviewedAt: string | null;
  legalReviewNote: string | null; submittedAt: string | null; approvedBy: number | null; approvedAt: string | null; signatureMethod: string | null;
  signedDate: string | null; effectiveDate: string | null; signedDocumentId: number | null; signedRecordedBy: number | null;
  signedRecordedAt: string | null; signedVerifiedBy: number | null; signedVerifiedAt: string | null; cancelReason: string | null;
  createdBy: number | null; createdAt: string; rowVersion: string; versions: ContractVersion[]; latestChecks: ContractCheck[];
  paymentMethod?: { id: number; planCode: string; planName: string; planType: string; versionNo: number; status: string;
    penalty: (PenaltyTermsView & { policyId: number }) | null } | null;
};
export type SigningAuthority = {
  id: number; legalEntityId: number; userId: number; userName: string | null; documentScope: string; maxAmount: number | null; projectId: number | null;
  authorizationDocNo: string | null; documentId: number | null; validFrom: string; validTo: string | null; status: string; createdBy: number | null;
  createdAt: string; approvedBy: number | null; approvedAt: string | null; revokedAt: string | null; revokeReason: string | null;
};

export const TEMPLATE_KINDS = ['SALE_APARTMENT', 'SALE_HOUSE', 'LAND_USE_TRANSFER', 'DEPOSIT_AGREEMENT', 'APPENDIX', 'LIQUIDATION'] as const;
export const SALE_KINDS = ['SALE_APARTMENT', 'SALE_HOUSE', 'LAND_USE_TRANSFER'] as const;
export const CONTRACT_STATUSES = ['DRAFT', 'LEGAL_REVIEW', 'PENDING_APPROVAL', 'APPROVED', 'SIGNED', 'CANCELLED'] as const;
export const SIGNING_SCOPES = ['SALE_CONTRACT', 'DEPOSIT_AGREEMENT', 'HANDOVER_MINUTES', 'ALL'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);

export function useTemplates(params: { contractKind?: string; status?: string; projectId?: number; page?: number; documentType?: string; mergeOnly?: boolean },
  enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['ctr', 'templates', le, params], queryFn: ({ signal }) => http.get<Paged<ContractTemplate>>('/ctr/templates', params, signal),
    enabled });
}
export function useContracts(params: { transactionId?: number; projectId?: number; status?: string; page?: number } & Record<string, string | number | undefined>,
  enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['ctr', 'contracts', le, params], queryFn: ({ signal }) => http.get<Paged<Contract>>('/ctr/contracts', params, signal),
    enabled });
}
/** ADR-127: counts and values of the contracts in scope; settled = signed with nothing outstanding on the current schedule (M12). */
export type ContractSummary = {
  total: number; byStatus: Record<string, number>; valueIncVat: number; signedValueIncVat: number; settled: number; settledValueIncVat: number;
  createdLast30: number; createdPrev30: number; asOf: string;
};
export function useContractSummary(params: { projectId?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['ctr', 'contracts', 'summary', le, params],
    queryFn: ({ signal }) => http.get<ContractSummary>('/ctr/contracts/summary', params, signal) });
}
/** ADR-127: payment progress of contracts from the current schedule of their deal (cash collected, not accounting revenue). */
export type ContractProgress = {
  contractId: number; transactionId: number; contractValueIncVat: number; hasSchedule: boolean; due: number; paid: number; waived: number;
  outstanding: number; settled: boolean;
};
export function useContractProgress(ids: number[]) {
  const le = useLe();
  const key = [...ids].sort((a, b) => a - b).join(',');
  return useQuery({ queryKey: ['ctr', 'contracts', 'progress', le, key], enabled: ids.length > 0,
    queryFn: ({ signal }) => http.get<ContractProgress[]>('/ctr/contracts/progress', { ids: key }, signal),
    select: (rows) => Object.fromEntries((Array.isArray(rows) ? rows : []).map((r) => [r.contractId, r])) as Record<number, ContractProgress> });
}
export type ProjectOption = { id: number; projectCode: string; projectName: string };
/** Projects for the filter and the panel (read through the prj API – modules never import each other). */
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['ctr', 'project-options', le], staleTime: 60_000,
    queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal).then((r) => r?.items ?? []) });
}
export const CONTRACT_SORTS = ['no', 'value', 'date', 'created'] as const;

export function useContract(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['ctr', 'contract', le, id], queryFn: ({ signal }) => http.get<Contract>(`/ctr/contracts/${id}`, undefined, signal) });
}
export function useSigningAuthorities(params: { userId?: number; status?: string }, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['core', 'signing-authorities', le, params],
    queryFn: ({ signal }) => http.get<SigningAuthority[]>('/core/signing-authorities', params, signal), enabled });
}

/** Contract steps move the deal and the schedules too: refresh contracts, sales and collections. */
function useCtrMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: fn,
    onSuccess: () => {
      for (const key of ['ctr', 'sal', 'col', 'core', 'wf']) void qc.invalidateQueries({ queryKey: [key] });
    },
  });
}

export type TemplateInput = { legalEntityId: number; templateCode: string; templateName: string; contractKind: string; projectId?: number;
  documentId: number; effectiveFrom: string; effectiveTo?: string };
export const useCreateTemplate = () => useCtrMutation((v: TemplateInput) => http.post<ContractTemplate>('/ctr/templates', v));
export const useTemplateAction = () =>
  useCtrMutation((v: { id: number; action: 'submit' | 'discard' | 'retire'; rowVersion: string; reason?: string }) =>
    http.post<ContractTemplate>(`/ctr/templates/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));

export type ContractInput = { transactionId: number; templateId: number; documentId: number; signerUserId: number; expectedSignDate: string;
  changeNote?: string };
export const useCreateContract = () =>
  useIdempotentMutation((v: ContractInput, idempotencyKey) => http.post<Contract>('/ctr/contracts', v, { idempotencyKey }), [['ctr'], ['sal'], ['col'], ['core'], ['wf']]);

export type ContractStep =
  | { kind: 'versions'; body: { documentId?: number; templateId?: number; signerUserId?: number; expectedSignDate?: string; changeNote: string } }
  | { kind: 'checks/run'; body: { submitForReview: boolean } }
  | { kind: 'legal-review'; body: { decision: 'APPROVE' | 'REQUEST_CHANGES'; note?: string } }
  | { kind: 'record-signed'; body: { signedDate: string; signedDocumentId: number } }
  | { kind: 'verify-signed'; body: Record<string, never> }
  | { kind: 'cancel'; body: { reason: string } };
export const useContractStep = () =>
  useCtrMutation((v: { id: number; rowVersion: string; step: ContractStep }) =>
    http.post<Contract>(`/ctr/contracts/${v.id}/${v.step.kind}`, { ...v.step.body, rowVersion: v.rowVersion }));

export type SigningAuthorityInput = { legalEntityId: number; userId: number; documentScope: string; maxAmount?: number; projectId?: number;
  authorizationDocNo: string; documentId: number; validFrom: string; validTo?: string };
export const useCreateSigningAuthority = () =>
  useCtrMutation((v: SigningAuthorityInput) => http.post<SigningAuthority>('/core/signing-authorities', v));
export const useSigningAuthorityAction = () =>
  useCtrMutation((v: { id: number; action: 'approve' | 'revoke'; reason?: string }) =>
    http.post<SigningAuthority>(`/core/signing-authorities/${v.id}/${v.action}`, v.action === 'revoke' ? { reason: v.reason } : {}));

// ------------------------------------------------------------------------------------------------ ADR-085 merge templates

export type MergeFieldKind = 'Text' | 'Date' | 'Money' | 'Number' | 'Percent';
export type MergeField = { code: string; label: string; kind: MergeFieldKind; pii: boolean };
export type DocumentFieldReference = {
  documentType: GeneratedDocumentType; label: string; sourceLabel: string; groups: { code: string; label: string; fields: MergeField[] }[];
  blocks: { code: string; label: string; fields: MergeField[] }[]; customFields: { code: string; label: string; entityType: string; dataType: string }[];
  wordsSuffix: string;
};
export function useDocumentFields(documentType: GeneratedDocumentType, enabled = true) {
  return useQuery({ queryKey: ['ctr', 'document-fields', documentType],
    queryFn: ({ signal }) => http.get<DocumentFieldReference>('/ctr/document-fields', { documentType }, signal), enabled, staleTime: 60_000 });
}

export type MergeTemplateInput = { legalEntityId: number; templateCode: string; templateName: string; documentType: GeneratedDocumentType;
  contractKind?: string; effectiveFrom: string; effectiveTo?: string; file: File;
  /** ADR-096 (BQ-179): missing handover figures print "……" to be filled by hand instead of blocking the minutes. */
  allowHandwriting?: boolean };
export const useUploadMergeTemplate = () =>
  useCtrMutation((v: MergeTemplateInput) => {
    const form = new FormData();
    form.set('legalEntityId', String(v.legalEntityId));
    form.set('templateCode', v.templateCode);
    form.set('templateName', v.templateName);
    form.set('documentType', v.documentType);
    if (v.contractKind) form.set('contractKind', v.contractKind);
    form.set('effectiveFrom', v.effectiveFrom);
    if (v.effectiveTo) form.set('effectiveTo', v.effectiveTo);
    form.set('file', v.file);
    if (v.allowHandwriting) form.set('allowHandwriting', 'true');
    return http.upload<ContractTemplate>('/ctr/templates/merge', form);
  });

/** How amounts are written in words (ADR-096, BQ-179): regional variants only; the server refuses anything else. */
export type NumberWordsOptions = { zero: string; thousand: string; fourAfterTens: string };
export type NumberWordsSetting = { options: NumberWordsOptions; isDefault: boolean; sample: string; zeroChoices: string[]; thousandChoices: string[];
  fourChoices: string[] };
export const useNumberWords = () =>
  useQuery({ queryKey: ['ctr', 'settings', 'number-words'], queryFn: ({ signal }) => http.get<NumberWordsSetting>('/ctr/settings/number-words', undefined, signal) });
export const useSaveNumberWords = () => useCtrMutation((v: NumberWordsOptions) => http.put<NumberWordsSetting>('/ctr/settings/number-words', v));

/**
 * Preview of a merge template with the data of a chosen record: the merged .docx comes back as a file (never stored, never cached) and is
 * saved by the browser. Errors come back in the usual envelope.
 */
export async function previewTemplate(templateId: number, recordId: number): Promise<{ blob: Blob; fileName: string }> {
  // Through the shared client: an expired access token is refreshed and STEP_UP_REQUIRED (personal data) opens the re-authentication prompt.
  const { blob, fileName } = await http.postBlob(`/ctr/templates/${templateId}/preview`, { recordId });
  return { blob, fileName: fileName ?? `preview-${templateId}.docx` };
}

// ------------------------------------------------------------------------------------------------ ADR-090 payment method change

export type PmcInstallment = { seqNo: number; name: string; component: string; dueDate: string | null; dueTermText: string | null; amountDue: number;
  amountPaid: number; status: string | null };
export type PmcSide = { planId: number; planName: string | null; totalPrice: number; netPriceExVat: number; vatAmount: number; maintenanceFee: number;
  discountTotal: number; installments: PmcInstallment[] };
export type PmcPreview = { phase: 'BEFORE_SIGNING' | 'AFTER_SIGNING'; transactionId: number; transactionNo: string; contractId: number | null;
  contractNo: string | null; contractStatus: string | null; from: PmcSide; to: PmcSide; paidAmount: number; effectiveDate: string;
  requiresDiscountApproval: boolean; approverRole: string | null; approvalVariant: string; warnings: string[]; fingerprint: string;
  reprice: PmcReprice;
  /** ADR-094 (BQ-187 / BQ-197): the legal collection ceilings checked on the new price (a breach is refused by the server). */
  legalCaps?: PmcCapCheck | null;
  /** ADR-094 (BQ-200): new installments already due on the signing date – overdue at once (the grace still applies). */
  overdueAtOnce?: PmcOverdueInstallment[] | null };
export type PmcCapLimit = { code: 'DEPOSIT' | 'FIRST' | 'BEFORE_HANDOVER' | 'BEFORE_CERTIFICATE'; amount: number; limit: number; pct: number; maxPct: number;
  passed: boolean; breachSeqNo: number | null; collectedAlone: boolean };
export type PmcCapCheck = { ruleCode: string; ruleVersionNo: number; basis: string; basisAmount: number; foreignInvestedSeller: boolean;
  legalReference: string | null; limits: PmcCapLimit[]; passed: boolean };
export type PmcOverdueInstallment = { seqNo: number; name: string; dueDate: string; amountDue: number; daysOverdue: number; graceDays: number };
/** ADR-094 (BQ-200 / BQ-201): what signing on a date does – re-split of the remainder (money received since the approval), overdue lines, warnings. */
export type PmcSignPreview = { id: number; signedDate: string; rescheduled: boolean; overdueAtOnce: PmcOverdueInstallment[]; warnings: string[];
  preview: PmcPreview };
/** How the new price was computed (ADR-090 pricing seam): repricer, configured formula + version (null = quotation calculator). */
export type PmcReprice = { repricerCode: string; formulaCode: string | null; formulaVersionNo: number | null; explanation: string;
  priceLines: { code: string; label: string; before: number; after: number }[]; formulaTrace?: FormulaTraceStepView[] | null };
export type PaymentMethodChange = { id: number; changeNo: string; transactionId: number; projectId: number; contractId: number | null;
  phase: 'BEFORE_SIGNING' | 'AFTER_SIGNING'; fromPlanId: number; toPlanId: number; fromTotalPrice: number; toTotalPrice: number; paidAmount: number;
  reason: string; consentChannel: string; approvalVariant: string; status: 'PENDING_APPROVAL' | 'APPROVED' | 'SIGNED' | 'REJECTED' | 'WITHDRAWN';
  submittedBy: number; submittedAt: string; approvedBy: number | null; approvedAt: string | null; effectiveDate: string | null;
  newQuotationId: number | null; newScheduleId: number | null; contractVersionNo: number | null; closeReason: string | null; rowVersion: string;
  preview: PmcPreview; repricerCode: string; formulaCode: string | null; formulaVersionNo: number | null;
  /** ADR-092: the evaluation snapshot of the price formula, and the signing of an amendment after signing (BQ-192: effective on that date). */
  formulaSnapshotId?: number | null; signedDate?: string | null; signedBy?: number | null; signedAt?: string | null;
  /** ADR-094: the schedule applied at signing when it was re-split (BQ-201), and the signing warnings (BQ-200). */
  signedPreview?: PmcPreview | null; warnings?: string[] | null };
export type PlanChoice = { id: number; planCode: string; planName: string; versionNo: number; status: string };
export const CONSENT_CHANNELS = ['IN_PERSON', 'PORTAL', 'EMAIL', 'ZALO'] as const;

export function usePaymentMethodChanges(transactionId: number, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['ctr', 'payment-method-changes', le, transactionId],
    queryFn: ({ signal }) => http.get<PaymentMethodChange[]>('/ctr/payment-method-changes', { transactionId }, signal), enabled });
}
/** The approved payment methods of the project the deal may move to. */
export function useApprovedPlans(projectId: number | undefined, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['ctr', 'plans', le, projectId],
    queryFn: ({ signal }) => http.get<PlanChoice[]>('/prop/payment-plan-templates', { projectId, status: 'APPROVED' }, signal),
    enabled: enabled && projectId !== undefined, staleTime: 60_000 });
}
/** Nothing is stored: the recomputation and the before / after comparison. */
export const usePaymentMethodChangePreview = () =>
  useMutation({ mutationFn: (v: { transactionId: number; toPlanId: number }) => http.post<PmcPreview>('/ctr/payment-method-changes/preview', v) });
export const useCreatePaymentMethodChange = () =>
  useIdempotentMutation((v: { transactionId: number; toPlanId: number; reason: string; consentChannel: string }, idempotencyKey) =>
    http.post<PaymentMethodChange>('/ctr/payment-method-changes', v, { idempotencyKey }), [['ctr'], ['sal'], ['col'], ['wf']]);
/** ADR-092 (BQ-192): records the signing date written on an approved amendment after signing; it applies from that date. */
export const usePaymentMethodChangeSignPreview = () =>
  useMutation({ mutationFn: (v: { id: number; signedDate: string }) =>
    http.post<PmcSignPreview>(`/ctr/payment-method-changes/${v.id}/sign-preview`, { signedDate: v.signedDate }) });
export const useSignPaymentMethodChange = () =>
  useIdempotentMutation((v: { id: number; rowVersion: string; signedDate: string }, idempotencyKey) =>
    http.post<PaymentMethodChange>(`/ctr/payment-method-changes/${v.id}/sign`, { rowVersion: v.rowVersion, signedDate: v.signedDate }, { idempotencyKey }),
    [['ctr'], ['sal'], ['col']]);
/** An approved change after signing waiting for the customer's signature (nothing applied yet). */
export const awaitingSignature = (x: Pick<PaymentMethodChange, 'status' | 'phase' | 'signedDate'>) =>
  x.status === 'APPROVED' && x.phase === 'AFTER_SIGNING' && !x.signedDate;
export const useWithdrawPaymentMethodChange = () =>
  useCtrMutation((v: { id: number; rowVersion: string; reason: string }) =>
    http.post<PaymentMethodChange>(`/ctr/payment-method-changes/${v.id}/withdraw`, { rowVersion: v.rowVersion, reason: v.reason }));

