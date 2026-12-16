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
