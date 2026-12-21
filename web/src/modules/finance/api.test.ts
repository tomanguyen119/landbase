import { describe, expect, it } from 'vitest';
import { parseMoney, positionRows, requestActions, toAllocations, type ProjectPosition } from './api';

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

describe('project finance position (ADR-117)', () => {
  const base: ProjectPosition = { projectId: 1, legalEntityId: 1, projectCode: 'P', projectName: 'P', asOf: '2026-12-21', contracts: null,
    receivables: { schedules: 1, scheduled: 300, collected: 300, waived: 0, outstanding: 0, notDue: 0, noDueDate: 0, dueInGrace: 0, overdue: 0,
      maintenanceFeeOutstanding: 0 },
    cashIn: { confirmedReceipts: 1, confirmed: 300, allocated: 300, depositAllocated: 300, unallocated: 0, pendingReceipts: 0, pending: 0 },
    revenue: { recognised: 0, notPostedYet: 0, revenueAccounts: 0, postedEntries: 0 }, costs: null, notAvailable: [], hiddenCount: 2 };
  it('keeps every figure apart and hides a part without permission instead of showing zero', () => {
    const rows = Object.fromEntries(positionRows(base).map((r) => [r.key, r.value]));
    expect(rows.cashConfirmed).toBe(300);          // a deposit is cash…
    expect(rows.revenueRecognised).toBe(0);        // …not revenue
    expect(rows.contractValueIncVat).toBeNull();   // hidden, not 0
    expect(rows.remainingBudget).toBeNull();
    expect(new Set(positionRows(base).map((r) => r.group))).toEqual(new Set(['contract', 'receivable', 'cash', 'revenue', 'cost']));
  });
});
