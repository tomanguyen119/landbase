import { describe, expect, it } from 'vitest';
import { businessDatePlus, formatRemaining, quotationActions } from './shared';

describe('sales helpers', () => {
  it('formats the remaining hold time', () => {
    expect(formatRemaining(0)).toBe('—');
    expect(formatRemaining(59)).toBe('0:00');
    expect(formatRemaining(3 * 3600 + 5 * 60)).toBe('3:05');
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
});
