import { describe, expect, it } from 'vitest';
import { barData, buildExpression, calcRefs, dimKey, expressionLabel, filterValue, measureKey, parseDim, pruneSort, sortOptions, type StudioQuery,
  type StudioResult } from './studio';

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
  it('names bucketed date dimensions and parses them back', () => {
    expect(dimKey('CreatedDate', 'quarter')).toBe('CreatedDate:quarter');
    expect(dimKey('Status', null)).toBe('Status');
    expect(parseDim('CreatedDate:month')).toEqual({ column: 'CreatedDate', bucket: 'month' });
    expect(parseDim('CreatedDate:decade')).toEqual({ column: 'CreatedDate', bucket: null });
  });
  it('builds calculated expressions from the builder and refuses non-numbers', () => {
    expect(buildExpression('sum_AmountPaid', '/', 'sum_AmountDue')).toBe('sum_AmountPaid / sum_AmountDue');
    expect(buildExpression('sum_Amount', '*', '1,5')).toBe('sum_Amount * 1.5');
    expect(buildExpression('sum_Amount', '-', '1; DROP')).toBeNull();
    expect(buildExpression('', '+', '2')).toBeNull();
    expect(calcRefs('sum_A / (count_Id + 2)')).toEqual(['sum_A', 'count_Id']);
    expect(expressionLabel('sum_A / count_Id', (k) => (k === 'sum_A' ? 'Tổng A' : 'Số'))).toBe('Tổng A ÷ Số');
  });
  it('keeps calculated, top-N and pivot consistent with the selection', () => {
    const q: StudioQuery = { dataset: 'LEADS', dimensions: ['CreatedDate:month', 'SourceChannel'], measures: [{ column: 'Id', agg: 'count' }],
      filters: [], sort: [{ key: 'calc_1', dir: 'desc' }], limit: 100,
      calculated: [{ label: 'Gấp đôi', expression: 'count_Id * 2', format: 'NUMBER' }, { label: 'Tỷ lệ', expression: 'count_Id / sum_Cost', format: 'PERCENT' }],
      top: { key: 'calc_1', n: 5, dir: 'desc' }, pivot: null };
    const p = pruneSort(q);
    expect(p.calculated).toEqual([q.calculated![0]]);
    expect(sortOptions(p)).toEqual(['CreatedDate:month', 'SourceChannel', 'count_Id', 'calc_1']);
    expect(p.top).toEqual(q.top);
    const piv = pruneSort({ ...q, pivot: { column: 'SourceChannel' } });
    expect(piv.top).toBeNull();
    expect(pruneSort({ ...q, dimensions: ['CreatedDate:month'], pivot: { column: 'SourceChannel' } }).pivot).toBeNull();
  });
});
