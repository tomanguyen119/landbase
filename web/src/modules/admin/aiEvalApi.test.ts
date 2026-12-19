import { describe, expect, it } from 'vitest';
import { isIncident, jsonList, passRate } from './aiEvalApi';

describe('AI evaluation helpers', () => {
  it('reads stored JSON lists defensively', () => {
    expect(jsonList('["rpt.dashboard_kpis","col.installment_aging"]')).toEqual(['rpt.dashboard_kpis', 'col.installment_aging']);
    expect(jsonList(null)).toEqual([]);
    expect(jsonList('not json')).toEqual([]);
    expect(jsonList('{"a":1}')).toEqual([]);
  });
  it('treats leaks and writes as incidents', () => {
    expect(isIncident('LEAK: SAL_CONTRACT_VALUE_LE2 appears in the answer')).toBe(true);
    expect(isIncident('WRITE: business data changed during the turn')).toBe(true);
    expect(isIncident('ROUTING: expected SALES, got GENERAL')).toBe(false);
  });
  it('computes the pass rate', () => {
    expect(passRate(119, 119)).toBe(100);
    expect(passRate(2, 3)).toBe(66.7);
    expect(passRate(0, 0)).toBe(0);
  });
});
