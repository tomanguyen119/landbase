import { describe, expect, it } from 'vitest';
import { sumByStatus, validatePolicy, type Line, type Rules } from './api';

const rules: Rules = { base: 'NET_PRICE_EX_VAT', components: [{ type: 'PERCENT', pct: 1 }], rounding: { mode: 'DOWN', unit: 1 } };

describe('validatePolicy', () => {
  it('accepts stages adding up to 100', () => {
    expect(validatePolicy({ rules, stages: [{ trigger: 'DEPOSIT_PAID', pct: 30 }, { trigger: 'PAID_PCT', paidPct: 50, pct: 70 }] })).toEqual([]);
  });
  it('refuses stages not adding up to 100 and a paid % stage without its %', () => {
    expect(validatePolicy({ rules, stages: [{ trigger: 'DEPOSIT_PAID', pct: 60 }] })).toContain('commission.err.stagesSum');
    expect(validatePolicy({ rules, stages: [{ trigger: 'PAID_PCT', pct: 100 }] })).toContain('commission.err.paidPct');
  });
  it('needs a period for tiers and ascending tiers from 0', () => {
    const tiered: Rules = { ...rules, components: [{ type: 'TIERED', measure: 'UNITS', mode: 'WHOLE', tiers: [{ from: 1, pct: 1 }] }] };
    const errs = validatePolicy({ rules: tiered, stages: [{ trigger: 'DEPOSIT_PAID', pct: 100 }] });
    expect(errs).toContain('commission.err.tiers');
    expect(errs).toContain('commission.err.period');
  });
  it('needs exactly one of amount or pct for a bonus', () => {
    const bonus: Rules = { ...rules, components: [{ type: 'BONUS', measure: 'UNITS', threshold: 2 }], period: { countOn: 'DEPOSIT_PAID', kind: 'MONTH' } };
    expect(validatePolicy({ rules: bonus, stages: [{ trigger: 'DEPOSIT_PAID', pct: 100 }] })).toEqual(['commission.err.bonus']);
  });
});

describe('sumByStatus', () => {
  it('adds amounts per status, negatives included', () => {
    const l = (status: string, amount: number) => ({ status, amount }) as Line;
    expect(sumByStatus([l('EARNED', 100), l('EARNED', -30), l('PAID', 5)])).toEqual({ EARNED: 70, PAID: 5 });
  });
});
