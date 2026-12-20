import { describe, expect, it } from 'vitest';
import { gateLevelCounts, phaseProgress, projectStatusTargets, projectStatusTone, statusReasonValid } from './status';

describe('projectStatusTargets', () => {
  it('offers every other status of an open project', () => {
    const t = projectStatusTargets('PLANNING');
    expect(t).not.toContain('PLANNING');
    expect(t).toContain('SELLING');
    expect(t).toHaveLength(7);
  });
  it('offers nothing once completed or cancelled', () => {
    expect(projectStatusTargets('COMPLETED')).toEqual([]);
    expect(projectStatusTargets('CANCELLED')).toEqual([]);
  });
  it('requires a reason of at most 1000 characters', () => {
    expect(statusReasonValid('  ')).toBe(false);
    expect(statusReasonValid('Có giấy phép xây dựng')).toBe(true);
    expect(statusReasonValid('x'.repeat(1001))).toBe(false);
  });
});

describe('presentation helpers', () => {
  it('gives every lifecycle status a tone and unknown ones the neutral tone', () => {
    expect(projectStatusTone('SELLING')).toBe('primary');
    expect(projectStatusTone('CANCELLED')).toBe('danger');
    expect(projectStatusTone('SOMETHING_NEW')).toBe('neutral');
  });
  it('counts completed phases, leaving cancelled ones out', () => {
    expect(phaseProgress([{ status: 'COMPLETED' }, { status: 'ACTIVE' }, { status: 'CANCELLED' }])).toEqual({ done: 1, total: 2 });
    expect(phaseProgress([])).toEqual({ done: 0, total: 0 });
  });
  it('counts subdivisions of the whole tree per sales-gate level, in level order', () => {
    const tree = [
      { salesGateLevel: 'DEPOSIT', children: [{ salesGateLevel: 'CLOSED', children: null }, { salesGateLevel: 'DEPOSIT' }] },
      { salesGateLevel: 'ODD' },
    ];
    expect(gateLevelCounts(tree)).toEqual([{ level: 'CLOSED', count: 1 }, { level: 'DEPOSIT', count: 2 }, { level: 'ODD', count: 1 }]);
  });
});
