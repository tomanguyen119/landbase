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
  it('never offers reopen: a closed stage offers an adjustment stage (LD-041), nothing on a closed project', () => {
    expect(stageActions({ status: 'COMPLETED', checks: [] }, false)).toEqual(['ADJUST']);
    expect(stageActions({ status: 'SKIPPED', checks: [] }, false)).toEqual(['ADJUST']);
    expect(stageActions({ status: 'IN_PROGRESS', checks: [] }, true)).toEqual([]);
  });
  it('a stage needing a second approval is not skipped and, once requested, only withdrawn (LD-041)', () => {
    expect(stageActions({ status: 'NOT_STARTED', checks: [], requiresSecondApproval: true }, false)).toEqual(['START']);
    expect(stageActions({ status: 'IN_PROGRESS', checks: [], requiresSecondApproval: true }, false)).toEqual(['COMPLETE']);
    expect(stageActions({ status: 'PENDING_APPROVAL', checks: [], requiresSecondApproval: true }, false)).toEqual(['WITHDRAW']);
  });
  it('requires a reason to skip, withdraw or adjust', () => {
    expect([actionNeedsReason('SKIP'), actionNeedsReason('WITHDRAW'), actionNeedsReason('ADJUST'), actionNeedsReason('START'), actionNeedsReason('COMPLETE')])
      .toEqual([true, true, true, false, false]);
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
