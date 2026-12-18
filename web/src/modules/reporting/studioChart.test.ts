import { describe, expect, it } from 'vitest';
import { toKpiWithComparison, withResultLabels } from './dashboards/transform';
import { resultLabel, type ResultColumn, type StudioResult } from './studio';
import { chartChoices, defaultChart, keepChart, studioVisual } from './studioChart';

const dim = (key: string, type: ResultColumn['type'] = 'TEXT'): ResultColumn => ({ key, label: key, type, kind: 'DIMENSION' });
const mea = (key: string): ResultColumn => ({ key, label: key, type: 'NUMBER', kind: 'MEASURE' });
const res = (columns: ResultColumn[], rows: StudioResult['rows'] = [], labels?: StudioResult['labels']): StudioResult =>
  ({ dataset: 'LEADS', columns, rows, rowCount: rows.length, truncated: false, limit: 1000, labels });

describe('studio chart types (ADR-084)', () => {
  it('offers only the chart types that fit the result shape', () => {
    expect(chartChoices(res([mea('n')]))).toEqual(['TABLE', 'KPI']);
    expect(chartChoices(res([dim('SourceChannel'), mea('n')]))).toEqual(['TABLE', 'BAR', 'PIE']);
    expect(chartChoices(res([dim('m', 'MONTH'), mea('n')]))).toEqual(['TABLE', 'BAR', 'LINE', 'PIE', 'KPI']);
    expect(chartChoices(res([dim('a'), dim('b'), mea('n')]))).toEqual(['TABLE', 'BAR']);
    expect(chartChoices(res([dim('a'), dim('b'), dim('c'), mea('n')]))).toEqual(['TABLE']);
    expect(chartChoices(res([dim('a')]))).toEqual(['TABLE']);
    expect(chartChoices({ ...res([dim('a'), mea('n')]), pivot: {} as never })).toEqual(['TABLE']);
  });
  it('picks a sensible default and keeps the user choice while it still fits', () => {
    expect(defaultChart(res([mea('n')]))).toBe('KPI');
    expect(defaultChart(res([dim('m', 'MONTH'), mea('n')]))).toBe('LINE');
    expect(defaultChart(res([dim('a'), mea('n')]))).toBe('BAR');
    expect(keepChart('PIE', res([dim('a'), mea('n')]))).toBe('PIE');
    expect(keepChart('PIE', res([dim('a'), dim('b'), mea('n')]))).toBe('BAR');
    expect(keepChart('TABLE', res([dim('a'), dim('b'), dim('c'), mea('n')]))).toBe('TABLE');
  });
  it('maps the result to the dashboard visual config', () => {
    const two = res([dim('a'), dim('b'), mea('n'), mea('s')]);
    expect(studioVisual('BAR', two)).toMatchObject({ x: 'a', series: 'b', measures: ['n'], orientation: 'HORIZONTAL', comparePrevious: false });
    expect(studioVisual('LINE', res([dim('m', 'MONTH'), mea('n'), mea('s')]))).toMatchObject({ x: 'm', series: null, measures: ['n', 's'] });
    expect(studioVisual('PIE', res([dim('a'), mea('n'), mea('s')]))).toMatchObject({ x: 'a', measures: ['n'], donut: true });
    expect(studioVisual('TABLE', two).x).toBeNull();
  });
});

describe('result labels and KPI comparison (ADR-084)', () => {
  const r = res([dim('SourceChannel'), mea('n')], [['FACEBOOK', 2]], { SourceChannel: { FACEBOOK: 'Facebook' } });
  it('prefers the server label of a code and falls back to the base label', () => {
    expect(resultLabel(r, 'SourceChannel', 'FACEBOOK')).toBe('Facebook');
    expect(resultLabel(r, 'SourceChannel', 'ZALO')).toBeUndefined();
    expect(resultLabel(r, 'SourceChannel', null)).toBeUndefined();
    const label = withResultLabels((_c, v) => `base:${String(v)}`, r);
    expect(label(r.columns[0]!, 'FACEBOOK')).toBe('Facebook');
    expect(label(r.columns[0]!, 'ZALO')).toBe('base:ZALO');
  });
  it('uses the previous period of the same length when the server computed it', () => {
    const kpi = res([mea('n')], [[3]]);
    const visual = studioVisual('KPI', kpi);
    const cmp = { status: 'OK' as const, from: '2026-03-11', to: '2026-03-20', previousFrom: '2026-03-01', previousTo: '2026-03-10', current: 3, previous: 2,
      changePercent: 50 };
    expect(toKpiWithComparison(kpi, visual, cmp)).toMatchObject({ value: 3, previous: 2, previousLabel: '01/03/2026–10/03/2026' });
    expect(toKpiWithComparison(kpi, visual, { ...cmp, status: 'NO_DATE_RANGE', previous: null })).toMatchObject({ value: 3, previous: null });
    expect(toKpiWithComparison(kpi, visual, null).previous).toBeNull();
  });
});
