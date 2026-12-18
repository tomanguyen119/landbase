import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { API_BASE, http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { newIdempotencyKey, useIdempotentMutation } from '../../platform/http/idempotency';
import { useAuthStore } from '../../platform/auth/authStore';
import { HttpError, type ApiEnvelope } from '../../platform/http/errors';
import type { GeneratedDocumentType } from '../../domain-ui/documentGeneration';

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
  amountDue: number; dueDate: string | null; graceDays: number; coveredByDeposit: boolean;
};
export type ContractSnapshot = {
  transactionNo: string; quotationNo: string; templateCode: string; templateVersionNo: number; documentId: number; documentVersionNo: number;
  signerUserId: number; expectedSignDate: string; netPriceExVat: number; vatAmount: number; maintenanceFee: number; totalPrice: number;
  depositsPaid: number; depositOffset: string; parties: { customerId: number; partyRole: string; ownershipPct: number | null }[];
  schedule: SnapshotInstallment[];
};
export type ContractVersion = {
  versionNo: number; documentId: number; documentVersionNo: number; contentSha256: string; changeNote: string | null; createdBy: number | null;
  createdAt: string; snapshot: ContractSnapshot;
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
  contractKind?: string; effectiveFrom: string; effectiveTo?: string; file: File };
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
    return http.upload<ContractTemplate>('/ctr/templates/merge', form);
  });

/**
 * Preview of a merge template with the data of a chosen record: the merged .docx comes back as a file (never stored, never cached) and is
 * saved by the browser. Errors come back in the usual envelope.
 */
export async function previewTemplate(templateId: number, recordId: number): Promise<{ blob: Blob; fileName: string }> {
  const headers: Record<string, string> = { 'X-LandBase-Client': 'web', 'Accept-Language': 'vi', 'Content-Type': 'application/json',
    'Idempotency-Key': newIdempotencyKey() };
  const token = useAuthStore.getState().accessToken;
  if (token) headers.Authorization = `Bearer ${token}`;
  const le = useLegalEntityStore.getState().current;
  if (le) headers['X-Legal-Entity-Id'] = le;
  const res = await fetch(`${API_BASE}/ctr/templates/${templateId}/preview`, { method: 'POST', headers, body: JSON.stringify({ recordId }),
    credentials: 'same-origin' });
  if (!res.ok) {
    const text = await res.text();
    const env = text ? (JSON.parse(text) as ApiEnvelope<unknown>) : null;
    throw new HttpError(res.status, env?.error?.code ?? `HTTP_${res.status}`, env?.error?.message ?? res.statusText, env?.error?.details, env?.traceId);
  }
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(res.headers.get('Content-Disposition') ?? '')?.[1];
  return { blob: await res.blob(), fileName: name ? decodeURIComponent(name) : `preview-${templateId}.docx` };
}
