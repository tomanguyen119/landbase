import { describe, expect, it } from 'vitest';
import { childActions, contractActions, interimPreview } from './contractsApi';

describe('contractor contracts (ADR-118)', () => {
  it('offers approvals only to someone other than the preparer', () => {
    expect(contractActions({ status: 'DRAFT', createdBy: 7, settlementRequestedBy: null }, 7, true, true)).toEqual(['cancel']);
    expect(contractActions({ status: 'DRAFT', createdBy: 7, settlementRequestedBy: null }, 8, false, true)).toEqual(['activate']);
    expect(contractActions({ status: 'ACTIVE', createdBy: 7, settlementRequestedBy: null }, 8, true, true)).toEqual(['settlement/request']);
    expect(contractActions({ status: 'SETTLEMENT_PENDING', createdBy: 7, settlementRequestedBy: 8 }, 8, true, true)).toEqual(['settlement/return']);
    expect(contractActions({ status: 'SETTLED', createdBy: 7, settlementRequestedBy: 8 }, 9, true, true)).toEqual([]);
    expect(childActions({ status: 'DRAFT', createdBy: 3 }, 3, true, true)).toEqual(['cancel']);
    expect(childActions({ status: 'DRAFT', createdBy: 3 }, 4, false, true, true)).toEqual(['approve', 'reject']);
    expect(childActions({ status: 'APPROVED', createdBy: 3, invoicedAmount: 0 }, 4, false, true)).toEqual(['cancel']);
    expect(childActions({ status: 'APPROVED', createdBy: 3, invoicedAmount: 5 }, 4, false, true)).toEqual([]);
  });

  it('previews an interim certificate like the server: retention, then recovery capped by the outstanding advance', () => {
    expect(interimPreview(200_000_000, 5, 20, 40_000_000)).toEqual({ retention: 10_000_000, recovery: 40_000_000, net: 150_000_000 });
    expect(interimPreview(200_000_000, 5, 20, 15_000_000)).toEqual({ retention: 10_000_000, recovery: 15_000_000, net: 175_000_000 });
    expect(interimPreview(100, 0, 0, 0)).toEqual({ retention: 0, recovery: 0, net: 100 });
  });
});
