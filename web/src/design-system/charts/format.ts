/**
 * Vietnamese number formatting for charts (ADR-077): "." thousands, "," decimals; large amounts as "tỷ" / "triệu" (compact) on axes, KPI cards and
 * direct labels; full values (formatVnd / formatNumber) in tooltips and tables.
 */
export type Unit = 'VND' | 'NUMBER';

const fmt = (v: number, digits: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: digits }).format(v);

/** 12.500.000.000 → "12,5 tỷ"; 350.000.000 → "350 triệu"; counts under a million stay whole ("12.480"). VND adds " ₫" when withCurrency. */
export function formatCompact(v: number | null | undefined, unit: Unit = 'NUMBER', withCurrency = false): string {
  if (v === null || v === undefined || !Number.isFinite(v)) return '—';
  const a = Math.abs(v);
  const tail = unit === 'VND' && withCurrency ? '\u00a0₫' : '';
  if (a >= 1e9) return `${fmt(v / 1e9, a >= 1e11 ? 0 : a >= 1e10 ? 1 : 2)}\u00a0tỷ${tail}`;
  if (a >= 1e6) return `${fmt(v / 1e6, a >= 1e8 ? 0 : 1)}\u00a0triệu${tail}`;
  if (unit === 'VND' && a >= 1e4) return `${fmt(v / 1e3, 0)}\u00a0nghìn${tail}`;
  return `${fmt(v, Number.isInteger(v) ? 0 : 2)}${tail}`;
}

/** Full value: VND as integer with "₫", numbers with up to 2 decimals. */
export function formatFull(v: number | null | undefined, unit: Unit = 'NUMBER'): string {
  if (v === null || v === undefined || !Number.isFinite(v)) return '—';
  return unit === 'VND' ? `${fmt(Math.round(v), 0)}\u00a0₫` : fmt(v, 2);
}

/** Signed percentage change of current vs previous ("+12,5 %"); null when there is no base. */
export function deltaPct(current: number | null, previous: number | null): number | null {
  if (current === null || previous === null || previous === 0) return null;
  return ((current - previous) / Math.abs(previous)) * 100;
}
export const formatPct = (p: number) => `${p > 0 ? '+' : p < 0 ? '−' : ''}${fmt(Math.abs(p), Math.abs(p) >= 10 ? 0 : 1)} %`;

/** Clean axis ticks (1, 2, 2.5, 5 × 10^n), always including 0 in the domain. */
export function niceTicks(min: number, max: number, count = 5): number[] {
  let lo = Math.min(0, min), hi = Math.max(0, max);
  if (lo === hi) hi = lo + 1;
  const raw = (hi - lo) / Math.max(1, count);
  const mag = 10 ** Math.floor(Math.log10(raw));
  const step = ([1, 2, 2.5, 5, 10].find((m) => m * mag >= raw) ?? 10) * mag;
  lo = Math.floor(lo / step) * step;
  hi = Math.ceil(hi / step) * step;
  const ticks: number[] = [];
  for (let v = lo; v <= hi + step / 2; v += step) ticks.push(Math.abs(v) < step / 1e6 ? 0 : Number(v.toPrecision(12)));
  return ticks;
}

/** Month / date category labels: "2026-03" → "T3/2026", "2026-03-05" → "05/03/2026"; anything else unchanged. */
export function formatCategory(v: string): string {
  const m = /^(\d{4})-(\d{2})$/.exec(v);
  if (m) return `T${Number(m[2])}/${m[1]}`;
  const d = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v);
  return d ? `${d[3]}/${d[2]}/${d[1]}` : v;
}
