import { describe, expect, it } from 'vitest';
import { benefitTerms, remainingUnitsText, resultTone, splitLines } from './promotions';
import type { QuotePolicyLine } from './api';

const line = (code: string, result: string): QuotePolicyLine => ({ policyCode: code, effect: 'PRICE_REDUCTION', result, amount: 0, capped: false, manual: false });

describe('promotion helpers', () => {
  it('splits applied and skipped lines keeping the server order', () => {
    const r = splitLines([line('A', 'APPLIED'), line('B', 'SKIPPED_GROUP'), line('C', 'APPLIED')]);
    expect(r.applied.map((l) => l.policyCode)).toEqual(['A', 'C']);
    expect(r.skipped.map((l) => l.policyCode)).toEqual(['B']);
  });
  it('tones results by why they were not applied', () => {
    expect(resultTone('APPLIED')).toBe('success');
    expect(resultTone('QUOTA_EXHAUSTED')).toBe('warning');
    expect(resultTone('CONDITION_FALSE')).toBe('muted');
  });
  it('describes benefit terms and remaining quota', () => {
    expect(benefitTerms({ kind: 'INTEREST_SUPPORT', description: null, months: 18, maxRatePct: 8.5, maxLoanPctOfPrice: 70 })).toBe('18 tháng · ≤ 8.5%/năm · vay ≤ 70% giá');
    expect(benefitTerms(null)).toBeNull();
    expect(remainingUnitsText({ maxUnits: 10, maxAmount: null, perCustomerMaxUnits: null, perCustomerMaxAmount: null }, 3)).toBe('3/10');
    expect(remainingUnitsText(null, null)).toBeNull();
  });
});
