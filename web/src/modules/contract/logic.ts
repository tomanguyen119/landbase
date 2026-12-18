import type { Contract, ContractCheck } from './api';

export type ContractAction = 'newVersion' | 'runChecks' | 'submitReview' | 'legalReview' | 'recordSigned' | 'verifySigned' | 'cancel';
export type ContractPerms = {
  create: boolean; check: boolean; legalReview: boolean; signRecord: boolean; signVerify: boolean;
};

/**
 * What the screen offers on a contract (ADR-020). The server decides – separation of duties, step-up, checks – this only hides buttons that
 * would certainly be refused: the author never reviews, the recorder of the signed copy never verifies it, the deal's seller does neither.
 */
export function contractActions(c: Pick<Contract, 'status' | 'createdBy' | 'salesUserId' | 'signedRecordedBy'>, me: number | null,
  perms: ContractPerms): ContractAction[] {
  const out: ContractAction[] = [];
  const before = ['DRAFT', 'LEGAL_REVIEW', 'PENDING_APPROVAL', 'APPROVED'].includes(c.status);
  if (c.status === 'DRAFT' && perms.create) out.push('newVersion');
  if (before && perms.check) out.push('runChecks');
  if (c.status === 'DRAFT' && perms.create && perms.check) out.push('submitReview');
  if (c.status === 'LEGAL_REVIEW' && perms.legalReview && me !== null && me !== c.createdBy && me !== c.salesUserId) out.push('legalReview');
  if (c.status === 'APPROVED' && perms.signRecord) out.push('recordSigned');
  if (c.status === 'APPROVED' && c.signedRecordedBy !== null && perms.signVerify && me !== null && me !== c.signedRecordedBy && me !== c.salesUserId)
    out.push('verifySigned');
  if (before && perms.create) out.push('cancel');
  return out;
}

export function checkSummary(checks: readonly ContractCheck[]) {
  const count = (r: ContractCheck['result']) => checks.filter((c) => c.result === r).length;
  return { pass: count('PASS'), warn: count('WARN'), fail: count('FAIL'), total: checks.length };
}

/** A legal approval needs a note when a check warned (the server refuses otherwise). */
export function legalNoteRequired(checks: readonly ContractCheck[], decision: 'APPROVE' | 'REQUEST_CHANGES') {
  return decision === 'REQUEST_CHANGES' || checks.some((c) => c.result === 'WARN');
}

/** Template steps offered on screen (the approver acts from the approval inbox). */
export function templateActions(status: string, canManage: boolean): ('submit' | 'discard' | 'retire')[] {
  if (!canManage) return [];
  if (status === 'DRAFT') return ['submit', 'discard'];
  if (status === 'APPROVED') return ['retire'];
  return [];
}

/** A contract can be drafted from the deal page once the deposit is fully paid. */
export const canDraftContract = (txStatus: string | undefined, isActive: boolean) => isActive && txStatus === 'DEPOSITED';

/** ADR-090: deal statuses in which a payment method change may be asked (an accepted quotation exists; the server checks the rest). */
export function canChangePaymentMethod(status: string | undefined, isActive: boolean, hasPending: boolean) {
  return isActive && !hasPending && ['HOLD', 'BOOKED', 'DEPOSITED', 'CONTRACT_DRAFTING', 'CONTRACT_SIGNED'].includes(status ?? '');
}

/** Installments side by side for the before / after comparison: one row per position, the longer schedule decides the length. */
export function pairInstallments<T>(before: readonly T[], after: readonly T[]): [T | undefined, T | undefined][] {
  return Array.from({ length: Math.max(before.length, after.length) }, (_, i) => [before[i], after[i]]);
}
