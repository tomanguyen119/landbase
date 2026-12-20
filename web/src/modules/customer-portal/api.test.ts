import { describe, expect, it } from 'vitest';
import { canReply, nextDue, outstandingByDeal, type PortalInstallment } from './api';

const inst = (transactionId: number, outstanding: number) => ({ transactionId, outstanding }) as PortalInstallment;

describe('customer portal helpers', () => {
  it('sums what is still to pay per deal', () => {
    const m = outstandingByDeal([inst(1, 100), inst(1, 50), inst(2, 0)]);
    expect(m.get(1)).toBe(150);
    expect(m.get(2)).toBe(0);
    expect(m.has(3)).toBe(false);
  });
  it('lets the customer reply until the ticket is closed or cancelled', () => {
    expect(canReply('WAITING_CUSTOMER')).toBe(true);
    expect(canReply('RESOLVED')).toBe(true);
    expect(canReply('CLOSED')).toBe(false);
    expect(canReply('CANCELLED')).toBe(false);
  });
});

describe('nextDue', () => {
  const i = (id: number, dueDate: string | null, outstanding: number) => ({ id, transactionId: 1, transactionNo: 'GD1', scheduleKind: 'S', seqNo: id,
    installmentName: `Đợt ${id}`, component: 'PRINCIPAL', dueDate, amountDue: 100, amountPaid: 100 - outstanding, amountWaived: 0, outstanding, status: 'DUE' });
  it('picks the earliest dated installment still owing and counts the days', () => {
    const r = nextDue([i(1, '2026-12-01', 0), i(2, '2026-12-30', 50), i(3, '2026-12-25', 10), i(4, null, 99)], '2026-12-20');
    expect(r?.item.id).toBe(3);
    expect(r?.days).toBe(5);
  });
  it('is negative when overdue and null when nothing is owed', () => {
    expect(nextDue([i(1, '2026-12-18', 5)], '2026-12-20')?.days).toBe(-2);
    expect(nextDue([i(1, '2026-12-18', 0)], '2026-12-20')).toBeNull();
  });
});
