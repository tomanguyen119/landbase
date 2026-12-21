import { describe, expect, it } from 'vitest';
import { businessDatePlus, changeRequestOptions, formatRemaining, isOpenRequest, quotationActions } from './shared';

describe('sales helpers', () => {
  it('formats the remaining hold time', () => {
    expect(formatRemaining(0)).toBe('—');
    expect(formatRemaining(59)).toBe('0 phút');
    expect(formatRemaining(3 * 3600 + 5 * 60)).toBe('3 giờ 5 phút');
    expect(formatRemaining(10 * 86400 + 3600 + 7 * 60)).toBe('10 ngày 1 giờ');
    expect(formatRemaining(2 * 86400)).toBe('2 ngày');
  });
  it('computes business dates in UTC+7', () => {
    expect(businessDatePlus(0, new Date('2026-12-16T18:00:00Z'))).toBe('2026-12-17');
    expect(businessDatePlus(3, new Date('2026-12-16T01:00:00Z'))).toBe('2026-12-19');
  });
  it('never offers accepting an expired or unissued quotation', () => {
    expect(quotationActions('ISSUED', true)).not.toContain('accept');
    expect(quotationActions('DRAFT', false)).toEqual(['issue', 'cancel']);
    expect(quotationActions('PENDING_APPROVAL', false)).not.toContain('issue');
    expect(quotationActions('ACCEPTED', false)).toEqual([]);
  });
  it('offers cancellation for bookings and swaps for holds and bookings, one request at a time', () => {
    expect(changeRequestOptions('HOLD', true, false)).toEqual(['swap']);
    expect(changeRequestOptions('BOOKED', true, false)).toEqual(['cancel', 'swap']);
    expect(changeRequestOptions('BOOKED', true, true)).toEqual([]);
    expect(changeRequestOptions('CANCELLED', false, false)).toEqual([]);
    expect(isOpenRequest('PENDING_APPROVAL')).toBe(true);
    expect(isOpenRequest('COMPLETED')).toBe(false);
  });
});
