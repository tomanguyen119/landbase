import { describe, expect, it } from 'vitest';
import { customerMoneyAsRevenue, journalActions, toLines, toRuleRequest, totals } from './api';

describe('accounting', () => {
  it('drops empty lines and checks the balance', () => {
    const rows = [
      { accountId: 1 as const, debit: '1.000.000', credit: '', description: '' },
      { accountId: 2 as const, debit: '', credit: '1000000', description: ' Thu ' },
      { accountId: '' as const, debit: '5', credit: '', description: '' },
    ];
    expect(toLines(rows)).toEqual([
      { accountId: 1, debit: 1000000, credit: 0, description: null },
      { accountId: 2, debit: 0, credit: 1000000, description: 'Thu' },
    ]);
    expect(totals(rows).balanced).toBe(true);
    expect(totals(rows.slice(0, 1)).balanced).toBe(false);
  });
  it('never offers posting to the preparer', () => {
    expect(journalActions({ status: 'SUBMITTED', createdBy: 7, submittedBy: 7 }, 7, true, true)).toEqual(['cancel']);
    expect(journalActions({ status: 'SUBMITTED', createdBy: 7, submittedBy: 7 }, 8, false, true)).toEqual(['post', 'return']);
    expect(journalActions({ status: 'POSTED', createdBy: 7, submittedBy: 7 }, 8, true, true)).toEqual([]);
  });
});

describe('posting rules', () => {
  it('builds a rule request with an optional upper-cased variant', () => {
    expect(toRuleRequest({ sourceType: 'RECEIPT', variant: ' cash ', debitAccountId: '3', creditAccountId: '4', description: '' }))
      .toEqual({ sourceType: 'RECEIPT', variant: 'CASH', debitAccountId: 3, creditAccountId: 4 });
    expect(toRuleRequest({ sourceType: 'GOODS_RECEIPT', variant: '', debitAccountId: '1', creditAccountId: '2', description: 'Vật tư' }))
      .toEqual({ sourceType: 'GOODS_RECEIPT', debitAccountId: 1, creditAccountId: 2, description: 'Vật tư' });
  });
  it('flags customer money booked as revenue and carries the confirmation (ADR-117)', () => {
    expect(customerMoneyAsRevenue('RECEIPT', 'ASSET', 'REVENUE')).toBe(true);
    expect(customerMoneyAsRevenue('RECEIPT', 'ASSET', 'LIABILITY')).toBe(false);
    expect(customerMoneyAsRevenue('CUSTOMER_REFUND', 'REVENUE', 'ASSET')).toBe(true);
    expect(customerMoneyAsRevenue('GOODS_RECEIPT', 'ASSET', 'REVENUE')).toBe(false);
    expect(toRuleRequest({ sourceType: 'RECEIPT', variant: '', debitAccountId: '1', creditAccountId: '2', description: '', confirmRevenueAccount: true }))
      .toEqual({ sourceType: 'RECEIPT', debitAccountId: 1, creditAccountId: 2, confirmRevenueAccount: true });
  });
});
