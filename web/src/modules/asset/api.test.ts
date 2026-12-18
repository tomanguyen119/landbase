import { describe, expect, it } from 'vitest';
import { assetActions, parseVnd } from './api';

describe('asset helpers', () => {
  it('offers actions by status to managers only', () => {
    expect(assetActions('ACTIVE', true)).toEqual(['transfer', 'dispose']);
    expect(assetActions('PENDING_DISPOSAL', true)).toEqual(['withdraw']);
    expect(assetActions('DISPOSED', true)).toEqual([]);
    expect(assetActions('ACTIVE', false)).toEqual([]);
  });
  it('parses typed amounts', () => {
    expect(parseVnd('455.000.000')).toBe(455_000_000);
    expect(parseVnd('20 000 000,6')).toBe(20_000_001);
    expect(parseVnd('')).toBeUndefined();
  });
});

describe('depreciation run actions', () => {
  it('lets only someone other than the preparer confirm a draft', async () => {
    const { runActions } = await import('./api');
    expect(runActions({ status: 'DRAFT', createdBy: 5 }, 5, true, true)).toEqual(['recalculate', 'cancel']);
    expect(runActions({ status: 'DRAFT', createdBy: 5 }, 6, false, true)).toEqual(['confirm']);
    expect(runActions({ status: 'CONFIRMED', createdBy: 5 }, 6, true, true)).toEqual([]);
  });
});
