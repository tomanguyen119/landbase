import { describe, expect, it } from 'vitest';
import { barData, filterValue, measureKey, pruneSort, type StudioQuery, type StudioResult } from './studio';

describe('report studio helpers', () => {
  it('parses filter values by column type and operator', () => {
    expect(filterValue('ID', 'eq', '12')).toBe(12);
    expect(filterValue('TEXT', 'in', 'FACEBOOK, ZALO,')).toEqual(['FACEBOOK', 'ZALO']);
    expect(filterValue('DATE', 'between', '2026-01-01', '2026-12-31')).toEqual(['2026-01-01', '2026-12-31']);
    expect(filterValue('DATE', 'between', '2026-01-01', '')).toBeNull();
    expect(filterValue('MONEY', 'gte', 'abc')).toBeNull();
    expect(filterValue('BOOL', 'eq', 'false')).toBe(false);
    expect(filterValue('TEXT', 'contains', '  ')).toBeNull();
  });
  it('drops a sort key that is no longer selected', () => {
    const q: StudioQuery = { dataset: 'LEADS', dimensions: ['Status'], measures: [{ column: 'Id', agg: 'count' }], filters: [],
      sort: [{ key: 'count_Id', dir: 'desc' }, { key: 'SourceChannel', dir: 'asc' }], limit: 100 };
    expect(measureKey(q.measures[0]!)).toBe('count_Id');
    expect(pruneSort(q).sort).toEqual([{ key: 'count_Id', dir: 'desc' }]);
  });
  it('draws bars only for one dimension and one measure', () => {
    const r: StudioResult = { dataset: 'LEADS', rowCount: 2, truncated: false, limit: 10,
      columns: [{ key: 'Status', label: 'Trạng thái', type: 'TEXT', kind: 'DIMENSION' }, { key: 'count_Id', label: 'Số lead', type: 'NUMBER', kind: 'MEASURE' }],
      rows: [['NEW', 4], ['LOST', 1]] };
    expect(barData(r, String)).toEqual([{ label: 'NEW', value: 4, share: 1 }, { label: 'LOST', value: 1, share: 0.25 }]);
    expect(barData({ ...r, columns: [...r.columns, r.columns[1]!] }, String)).toBeNull();
  });
});
