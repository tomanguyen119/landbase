import type { CategoryData, ChartSeries, Slice, TableColumn, Unit } from '../../../design-system/charts';
import { formatCategory, MAX_SERIES, neutralVar, statusVar } from '../../../design-system/charts';
import { statusTokenFor } from '../../../domain-ui/propertyStatus';
import type { ResultColumn, StudioResult } from '../studio';
import type { Comparison, Visual } from './api';

/** Turns a raw cell into a display label (project names, Vietnamese labels of status codes…). */
export type LabelFn = (column: ResultColumn, value: unknown) => string;

export const unitOf = (c: ResultColumn | undefined): Unit => (c?.type === 'MONEY' ? 'VND' : 'NUMBER');
const isTime = (c: ResultColumn | undefined) => c?.type === 'DATE' || c?.type === 'MONTH';
const num = (v: unknown) => (v === null || v === undefined ? null : Number(v));
const raw = (v: unknown) => (v === null || v === undefined ? '' : String(v));
/** Natural order of aging bucket codes (Chưa đến hạn, 0–30, 31–60 … Trên 180, Chưa có hạn); null for anything else. */
export function agingRank(code: string): number | null {
  if (code === 'NOT_DUE') return -1;
  if (code === 'NO_DUE_DATE') return Number.MAX_SAFE_INTEGER;
  const m = /^D(\d+)_(?:\d+|PLUS)$/.exec(code);
  return m ? Number(m[1]) : null;
}
/** Status colour of a value of a status column (same token as the inventory tile), undefined otherwise – the chart then uses its slot. */
const statusColor = (dataset: string, c: ResultColumn | undefined, v: unknown) => {
  const token = c && v !== null && v !== undefined ? statusTokenFor(dataset, c.key, String(v)) : null;
  return token ? statusVar(token) : undefined;
};

/**
 * Series name of a summed measure without the "Tổng – " the server puts in front ("Tổng – Số phải thu" → "Số phải thu"): on a chart every bar is
 * already a total. Other aggregations (min, max, average, count) keep their prefix because it changes the meaning.
 */
export const measureLabel = (c: ResultColumn) => (c.key.startsWith('sum_') && c.label.includes(' – ') ? c.label.slice(c.label.indexOf(' – ') + 3) : c.label);

function measureCols(result: StudioResult, visual: Visual): number[] {
  const all = result.columns.map((c, i) => (c.kind === 'MEASURE' ? i : -1)).filter((i) => i >= 0);
  const chosen = visual.measures.map((k) => result.columns.findIndex((c) => c.key === k)).filter((i) => i >= 0);
  return chosen.length > 0 ? chosen : all;
}
const dimIndex = (result: StudioResult, key: string | null) =>
  key ? result.columns.findIndex((c) => c.key === key) : result.columns.findIndex((c) => c.kind === 'DIMENSION');

/**
 * Category data for bar / line charts. With a series dimension: one series per value of it (in a stable order – the column's code order when known,
 * else alphabetical – so a filter never repaints the survivors); past eight, the smallest fold into "Khác". Without: one series per measure.
 * Time axes are sorted chronologically; other axes keep the query's order (its sort).
 */
export function toCategoryData(result: StudioResult, visual: Visual, label: LabelFn, seriesOrder?: string[] | null): CategoryData {
  const xi = dimIndex(result, visual.x);
  const ms = measureCols(result, visual);
  const xc = result.columns[xi];
  const unit = unitOf(result.columns[ms[0]!]);
  const keys: string[] = [];
  const xLabel = new Map<string, string>();
  for (const r of result.rows) {
    const k = raw(r[xi]);
    if (!xLabel.has(k)) { keys.push(k); xLabel.set(k, xc ? label(xc, r[xi]) : k); }
  }
  if (isTime(xc)) keys.sort();
  else if (keys.length > 1 && keys.every((k) => agingRank(k) !== null)) keys.sort((a, b) => agingRank(a)! - agingRank(b)!);
  const pos = new Map(keys.map((k, i) => [k, i]));
  const categories = keys.map((k) => xLabel.get(k)!);

  if (visual.series) {
    const si = result.columns.findIndex((c) => c.key === visual.series);
    const sc = result.columns[si]!;
    const mi = ms[0]!;
    const by = new Map<string, { label: string; values: (number | null)[] }>();
    for (const r of result.rows) {
      const k = raw(r[si]);
      if (!by.has(k)) by.set(k, { label: label(sc, r[si]), values: keys.map(() => null) });
      const v = num(r[mi]);
      const s = by.get(k)!, i = pos.get(raw(r[xi]))!;
      s.values[i] = v === null ? s.values[i]! : (s.values[i] ?? 0) + v;
    }
    const order = (k: string) => { const i = seriesOrder?.indexOf(k) ?? -1; return i < 0 ? Number.MAX_SAFE_INTEGER : i; };
    let series: ChartSeries[] = [...by.entries()].sort(([a], [b]) => order(a) - order(b) || a.localeCompare(b))
      .map(([key, s]) => ({ key, label: s.label, values: s.values, color: statusColor(result.dataset, sc, key) }));
    if (series.length > MAX_SERIES) {
      const total = (s: ChartSeries) => s.values.reduce<number>((a, v) => a + Math.abs(v ?? 0), 0);
      const keep = new Set([...series].sort((a, b) => total(b) - total(a)).slice(0, MAX_SERIES - 1).map((s) => s.key));
      const rest = series.filter((s) => !keep.has(s.key));
      series = [...series.filter((s) => keep.has(s.key)), { key: '__other', label: 'Khác',
        values: keys.map((_, i) => rest.reduce<number | null>((a, s) => (s.values[i] === null ? a : (a ?? 0) + s.values[i]!), null)) }];
    }
    return { categories, series, unit };
  }
  const series = ms.map((mi) => {
    const values: (number | null)[] = keys.map(() => null);
    for (const r of result.rows) values[pos.get(raw(r[xi]))!] = num(r[mi]);
    return { key: result.columns[mi]!.key, label: measureLabel(result.columns[mi]!), values };
  });
  return { categories, series, unit };
}

export function toSlices(result: StudioResult, visual: Visual, label: LabelFn): { items: Slice[]; unit: Unit } {
  const xi = dimIndex(result, visual.x);
  const mi = measureCols(result, visual)[0]!;
  // a whole split by place (project, subdivision, block…) takes the neutral blue–teal scale, so it never reads as a status
  const place = /(Project|Subdivision|Block|Zone|Building)(Id|Code|Name)?$/.test(result.columns[xi]?.key ?? '');
  return { unit: unitOf(result.columns[mi]),
    items: result.rows.map((r, i) => ({ label: label(result.columns[xi]!, r[xi]), value: num(r[mi]) ?? 0,
      color: statusColor(result.dataset, result.columns[xi], r[xi]) ?? (place ? neutralVar(i) : undefined) })) };
}

export type Kpi = { value: number | null; previous: number | null; trend?: (number | null)[]; unit: Unit; periodLabel?: string; previousLabel?: string };

const ddmm = (iso: string) => { const [y, m, d] = iso.split('-'); return `${d}/${m}/${y}`; };

/**
 * KPI with the server's previous-period comparison (ADR-084) when it was computed (status OK): the value of the range vs the same query on the
 * range of the same length just before. Otherwise the KPI as {@link toKpi} reads it from the rows.
 */
export function toKpiWithComparison(result: StudioResult, visual: Visual, comparison: Comparison | null | undefined): Kpi {
  const k = toKpi(result, visual);
  if (!comparison || comparison.status !== 'OK') return k;
  return { ...k, previous: comparison.previous,
    previousLabel: comparison.previousFrom && comparison.previousTo ? `${ddmm(comparison.previousFrom)}–${ddmm(comparison.previousTo)}` : undefined };
}

/** Wraps a label function so that the server's labels for the result (catalogue items, SELECT options, user names) win (ADR-084). */
export function withResultLabels(label: LabelFn, result: Pick<StudioResult, 'labels'>): LabelFn {
  if (!result.labels) return label;
  return (c, v) => (v !== null && v !== undefined ? result.labels?.[c.key]?.[String(v)] : undefined) ?? label(c, v);
}

/** KPI: without a dimension the single value; with a time dimension the latest period vs the one before, and up to 12 periods of trend. */
export function toKpi(result: StudioResult, visual: Visual): Kpi {
  const mi = measureCols(result, visual)[0]!;
  const unit = unitOf(result.columns[mi]);
  const ti = result.columns.findIndex((c) => c.kind === 'DIMENSION');
  if (ti < 0) return { value: num(result.rows[0]?.[mi]), previous: null, unit };
  const rows = [...result.rows].filter((r) => r[ti] !== null).sort((a, b) => raw(a[ti]).localeCompare(raw(b[ti])));
  const last = rows[rows.length - 1], prev = rows[rows.length - 2];
  return { value: last ? num(last[mi]) : null, previous: prev ? num(prev[mi]) : null, unit,
    trend: rows.slice(-12).map((r) => num(r[mi])),
    periodLabel: last ? formatCategory(raw(last[ti])) : undefined, previousLabel: prev ? formatCategory(raw(prev[ti])) : undefined };
}

/** Table columns for the table widget and for every chart's table view. */
export function toTable(result: StudioResult, label: LabelFn): { columns: TableColumn[]; rows: unknown[][] } {
  return {
    columns: result.columns.map((c) => ({ key: c.key, label: c.label, numeric: c.kind === 'MEASURE', unit: unitOf(c) })),
    rows: result.rows.map((r) => r.map((v, i) => (result.columns[i]!.kind === 'DIMENSION' && v !== null ? label(result.columns[i]!, v) : v))),
  };
}

/** Date-range presets of the filter bar, computed from "today" (local date). */
export type DatePreset = 'ALL' | 'THIS_MONTH' | 'LAST_3_MONTHS' | 'LAST_6_MONTHS' | 'LAST_12_MONTHS' | 'THIS_YEAR' | 'CUSTOM';
export const DATE_PRESETS: DatePreset[] = ['ALL', 'THIS_MONTH', 'LAST_3_MONTHS', 'LAST_6_MONTHS', 'LAST_12_MONTHS', 'THIS_YEAR', 'CUSTOM'];
const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
export function presetRange(p: DatePreset, today = new Date()): { from?: string; to?: string } {
  const y = today.getFullYear(), m = today.getMonth();
  const monthsBack = (n: number) => ({ from: iso(new Date(y, m - (n - 1), 1)), to: iso(today) });
  switch (p) {
    case 'THIS_MONTH': return monthsBack(1);
    case 'LAST_3_MONTHS': return monthsBack(3);
    case 'LAST_6_MONTHS': return monthsBack(6);
    case 'LAST_12_MONTHS': return monthsBack(12);
    case 'THIS_YEAR': return { from: `${y}-01-01`, to: iso(today) };
    default: return {};
  }
}
