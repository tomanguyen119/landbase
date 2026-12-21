import { describe, expect, it } from 'vitest';
import { isRuleSet, parseSimulationInputs } from './api';

describe('rule engine simulation inputs (LD-060)', () => {
  it('accepts one object or an array of objects', () => {
    expect(parseSimulationInputs('{"AMOUNT": 40000000}')).toEqual([{ AMOUNT: 40000000 }]);
    expect(parseSimulationInputs('[{"PRICE": 1}, {"PRICE": 2}]')).toHaveLength(2);
    expect(parseSimulationInputs('  ')).toEqual([]);
  });
  it('refuses anything else', () => {
    expect(parseSimulationInputs('{bad')).toBeNull();
    expect(parseSimulationInputs('[1, 2]')).toBeNull();
    expect(parseSimulationInputs('"text"')).toBeNull();
  });
  it('recognises rule sets of extension points', () => {
    expect(isRuleSet('BRE.SAL.DEPOSIT.CREATE')).toBe(true);
    expect(isRuleSet('SAL_DEPOSIT_POLICY')).toBe(false);
  });
});
