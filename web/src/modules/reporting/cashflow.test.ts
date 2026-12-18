import { describe, expect, it } from 'vitest';
import { cumulativeNet } from './api';

describe('cumulativeNet', () => {
  it('adds the net of each month', () => {
    expect(cumulativeNet([{ month: '2026-12', expectedInflow: 10, committedOutflow: 4, net: 6 },
      { month: '2027-01', expectedInflow: 0, committedOutflow: 8, net: -8 }])).toEqual([6, -2]);
  });
  it('is unknown when a side is hidden', () => {
    expect(cumulativeNet([{ month: '2026-12', expectedInflow: 10, committedOutflow: null, net: null }])).toEqual([null]);
  });
});
