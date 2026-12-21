import { describe, expect, it } from 'vitest';
import { actionNeedsReason, checksEditable, checkTargets, lifecycleProgress, openRequired, stageActions } from './lifecycle';

const check = (isRequired: boolean, status: string) => ({ isRequired, status });

describe('stageActions (ADR-113)', () => {
  it('offers start or skip before the stage starts', () => {
    expect(stageActions({ status: 'NOT_STARTED', checks: [] }, false)).toEqual(['START', 'SKIP']);
  });
  it('offers complete only when no required check is pending', () => {
    expect(stageActions({ status: 'IN_PROGRESS', checks: [check(true, 'PENDING') as never] }, false)).toEqual(['SKIP']);
    expect(stageActions({ status: 'IN_PROGRESS', checks: [check(true, 'DONE'), check(false, 'PENDING')] as never }, false)).toEqual(['COMPLETE', 'SKIP']);
  });
  it('offers reopen for a completed or skipped stage, nothing on a closed project', () => {
    expect(stageActions({ status: 'COMPLETED', checks: [] }, false)).toEqual(['REOPEN']);
    expect(stageActions({ status: 'SKIPPED', checks: [] }, false)).toEqual(['REOPEN']);
    expect(stageActions({ status: 'IN_PROGRESS', checks: [] }, true)).toEqual([]);
  });
  it('requires a reason to skip or reopen', () => {
    expect([actionNeedsReason('SKIP'), actionNeedsReason('REOPEN'), actionNeedsReason('START'), actionNeedsReason('COMPLETE')]).toEqual([true, true, false, false]);
  });
});

describe('checks', () => {
  it('counts required pending checks and locks them on resolved stages', () => {
    expect(openRequired([check(true, 'PENDING'), check(true, 'NOT_APPLICABLE'), check(false, 'PENDING')])).toBe(1);
    expect(checksEditable('IN_PROGRESS', false)).toBe(true);
    expect(checksEditable('COMPLETED', false)).toBe(false);
    expect(checksEditable('NOT_STARTED', true)).toBe(false);
    expect(checkTargets('PENDING')).toEqual(['DONE', 'NOT_APPLICABLE']);
    expect(checkTargets('DONE')).toEqual(['PENDING']);
  });
  it('reports progress with skipped stages counted as resolved', () => {
    expect(lifecycleProgress([{ status: 'COMPLETED' }, { status: 'SKIPPED' }, { status: 'IN_PROGRESS' }, { status: 'NOT_STARTED' }]))
      .toEqual({ done: 1, skipped: 1, total: 4, pct: 50 });
    expect(lifecycleProgress([]).pct).toBe(0);
  });
});
