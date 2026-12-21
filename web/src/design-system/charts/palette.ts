import { palette, semantic, type PaletteToken } from '../tokens';

/**
 * Chart palette (ADR-077, re-stepped brand-led in the 2026-12 UI polish). Eight categorical slots in a fixed, CVD-checked order — ocean blue,
 * gold, teal-green, coral, violet, green, rose, bronze — one step per mode; the dark steps are selected for the dark surface, not flipped.
 * Validated with the dataviz validator (adjacent pairlist; slot 8 ↔ slot 1 also checked for the donut wrap):
 * light on #FFFFFF – lightness band, chroma, adjacent CVD ΔE ≥ 9.7, normal-vision ΔE ≥ 20.8 all pass; one light slot (gold) is below 3:1 ⇒ every
 * chart still ships a table view and selective direct labels; dark on the ADR-108 dark surface #191E26 (re-validated at merge) – all checks pass
 * (CVD ΔE ≥ 8.7, normal-vision ΔE ≥ 19.3, contrast ≥ 3:1). Gridlines are the hairline token, dashed (recessive).
 * Slots are assigned by series order and never cycled: a ninth series folds into "Khác". Text never wears a series colour.
 */
export const SERIES_LIGHT = ['#1f5ea8', '#d4993a', '#13a083', '#e2614e', '#7a58d6', '#4a9a35', '#d75c99', '#9a7b2c'] as const;
export const SERIES_DARK = ['#4a86dd', '#c98f3a', '#1aa088', '#e5675a', '#9479e8', '#4f9f3c', '#d8619f', '#a58838'] as const;
/**
 * Single-series accent: a chart with one series is not categorical, so it wears the brand data colour (deep teal on light, the brand teal token
 * on dark) instead of slot 1. Light #0F6F99 is 5.6:1 on white, dark = token `teal` (8.2:1 on the dark surface).
 */
export const BRAND_LIGHT = '#0f6f99';
export const BRAND_DARK = semantic.teal!.dark;
export const MAX_SERIES = SERIES_LIGHT.length;
/**
 * Neutral categorical scale for parts of a whole that are places, not states (projects, subdivisions, blocks): navy → brand blue → teal → slate,
 * so a project donut next to status charts never borrows a status hue (no red, amber or green that would read as "quá hạn" or "đang mở bán").
 */
export const NEUTRAL_LIGHT = ['#123f6e', '#1f5ea8', '#2f86c4', '#2aa3b8', '#6cc1d6', '#5b6f8c', '#8fa3bf', '#b9c7da'] as const;
export const NEUTRAL_DARK = ['#3c78c8', '#4f95e0', '#5EC8E5', '#2fb0c2', '#93dbee', '#7d8fad', '#a6b4cc', '#53647f'] as const;
/** CSS custom property of neutral slot i (0-based). */
export const neutralVar = (i: number) => `var(--chart-n${(i % NEUTRAL_LIGHT.length) + 1})`;

/** CSS custom property of categorical slot i (0-based). */
export const seriesVar = (i: number) => `var(--chart-${(i % MAX_SERIES) + 1})`;
/** Colour of series i in a chart with `count` series: the brand accent when it is the only one. */
export const markVar = (i: number, count: number) => (count === 1 ? 'var(--chart-brand)' : seriesVar(i));

/**
 * Status colour of a mark (bar segment, slice, line) whose series is a known status code: the same palette token as the inventory grid tile and
 * the status pill (08 §2.2), so "Đang mở bán" is green in every chart and on the Bảng hàng. The mark wears the token's border step (the tile's
 * accent) deepened a little towards its label colour so neighbouring segments read calm rather than neon, light and dark. Categorical slots stay for series that are not statuses (projects, channels…).
 */
export const statusVar = (token: PaletteToken) => `var(--status-${token})`;

const rgb = (hex: string) => {
  const n = parseInt(hex.slice(1), 16);
  return `${(n >> 16) & 255} ${(n >> 8) & 255} ${n & 255}`;
};

/** Series colours plus chart chrome (grid = line, axis = line-strong, de-emphasis = ink-subtle) from the brand tokens, light and dark. */
export function chartCss(): string {
  const block = (series: readonly string[], mode: 'light' | 'dark') =>
    series.map((c, i) => `--chart-${i + 1}: ${c};`).join(' ') +
    ' ' + (mode === 'light' ? NEUTRAL_LIGHT : NEUTRAL_DARK).map((c, i) => `--chart-n${i + 1}: ${c};`).join(' ') + ` --chart-brand: ${mode === 'light' ? BRAND_LIGHT : BRAND_DARK};` +
    ` --chart-grid: rgb(${rgb(semantic.line![mode])}); --chart-axis: rgb(${rgb(semantic['line-strong']![mode])});` +
    ` --chart-surface: rgb(${rgb(semantic.surface![mode])}); --chart-muted: rgb(${rgb(semantic['ink-subtle']![mode])});` +
    Object.entries(palette).map(([k, v]) => ` --status-${k}: color-mix(in oklab, ${v[mode].border} ${mode === 'light' ? 82 : 88}%, ${v[mode].fg});`).join('');
  return `.lb-chart { ${block(SERIES_LIGHT, 'light')} } .dark .lb-chart { ${block(SERIES_DARK, 'dark')} }` +
    ' @media (forced-colors: active) { .lb-chart [data-mark] { forced-color-adjust: auto; stroke: CanvasText; } }';
}

/** Injects the chart variables once per document (idempotent). Tests / back-compat only: production uses the static design-system/tokens.css (ADR-108, CSP). */
export function ensureChartStyles(doc: Document | undefined = typeof document === 'undefined' ? undefined : document) {
  if (!doc || doc.head.querySelector('style[data-charts="landcore"]')) return;
  const el = doc.createElement('style');
  el.dataset.charts = 'landcore';
  el.textContent = chartCss();
  doc.head.appendChild(el);
}
