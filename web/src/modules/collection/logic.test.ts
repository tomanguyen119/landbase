import { describe, expect, it } from 'vitest';
import { allocationError, canReverse, receiptActions, receiptInputError } from './logic';

describe('collection helpers', () => {
  it('never offers confirming one’s own receipt, nor acting on a final one', () => {
    expect(receiptActions('PENDING_CONFIRMATION', 7, 7, { confirm: true, create: true })).toEqual(['cancel']);
    expect(receiptActions('PENDING_CONFIRMATION', 7, 8, { confirm: true, create: false })).toEqual(['confirm']);
    expect(receiptActions('PENDING_CONFIRMATION', 7, null, { confirm: true, create: false })).toEqual([]);
    expect(receiptActions('CONFIRMED', 7, 8, { confirm: true, create: true })).toEqual([]);
    expect(receiptActions('CANCELLED', 7, 8, { confirm: true, create: true })).toEqual([]);
  });
  it('checks amounts, bank references and dates before sending', () => {
    const ok = { channel: 'BANK_TRANSFER', amount: '100000000', bankReference: 'FT1', receivedDate: '2026-12-16' };
    expect(receiptInputError(ok, '2026-12-16')).toBeNull();
    expect(receiptInputError({ ...ok, amount: '0' }, '2026-12-16')).toBe('col.receipt.errAmount');
    expect(receiptInputError({ ...ok, amount: '10.5' }, '2026-12-16')).toBe('col.receipt.errAmount');
    expect(receiptInputError({ ...ok, bankReference: ' ' }, '2026-12-16')).toBe('col.receipt.errBankRef');
    expect(receiptInputError({ ...ok, channel: 'CASH', bankReference: '' }, '2026-12-16')).toBeNull();
    expect(receiptInputError({ ...ok, receivedDate: '2026-12-17' }, '2026-12-16')).toBe('col.receipt.errDate');
  });
});

describe('allocation helpers', () => {
  const lines = [{ installmentId: 1, amount: '100', outstanding: 100 }, { installmentId: 2, amount: '', outstanding: 500 }];
  it('checks amounts against the installment and the receipt', () => {
    expect(allocationError(lines, 100)).toBeNull();
    expect(allocationError(lines, 99)).toBe('col.allocate.errReceipt');
    expect(allocationError([{ installmentId: 1, amount: '101', outstanding: 100 }], 1000)).toBe('col.allocate.errInstallment');
    expect(allocationError([{ installmentId: 1, amount: '1.5', outstanding: 100 }], 1000)).toBe('col.receipt.errAmount');
    expect(allocationError([{ installmentId: 1, amount: '', outstanding: 100 }], 1000)).toBe('col.allocate.errEmpty');
    expect(allocationError([{ installmentId: 1, amount: '1', outstanding: 100 }, { installmentId: 1, amount: '1', outstanding: 100 }], 1000))
      .toBe('col.allocate.errDuplicate');
  });
  it('offers reversal only of someone else’s live allocation, never a deposit or a reversal line', () => {
    const line = { amount: 100, reversed: false, reversalOfId: null, createdBy: 5 };
    expect(canReverse(line, false, 6, true)).toBe(true);
    expect(canReverse(line, false, 5, true)).toBe(false);
    expect(canReverse(line, true, 6, true)).toBe(false);
    expect(canReverse(line, false, 6, false)).toBe(false);
    expect(canReverse({ ...line, reversed: true }, false, 6, true)).toBe(false);
    expect(canReverse({ ...line, amount: -100, reversalOfId: 3 }, false, 6, true)).toBe(false);
  });
});
