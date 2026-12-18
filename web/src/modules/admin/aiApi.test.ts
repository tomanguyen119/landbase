import { describe, expect, it } from 'vitest';
import { budgetUsedPct, currentMonth } from './aiApi';

describe('AI admin helpers', () => {
  it('computes the used share of the monthly budget including reservations', () => {
    expect(budgetUsedPct({ id: 1, periodMonth: '2026-12', costLimit: 200, usedCost: 50, reservedCost: 10, softLimitPct: 80, currency: 'USD' })).toBe(30);
    expect(budgetUsedPct({ id: 1, periodMonth: '2026-12', costLimit: 0, usedCost: 5, reservedCost: 0, softLimitPct: 80, currency: 'USD' })).toBe(0);
  });
  it('formats the current month as yyyy-MM', () => {
    expect(currentMonth()).toMatch(/^\d{4}-\d{2}$/);
  });
});
