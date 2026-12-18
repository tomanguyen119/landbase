import type { Visual, WidgetType } from './dashboards/api';
import type { StudioResult } from './studio';

/**
 * Report Studio chart (ADR-084): the result of the query is drawn with the shared chart library (ADR-077). Which chart types fit depends only on
 * the shape of the result – the same rules the dashboard widgets follow on the server (DashboardVisuals): KPI = no dimension or one date / month
 * dimension; BAR = one or two dimensions (the second one colours the bars); LINE = like BAR on a date / month axis; PIE = one dimension. TABLE always.
 */
export type StudioChartType = WidgetType;
export const STUDIO_CHART_TYPES: StudioChartType[] = ['TABLE', 'BAR', 'LINE', 'PIE', 'KPI'];

const isTime = (t: string | undefined) => t === 'DATE' || t === 'MONTH';

export function chartChoices(result: Pick<StudioResult, 'columns' | 'pivot'>): StudioChartType[] {
  if (result.pivot) return ['TABLE'];
  const dims = result.columns.filter((c) => c.kind === 'DIMENSION');
  const measures = result.columns.filter((c) => c.kind === 'MEASURE');
  const out: StudioChartType[] = ['TABLE'];
  if (measures.length === 0) return out;
  if (dims.length >= 1 && dims.length <= 2) out.push('BAR');
  if (dims.length >= 1 && dims.length <= 2 && isTime(dims[0]!.type)) out.push('LINE');
  if (dims.length === 1) out.push('PIE');
  if (dims.length === 0 || (dims.length === 1 && isTime(dims[0]!.type))) out.push('KPI');
  return out;
}

/** The first fitting chart: a single number ⇒ KPI; a time axis ⇒ LINE; one or two dimensions ⇒ BAR; else the table. */
export function defaultChart(result: Pick<StudioResult, 'columns' | 'pivot'>): StudioChartType {
  const c = chartChoices(result);
  const dims = result.columns.filter((x) => x.kind === 'DIMENSION').length;
  if (dims === 0 && c.includes('KPI')) return 'KPI';
  if (c.includes('LINE')) return 'LINE';
  if (c.includes('BAR')) return 'BAR';
  return 'TABLE';
}

/** Keeps the chosen type while it still fits the new result, else falls back to the default. */
export function keepChart(current: StudioChartType | null, result: Pick<StudioResult, 'columns' | 'pivot'>): StudioChartType {
  return current && chartChoices(result).includes(current) ? current : defaultChart(result);
}

/** Visual config for the dashboard renderer: axis = first dimension, colour = second; with a colour dimension only the first measure. */
export function studioVisual(type: StudioChartType, result: Pick<StudioResult, 'columns'>): Visual {
  const dims = result.columns.filter((c) => c.kind === 'DIMENSION');
  const measures = result.columns.filter((c) => c.kind === 'MEASURE').map((c) => c.key);
  const series = (type === 'BAR' || type === 'LINE') && dims.length === 2 ? dims[1]!.key : null;
  const one = type === 'PIE' || type === 'KPI' || series !== null;
  return {
    x: type === 'TABLE' ? null : dims[0]?.key ?? null, series, measures: one ? measures.slice(0, 1) : measures,
    orientation: type === 'BAR' && !isTime(dims[0]?.type) ? 'HORIZONTAL' : 'VERTICAL', stacked: false, area: false, donut: type === 'PIE',
    goodWhen: 'UP', dateColumn: null, comparePrevious: false,
  };
}
