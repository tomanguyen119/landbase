import { describe, expect, it } from 'vitest';
import { ownerChange, protectionState, rateLabel } from './opportunityRules';

describe('ADR-116 opportunity / ownership helpers', () => {
  it('labels protection only while it lasts', () => {
    const now = new Date('2026-12-21T05:00:00Z');
    expect(protectionState(null, now)).toBe('NONE');
    expect(protectionState('2026-12-20T00:00:00Z', now)).toBe('NONE');
    expect(protectionState('2027-01-20T00:00:00Z', now)).toBe('PROTECTED');
  });

  it('builds the owner change only with an owner and a reason', () => {
    const base = { userId: 7, agency: '', until: '', reason: '  Khách do F1 giới thiệu ', rowVersion: 'rv' };
    expect(ownerChange({ ...base, userId: null })).toBeNull();
    expect(ownerChange({ ...base, reason: '   ' })).toBeNull();
    expect(ownerChange(base)).toEqual({ ownerUserId: 7, ownerAgencyPartnerId: null, protectedUntil: null, reason: 'Khách do F1 giới thiệu', rowVersion: 'rv' });
    const withAgency = ownerChange({ ...base, agency: '12', until: '2027-01-31' })!;
    expect(withAgency.ownerAgencyPartnerId).toBe(12);
    expect(withAgency.protectedUntil).toBe('2027-01-31T16:59:59.000Z');
  });

  it('never shows a missing rate as 0 %', () => {
    expect(rateLabel(null)).toBe('—');
    expect(rateLabel(50)).toBe('50 %');
  });
});
