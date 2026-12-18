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
