import { useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useIdempotentMutation } from '../../platform/http/idempotency';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/** Contractor contracts (ADR-118): BOQ, variation orders, work acceptance, payment certificates, settlement. Amounts before VAT. */
export type ContractStatus = 'DRAFT' | 'ACTIVE' | 'SETTLEMENT_PENDING' | 'SETTLED' | 'CANCELLED';
export type DocStatus = 'DRAFT' | 'APPROVED' | 'REJECTED' | 'CANCELLED';
export type BoqLine = { id: number; seq: number; itemCode: string | null; description: string; unit: string; quantity: number; unitPrice: number; amount: number;
  costCode: string | null; variationId: number | null; acceptedQuantity: number; acceptedAmount: number };
export type Variation = { id: number; variationNo: string; title: string; reason: string; amount: number; status: DocStatus; createdBy: number | null;
  statusReason: string | null; rowVersion: string; lines: { id: number; contractLineId: number | null; description: string | null; unit: string | null;
    unitPrice: number | null; quantityDelta: number; amount: number }[] };
export type Acceptance = { id: number; acceptanceNo: string; acceptanceDate: string; documentId: number; amount: number; status: DocStatus; createdBy: number | null;
  statusReason: string | null; rowVersion: string; lines: { contractLineId: number; quantity: number; amount: number }[] };
export type CertificateKind = 'ADVANCE' | 'INTERIM' | 'RETENTION_RELEASE';
export type Certificate = { id: number; certificateNo: string; kind: CertificateKind; acceptanceId: number | null; grossAmount: number; advanceAmount: number;
  advanceRecovery: number; retentionHeld: number; retentionReleased: number; netAmount: number; status: DocStatus; createdBy: number | null;
  statusReason: string | null; rowVersion: string; invoicedAmount: number };
export type Position = { originalValue: number; currentValue: number; approvedVariations: number; acceptedValue: number; certifiedGross: number; advancePaid: number;
  advanceRecovered: number; advanceOutstanding: number; retentionHeld: number; retentionReleased: number; certifiedNet: number; invoicedAmount: number;
  remainingValue: number };
export type ContractorContract = { id: number; contractNo: string; supplierId: number; supplierName: string; projectId: number; contractType: string;
  priceType: string; title: string; signedDate: string | null; originalValue: number; currentValue: number; advanceAmount: number; advanceRecoveryPct: number;
  retentionPct: number; paymentTermDays: number | null; documentId: number | null; status: ContractStatus; createdBy: number | null;
  settlementRequestedBy: number | null; settledValue: number | null; statusReason: string | null; rowVersion: string; lines: BoqLine[]; variations: Variation[];
  acceptances: Acceptance[]; certificates: Certificate[]; position: Position };
export type ContractListItem = { id: number; contractNo: string; supplierName: string; projectId: number; contractType: string; title: string; currentValue: number;
  acceptedValue: number; status: ContractStatus; signedDate: string | null };

export const CONTRACT_TYPES = ['CONSTRUCTION', 'SUPPLY_INSTALL', 'SUPPLY', 'CONSULTING', 'OTHER'];
export const PRICE_TYPES = ['LUMP_SUM', 'FIXED_UNIT_PRICE', 'ADJUSTABLE_UNIT_PRICE', 'TIME_BASED', 'MIXED'];

const useLe = () => useLegalEntityStore((s) => s.current);
const INVALIDATE = [['pur'], ['bud']];

export function useContracts(params: { status?: string; q?: string; projectId?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'contracts', le, params], queryFn: ({ signal }) => http.get<ContractListItem[]>('/pur/contracts', params, signal) });
}
export function useContract(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'contract', le, id], queryFn: ({ signal }) => http.get<ContractorContract>(`/pur/contracts/${id}`, undefined, signal) });
}
export type BoqInput = { itemCode?: string; description: string; unit: string; quantity: number; unitPrice: number; costCode?: string };
export type ContractInput = { supplierId: number; projectId: number; contractType: string; priceType: string; title: string; signedDate?: string;
  advanceAmount: number; advanceRecoveryPct: number; retentionPct: number; paymentTermDays?: number; documentId?: number; lines: BoqInput[] };
export const useCreateContract = () =>
  useIdempotentMutation((v: ContractInput, idempotencyKey) => http.post<ContractorContract>('/pur/contracts', v, { idempotencyKey }), INVALIDATE);

export type ContractAction = 'activate' | 'cancel' | 'settlement/request' | 'settlement/approve' | 'settlement/return';
export const useContractAction = () =>
  useIdempotentMutation((v: { id: number; action: ContractAction; rowVersion: string; reason?: string; documentId?: number; signedDate?: string;
    overBudgetReason?: string }, idempotencyKey) =>
    http.post<ContractorContract>(`/pur/contracts/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason, documentId: v.documentId, signedDate: v.signedDate,
      overBudgetReason: v.overBudgetReason }, { idempotencyKey }), INVALIDATE);
export type ChildKind = 'variations' | 'acceptances' | 'certificates';
export const useChildAction = () =>
  useIdempotentMutation((v: { kind: ChildKind; id: number; action: 'approve' | 'reject' | 'cancel'; rowVersion: string; reason?: string; overBudgetReason?: string },
    idempotencyKey) => http.post<ContractorContract>(`/pur/${v.kind}/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason,
      overBudgetReason: v.overBudgetReason }, { idempotencyKey }), INVALIDATE);
export const useCreateVariation = () =>
  useIdempotentMutation((v: { contractId: number; title: string; reason: string; documentId?: number;
    lines: { contractLineId?: number; quantityDelta: number; description?: string; unit?: string; unitPrice?: number; costCode?: string }[] }, idempotencyKey) =>
    http.post<ContractorContract>(`/pur/contracts/${v.contractId}/variations`, v, { idempotencyKey }), INVALIDATE);
export const useCreateAcceptance = () =>
  useIdempotentMutation((v: { contractId: number; acceptanceDate: string; documentId: number; note?: string; lines: { contractLineId: number; quantity: number }[] },
    idempotencyKey) => http.post<ContractorContract>(`/pur/contracts/${v.contractId}/acceptances`, v, { idempotencyKey }), INVALIDATE);
export const useCreateCertificate = () =>
  useIdempotentMutation((v: { contractId: number; kind: CertificateKind; acceptanceId?: number; advanceAmount?: number; advanceRecovery?: number;
    retentionReleased?: number }, idempotencyKey) => http.post<ContractorContract>(`/pur/contracts/${v.contractId}/certificates`, v, { idempotencyKey }), INVALIDATE);

/**
 * Actions offered on a contract (the server checks them again): approvals only to someone other than the preparer
 * (activation ≠ author, settlement approval ≠ requester).
 */
export function contractActions(c: Pick<ContractorContract, 'status' | 'createdBy' | 'settlementRequestedBy'>, me: number | undefined, canManage: boolean,
  canApprove: boolean): ContractAction[] {
  const a: ContractAction[] = [];
  if (c.status === 'DRAFT' && canApprove && c.createdBy !== me) a.push('activate');
  if (c.status === 'DRAFT' && canManage) a.push('cancel');
  if (c.status === 'ACTIVE' && canManage) a.push('settlement/request');
  if (c.status === 'SETTLEMENT_PENDING' && canApprove && c.settlementRequestedBy !== me) a.push('settlement/approve');
  if (c.status === 'SETTLEMENT_PENDING' && canApprove) a.push('settlement/return');
  return a;
}

/** Approve is offered to someone other than the preparer of a draft; cancel to the preparer's role (an approved certificate: approvers, nothing invoiced). */
export function childActions(d: { status: DocStatus; createdBy: number | null; invoicedAmount?: number }, me: number | undefined, canManage: boolean,
  canApprove: boolean, rejectable = false): ('approve' | 'reject' | 'cancel')[] {
  const a: ('approve' | 'reject' | 'cancel')[] = [];
  if (d.status === 'DRAFT' && canApprove && d.createdBy !== me) a.push('approve');
  if (d.status === 'DRAFT' && canApprove && rejectable) a.push('reject');
  if (d.status === 'DRAFT' && canManage) a.push('cancel');
  if (d.status === 'APPROVED' && d.invoicedAmount !== undefined && canApprove && d.invoicedAmount === 0) a.push('cancel');
  return a;
}

/** What the next INTERIM certificate would pay, as the server computes it (retention, then recovery capped by the outstanding advance). */
export function interimPreview(gross: number, retentionPct: number, recoveryPct: number, outstandingAdvance: number) {
  const round = (x: number) => Math.round(x);
  const retention = round((gross * retentionPct) / 100);
  const recovery = Math.min(outstandingAdvance, gross - retention, round((gross * recoveryPct) / 100));
  return { retention, recovery, net: gross - retention - recovery };
}
