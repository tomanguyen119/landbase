import { describe, expect, it } from 'vitest';
import { fromGrid, parseSteps, periodCount, toGrid, type CashFlowLine } from './analytics';

const lines: CashFlowLine[] = [
  { scenario: 'BASE', periodNo: 0, direction: 'OUTFLOW', categoryCode: 'LAND', description: 'Tiền đất', amount: 100 },
  { scenario: 'BASE', periodNo: 2, direction: 'INFLOW', categoryCode: 'SALES', description: null, amount: 150 },
  { scenario: 'OPTIMISTIC', periodNo: 1, direction: 'INFLOW', categoryCode: 'SALES', description: null, amount: 200 },
];

describe('investment analytics grid (ADR-102)', () => {
  it('turns the lines of one scenario into rows, inflows first, padded to the period count', () => {
    const grid = toGrid(lines, 'BASE', periodCount(lines));
    expect(grid.map((r) => [r.direction, r.categoryCode, r.amounts])).toEqual([
      ['INFLOW', 'SALES', [0, 0, 150]],
      ['OUTFLOW', 'LAND', [100, 0, 0]],
    ]);
  });

  it('round-trips the grid, drops zero cells and keeps the other scenarios', () => {
    const grid = toGrid(lines, 'BASE', 3);
    grid[0]!.amounts[1] = 50;
    const back = fromGrid(grid, 'BASE', lines);
    expect(back.filter((l) => l.scenario === 'OPTIMISTIC')).toHaveLength(1);
    expect(back.filter((l) => l.scenario === 'BASE').map((l) => [l.periodNo, l.categoryCode, l.amount])).toEqual([
      [1, 'SALES', 50], [2, 'SALES', 150], [0, 'LAND', 100],
    ]);
  });

  it('parses sensitivity steps without inventing defaults', () => {
    expect(parseSteps('')).toEqual([]);
    expect(parseSteps('-10; 10, 20')).toEqual([-10, 10, 20]);
    expect(parseSteps('−5 abc')).toEqual([-5]);
  });
});
