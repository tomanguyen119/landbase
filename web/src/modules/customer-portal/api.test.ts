import { describe, expect, it } from 'vitest';
import { canReply, outstandingByDeal, type PortalInstallment } from './api';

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
