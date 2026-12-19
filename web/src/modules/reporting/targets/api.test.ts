import { describe, expect, it } from 'vitest';
import { achievementTone, periodLabel, planActions } from './api';

describe('target plans (ADR-102)', () => {
  it('offers actions by status and never approval', () => {
    expect(planActions('DRAFT', true)).toEqual(['submit', 'cancel']);
    expect(planActions('PENDING_APPROVAL', true)).toEqual(['cancel']);
    expect(planActions('APPROVED', true)).toEqual(['new-version']);
    expect(planActions('SUPERSEDED', true)).toEqual([]);
    expect(planActions('DRAFT', false)).toEqual([]);
  });

  it('labels periods by plan type', () => {
    expect(periodLabel('MONTH', '2027-03-01')).toBe('2027-03');
    expect(periodLabel('QUARTER', '2027-08-01')).toBe('2027-Q3');
    expect(periodLabel('YEAR', '2027-01-01')).toBe('2027');
  });

  it('tones achievement for display only', () => {
    expect(achievementTone(null)).toBeNull();
    expect([achievementTone(100), achievementTone(85), achievementTone(40)]).toEqual(['good', 'warn', 'bad']);
  });
});
