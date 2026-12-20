import { describe, expect, it } from 'vitest';
import { customerTotals, type CustomerContract, type CustomerSchedule } from './customer360';

const k = (id: number, status: string, v: number): CustomerContract => ({ id, contractNo: `HD${id}`, transactionId: id, transactionNo: null, propertyId: id,
  contractValueIncVat: v, status, signedDate: null, expectedSignDate: '2026-01-01', signedDocumentId: null });
const s = (paid: number, total: number, outs: number[]): CustomerSchedule => ({ id: 1, transactionId: 1, isCurrent: true, totalAmount: total, totalPaid: paid,
  status: 'ACTIVE', installments: outs.map((o, i) => ({ id: i, outstanding: o, dueDate: null, status: 'NOT_DUE' })) });

describe('customerTotals', () => {
  it('sums live contracts and the current schedules', () => {
    const r = customerTotals([k(1, 'SIGNED', 100), k(2, 'APPROVED', 50), k(3, 'CANCELLED', 999)], [s(30, 100, [40, 30]), s(10, 50, [40])]);
    expect(r).toMatchObject({ contractCount: 2, signedCount: 1, contractValue: 150, paid: 40, outstanding: 110, scheduled: 150 });
  });
  it('has no payment figures without schedules', () => {
    expect(customerTotals([], undefined)).toMatchObject({ contractCount: 0, paid: null, outstanding: null });
  });
});
