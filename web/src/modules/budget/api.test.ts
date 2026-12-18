import { describe, expect, it } from 'vitest';
import { budgetActions, duplicateCode, linesTotal, toLines } from './api';

describe('budget helpers', () => {
  it('drops empty rows, upper-cases codes and rounds amounts', () => {
    const rows = [{ costCode: 'xd.mong', description: 'Móng', amount: '120.000.000' }, { costCode: '', description: '', amount: '5' },
      { costCode: 'XD.THAN', description: 'Thân', amount: '30000000,6' }];
    expect(toLines(rows)).toEqual([{ costCode: 'XD.MONG', description: 'Móng', amount: 120_000_000 }, { costCode: 'XD.THAN', description: 'Thân', amount: 30_000_001 }]);
    expect(linesTotal(rows)).toBe(150_000_001);
  });
  it('finds a repeated cost code', () => {
    expect(duplicateCode([{ costCode: 'A1', description: 'x', amount: '1' }, { costCode: 'a1', description: 'y', amount: '2' }])).toBe('A1');
    expect(duplicateCode([{ costCode: 'A1', description: 'x', amount: '1' }])).toBeUndefined();
  });
  it('offers submit / cancel only to a manager of an open version', () => {
    expect(budgetActions('DRAFT', true)).toEqual(['submit', 'cancel']);
    expect(budgetActions('PENDING_APPROVAL', true)).toEqual(['cancel']);
    expect(budgetActions('APPROVED', true)).toEqual([]);
    expect(budgetActions('DRAFT', false)).toEqual([]);
  });
});
