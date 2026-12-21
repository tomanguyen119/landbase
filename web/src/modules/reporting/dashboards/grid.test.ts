import { describe, expect, it } from 'vitest';
import { pairSmallTiles } from './DashboardGrid';

const b = (key: string, w: number, h: number) => ({ key, x: 0, y: 0, w, h });

describe('pairSmallTiles', () => {
  it('pairs runs of small tiles and gives an odd last one the full width', () => {
    const m = pairSmallTiles([b('k1', 3, 2), b('k2', 3, 2), b('k3', 3, 2), b('c', 12, 4), b('k4', 3, 2), b('k5', 3, 2)]);
    expect([...m.values()]).toEqual([1, 1, 2, 2, 1, 1]);
  });
  it('keeps charts full width', () => expect(pairSmallTiles([b('c', 6, 4)]).get('c')).toBe(2));
});
