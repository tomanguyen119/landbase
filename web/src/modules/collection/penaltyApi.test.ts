import { describe, expect, it } from 'vitest';
import { actionNeedsReason, noticeActions } from './penaltyApi';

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
