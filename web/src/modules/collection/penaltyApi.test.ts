import { describe, expect, it } from 'vitest';
import { actionNeedsReason, annualPct, noticeActions } from './penaltyApi';

describe('late-penalty notice actions (ADR-082)', () => {
  const all = { manage: true, approve: true, waive: true };
  it('offers approval of a draft only to approvers, issue only once approved', () => {
    expect(noticeActions('DRAFT', { manage: true, approve: false, waive: false })).toEqual(['cancel']);
    expect(noticeActions('DRAFT', all)).toEqual(['approve', 'cancel']);
    expect(noticeActions('APPROVED', all)).toEqual(['issue', 'waive-request']);
    expect(noticeActions('ISSUED', all)).toEqual(['waive-request']);
  });
  it('lets only waiver approvers decide a pending waiver and nothing follows a final state', () => {
    expect(noticeActions('WAIVE_PENDING', { manage: true, approve: true, waive: false })).toEqual([]);
    expect(noticeActions('WAIVE_PENDING', all)).toEqual(['waive-approve', 'waive-reject']);
    expect(noticeActions('WAIVED', all)).toEqual([]);
    expect(noticeActions('CANCELLED', all)).toEqual([]);
  });
  it('asks a reason to cancel, request or reject a waiver', () => {
    expect(['cancel', 'waive-request', 'waive-reject', 'approve'].map((a) => actionNeedsReason(a as never))).toEqual([true, true, true, false]);
  });
});

describe('annualPct (ADR-095 legal cap check)', () => {
  it('annualises a daily rate on 365 days, keeps a yearly rate, ignores a fixed amount', () => {
    expect(annualPct('PCT_PER_DAY', 0.05)).toBeCloseTo(18.25);
    expect(annualPct('PCT_PER_DAY', 0.06)).toBeCloseTo(21.9);
    expect(annualPct('PCT_PER_YEAR_ACT365', 20)).toBe(20);
    expect(annualPct('NONE', null)).toBe(0);
    expect(annualPct('FIXED_PER_DAY', null)).toBeNull();
    expect(annualPct('PCT_PER_DAY', undefined)).toBeNull();
  });
});
