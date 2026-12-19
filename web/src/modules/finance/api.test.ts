import { describe, expect, it } from 'vitest';
import { parseMoney, requestActions, toAllocations } from './api';

describe('finance helpers (ADR-097)', () => {
  it('reads money typed with separators as whole đồng', () => {
    expect(parseMoney('1.000.000')).toBe(1_000_000);
    expect(parseMoney('2 500 000')).toBe(2_500_000);
    expect(parseMoney('abc')).toBe(0);
  });
  it('keeps positive allocations once each, never above what is still open', () => {
    const open = [{ id: 1, outstanding: 110_000_000, reserved: 10_000_000 }, { id: 2, outstanding: 5_000_000, reserved: 0 }];
    expect(toAllocations([{ invoiceId: 1, amount: '200.000.000' }, { invoiceId: 1, amount: '1' }, { invoiceId: 2, amount: '0' }, { invoiceId: 9, amount: '5' }], open))
      .toEqual([{ invoiceId: 1, amount: 100_000_000 }]);
  });
  it('offers paying only to someone other than the author of an approved request', () => {
    expect(requestActions({ status: 'APPROVED', createdBy: 7 }, 7, true, true)).toEqual(['cancel']);
    expect(requestActions({ status: 'APPROVED', createdBy: 7 }, 8, false, true)).toEqual(['pay']);
    expect(requestActions({ status: 'DRAFT', createdBy: 7 }, 7, true, false)).toEqual(['submit', 'cancel']);
    expect(requestActions({ status: 'PAID', createdBy: 7 }, 8, true, true)).toEqual([]);
  });
});
