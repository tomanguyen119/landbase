import { describe, expect, it } from 'vitest';
import { computeStepStates } from '../../../domain-ui/processes/status';
import { SALES } from './fixture';

const tx = (value: string) => ({ entity: 'SalesTransaction', value });

describe('computeStepStates (ADR-121 live overlay)', () => {
  it('without a status every step is pending', () => {
    const r = computeStepStates(SALES, null);
    expect(new Set(Object.values(r.states))).toEqual(new Set(['pending']));
    expect(r.unmapped).toBe(false);
    expect(r.current).toEqual([]);
  });

  it('marks the current step and infers the steps before it', () => {
    const r = computeStepStates(SALES, tx('QUOTED'));
    expect(r.states).toMatchObject({ start: 'done', hold: 'done', quote: 'current', approve: 'pending', deposit: 'pending', contract: 'pending' });
    expect(r.current).toEqual(['quote']);
  });

  it('an optional step before a reached step is skipped, a required one is done; the loop back does not count', () => {
    const r = computeStepStates(SALES, tx('DEPOSITED'));
    // 'check' → 'quote' is a loop back: 'check' stays pending although 'quote' is done.
    expect(r.states).toMatchObject({ hold: 'done', quote: 'done', deposit: 'done', approve: 'skipped', check: 'pending' });
    const signed = computeStepStates(SALES, tx('CONTRACTED'));
    expect(signed.states).toMatchObject({ check: 'done', contract: 'done', approve: 'skipped', cancel: 'pending', end: 'pending' });
  });

  it('a failed status marks the step as error and blocks what follows (not the exception path)', () => {
    const r = computeStepStates(SALES, tx('DEPOSIT_FAILED'));
    expect(r.states).toMatchObject({ deposit: 'error', check: 'blocked', contract: 'blocked', end: 'blocked', quote: 'done', cancel: 'pending' });
  });

  it('an exception step can be current (cancelled transaction)', () => {
    const r = computeStepStates(SALES, tx('CANCELLED'));
    expect(r.states.cancel).toBe('current');
    expect(r.current).toEqual(['cancel']);
  });

  it('flags a status value no step maps instead of guessing', () => {
    const r = computeStepStates(SALES, tx('SOMETHING_NEW'));
    expect(r.unmapped).toBe(true);
    expect(new Set(Object.values(r.states))).toEqual(new Set(['pending']));
  });

  it('ignores statuses of other entities and accepts several statuses', () => {
    expect(computeStepStates(SALES, { entity: 'Contract', value: 'QUOTED' }).states.quote).toBe('pending');
    const r = computeStepStates(SALES, [{ entity: 'Contract', value: 'SIGNED' }, tx('HOLD')]);
    expect(r.states.hold).toBe('current');
    expect(r.unmapped).toBe(false);
  });

  it('is safe with cycles and edges to unknown steps', () => {
    const p = { ...SALES, edges: [...SALES.edges, { from: 'end', to: 'start' }, { from: 'ghost', to: 'hold' }] };
    expect(() => computeStepStates(p, tx('DEPOSITED'))).not.toThrow();
  });
});
