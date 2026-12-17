/**
 * What the screen offers on a receipt. The server decides (two people, step-up, the deal's seller excluded); this only hides buttons that would
 * certainly be refused.
 */
export function receiptActions(status: string, createdBy: number | null, me: number | null, perms: { confirm: boolean; create: boolean }): ('confirm' | 'cancel')[] {
  if (status !== 'PENDING_CONFIRMATION') return [];
  const out: ('confirm' | 'cancel')[] = [];
  if (perms.confirm && me !== null && createdBy !== me) out.push('confirm');
  if (perms.create) out.push('cancel');
  return out;
}

/** Validation mirrored from the server for early feedback: whole VND, a bank reference for transfers, not in the future. */
export function receiptInputError(v: { channel: string; amount: string; bankReference: string; receivedDate: string }, today: string): string | null {
  const amount = Number(v.amount);
  if (!Number.isInteger(amount) || amount <= 0) return 'col.receipt.errAmount';
  if (v.channel === 'BANK_TRANSFER' && !v.bankReference.trim()) return 'col.receipt.errBankRef';
  if (!v.receivedDate || v.receivedDate > today) return 'col.receipt.errDate';
  return null;
}

/**
 * Allocation by hand, mirrored from the server for early feedback: whole VND amounts > 0, one line per installment, no line above what is left on
 * the installment, the total not above what is left on the receipt. Empty amounts are ignored.
 */
export function allocationError(lines: { installmentId: number; amount: string; outstanding: number }[], unallocated: number): string | null {
  const used = lines.filter((l) => l.amount.trim() !== '');
  if (used.length === 0) return 'col.allocate.errEmpty';
  let total = 0;
  for (const l of used) {
    const a = Number(l.amount);
    if (!Number.isInteger(a) || a <= 0) return 'col.receipt.errAmount';
    if (a > l.outstanding) return 'col.allocate.errInstallment';
    total += a;
  }
  if (new Set(used.map((l) => l.installmentId)).size !== used.length) return 'col.allocate.errDuplicate';
  return total > unallocated ? 'col.allocate.errReceipt' : null;
}

/**
 * Whether the screen offers to reverse an allocation line: a positive, not yet reversed line, not on a deposit installment, by someone other
 * than the person who allocated it. The server decides (step-up, the deal's seller excluded).
 */
export function canReverse(line: { amount: number; reversed: boolean; reversalOfId: number | null; createdBy: number | null }, isDeposit: boolean,
  me: number | null, perm: boolean): boolean {
  return perm && me !== null && line.amount > 0 && !line.reversed && line.reversalOfId === null && !isDeposit && line.createdBy !== me;
}
