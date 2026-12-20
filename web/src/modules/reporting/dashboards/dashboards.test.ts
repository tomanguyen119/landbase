import { describe, expect, it } from 'vitest';
import type { StudioResult } from '../studio';
import type { Visual } from './api';
import { bottom, compact, flow, keyStep, move, overlaps, resize, type Box } from './layout';
import { agingRank, presetRange, toCategoryData, toKpi, toSlices, toTable } from './transform';

const V = (v: Partial<Visual> = {}): Visual => ({ x: null, series: null, measures: [], orientation: 'VERTICAL', stacked: false, area: false,
  donut: false, goodWhen: 'UP', dateColumn: null, ...v });
const label = (_: unknown, v: unknown) => `L:${String(v)}`;

const twoDims: StudioResult = {
  dataset: 'LEADS', rowCount: 4, truncated: false, limit: 100,
  columns: [{ key: 'CreatedMonth', label: 'Tháng', type: 'MONTH', kind: 'DIMENSION' }, { key: 'SourceChannel', label: 'Nguồn', type: 'TEXT', kind: 'DIMENSION' },
    { key: 'count_Id', label: 'Số lead', type: 'NUMBER', kind: 'MEASURE' }],
  rows: [['2026-02', 'ZALO', 2], ['2026-01', 'FACEBOOK', 3], ['2026-02', 'FACEBOOK', 1], ['2026-01', 'GOOGLE', 4]],
};

describe('result → chart data', () => {
  it('pivots the series dimension in a stable order and sorts time axes', () => {
    const d = toCategoryData(twoDims, V({ x: 'CreatedMonth', series: 'SourceChannel' }), label, ['FACEBOOK', 'GOOGLE', 'ZALO']);
    expect(d.categories).toEqual(['L:2026-01', 'L:2026-02']);
    expect(d.series.map((s) => [s.key, s.values])).toEqual([['FACEBOOK', [3, 1]], ['GOOGLE', [4, null]], ['ZALO', [null, 2]]]);
    // a filter that removes GOOGLE does not move ZALO before FACEBOOK
    const filtered = { ...twoDims, rows: twoDims.rows.filter((r) => r[1] !== 'GOOGLE') };
    expect(toCategoryData(filtered, V({ x: 'CreatedMonth', series: 'SourceChannel' }), label).series.map((s) => s.key)).toEqual(['FACEBOOK', 'ZALO']);
  });
  it('folds a ninth series into "Khác"', () => {
    const rows = Array.from({ length: 10 }, (_, i) => ['2026-01', `S${i}`, 10 - i]);
    const d = toCategoryData({ ...twoDims, rows }, V({ series: 'SourceChannel', x: 'CreatedMonth' }), label);
    expect(d.series).toHaveLength(8);
    expect(d.series[7]).toEqual({ key: '__other', label: 'Khác', values: [3 + 2 + 1] });
  });
  it('one series per measure without a series dimension; money ⇒ VND', () => {
    const r: StudioResult = { ...twoDims, columns: [{ key: 'DueMonth', label: 'Tháng', type: 'MONTH', kind: 'DIMENSION' },
      { key: 'sum_AmountDue', label: 'Phải thu', type: 'MONEY', kind: 'MEASURE' }, { key: 'sum_AmountPaid', label: 'Đã thu', type: 'MONEY', kind: 'MEASURE' }],
      rows: [['2026-02', 5, 4], ['2026-01', 10, 10]] };
    const d = toCategoryData(r, V(), label);
    expect(d.unit).toBe('VND');
    expect(d.series.map((s) => s.values)).toEqual([[10, 5], [10, 4]]);
    expect(toSlices({ ...r, columns: r.columns.slice(0, 2), rows: [['A', 3]] }, V(), label)).toEqual({ unit: 'VND', items: [{ label: 'L:A', value: 3 }] });
    expect(toTable(r, label).rows[0]).toEqual(['L:2026-02', 5, 4]);
  });
  it('KPI: latest period vs previous, trend; or a single value', () => {
    const r: StudioResult = { ...twoDims, columns: [twoDims.columns[0]!, twoDims.columns[2]!], rows: [['2026-03', 7], ['2026-01', 2], ['2026-02', 5]] };
    expect(toKpi(r, V())).toMatchObject({ value: 7, previous: 5, trend: [2, 5, 7], periodLabel: 'T3/2026', previousLabel: 'T2/2026' });
    expect(toKpi({ ...r, columns: [twoDims.columns[2]!], rows: [[42]] }, V())).toEqual({ value: 42, previous: null, unit: 'NUMBER' });
  });
  it('date presets', () => {
    const today = new Date(2026, 11, 18);
    expect(presetRange('THIS_MONTH', today)).toEqual({ from: '2026-12-01', to: '2026-12-18' });
    expect(presetRange('LAST_3_MONTHS', today)).toEqual({ from: '2026-10-01', to: '2026-12-18' });
    expect(presetRange('LAST_12_MONTHS', today)).toEqual({ from: '2026-01-01', to: '2026-12-18' });
    expect(presetRange('THIS_YEAR', today)).toEqual({ from: '2026-01-01', to: '2026-12-18' });
    expect(presetRange('ALL', today)).toEqual({});
  });
});

describe('grid layout', () => {
  const boxes: Box[] = [{ key: 'a', x: 0, y: 0, w: 6, h: 2 }, { key: 'b', x: 6, y: 0, w: 6, h: 2 }, { key: 'c', x: 0, y: 2, w: 12, h: 3 }];
  const noOverlap = (bs: Box[]) => bs.every((p, i) => bs.every((q, j) => i === j || !overlaps(p, q)));

  it('moving a widget onto another pushes the other down, never overlapping', () => {
    const r = move(boxes, 'c', 0, 0);
    expect(r.find((b) => b.key === 'c')).toMatchObject({ x: 0, y: 0 });
    expect(r.find((b) => b.key === 'a')!.y).toBe(3);
    expect(noOverlap(r)).toBe(true);
  });
  it('compacts gaps upward and clamps to the 12-column grid', () => {
    expect(compact([{ key: 'a', x: 0, y: 5, w: 4, h: 2 }])).toEqual([{ key: 'a', x: 0, y: 0, w: 4, h: 2 }]);
    expect(move(boxes, 'a', 10, 0).find((b) => b.key === 'a')!.x).toBe(6);
    expect(resize(boxes, 'b', 20, 2).find((b) => b.key === 'b')!.w).toBe(6);
    expect(resize(boxes, 'a', 0, 99).find((b) => b.key === 'a')).toMatchObject({ w: 1, h: 12 });
  });
  it('keyboard: arrows move, shift + arrows resize', () => {
    expect(keyStep(boxes, 'a', 'ArrowDown', false)!.find((b) => b.key === 'a')!.y).toBe(1);
    expect(keyStep(boxes, 'c', 'ArrowLeft', true)!.find((b) => b.key === 'c')!.w).toBe(11);
    expect(keyStep(boxes, 'a', 'Enter', false)).toBeNull();
    const r = keyStep(boxes, 'b', 'ArrowDown', true)!;
    expect(noOverlap(r)).toBe(true);
  });
  it('bottom and reading-order flow', () => {
    expect(bottom(boxes)).toBe(5);
    expect(flow([boxes[2]!, boxes[1]!, boxes[0]!]).map((b) => b.key)).toEqual(['a', 'b', 'c']);
  });
});

describe('aging axes and status colours', () => {
  const aging: StudioResult = { dataset: 'RECEIVABLE_AGING', rowCount: 4, truncated: false, limit: 100,
    columns: [{ key: 'AgingBucket', label: 'Tuổi nợ', type: 'TEXT', kind: 'DIMENSION' }, { key: 'sum_Outstanding', label: 'Dư nợ', type: 'MONEY', kind: 'MEASURE' }],
    rows: [['D31_60', 2], ['NOT_DUE', 9], ['D181_PLUS', 1], ['D0_30', 5]] };
  it('orders aging buckets naturally whatever the query order', () => {
    expect(toCategoryData(aging, V(), label).categories).toEqual(['L:NOT_DUE', 'L:D0_30', 'L:D31_60', 'L:D181_PLUS']);
    expect(agingRank('OVERDUE')).toBeNull();
  });
  it('gives sales status series and slices their status colour, other dimensions none', () => {
    const inv: StudioResult = { dataset: 'INVENTORY', rowCount: 2, truncated: false, limit: 100,
      columns: [{ key: 'SalesStatus', label: 'Trạng thái', type: 'TEXT', kind: 'DIMENSION' }, { key: 'count_Id', label: 'Số', type: 'NUMBER', kind: 'MEASURE' }],
      rows: [['CONTRACT_SIGNED', 3], ['AVAILABLE', 5]] };
    const s = toSlices(inv, V({ x: 'SalesStatus' }), label).items;
    expect(s.map((x) => x.color)).toEqual(['var(--status-indigo)', 'var(--status-green)']);
    expect(toSlices(aging, V(), label).items.every((x) => x.color === undefined)).toBe(true);
  });
});
