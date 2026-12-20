import { semantic } from '../tokens';

/**
 * Chart palette (ADR-077). Eight categorical slots in a fixed, CVD-checked order (blue, orange, aqua, yellow, magenta, green, violet, red),
 * one step per mode – the dark steps are selected for the dark surface, not flipped. Validated with the dataviz validator:
 * light on #FFFFFF – adjacent CVD ΔE ≥ 11.8, normal-vision ΔE ≥ 20.5, four light slots below 3:1 ⇒ every chart ships a table view and
 * selective direct labels; dark on #0E2240 – all checks pass (CVD ΔE ≥ 10.1, contrast ≥ 3:1); re-validated on the ADR-108 dark surface #191E26
 * (wave 2): all checks pass (CVD ΔE ≥ 10.1, normal-vision ΔE ≥ 21.1, contrast ≥ 3:1). Gridlines are the hairline token at 70 % (recessive).
 * Slots are assigned by series order and never cycled: a ninth series folds into "Khác". Text never wears a series colour.
 */
export const SERIES_LIGHT = ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2', '#ec4647'] as const;
export const SERIES_DARK = ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef', '#eb6263'] as const;
export const MAX_SERIES = SERIES_LIGHT.length;

/** CSS custom property of categorical slot i (0-based). */
export const seriesVar = (i: number) => `var(--chart-${(i % MAX_SERIES) + 1})`;

const rgb = (hex: string) => {
  const n = parseInt(hex.slice(1), 16);
  return `${(n >> 16) & 255} ${(n >> 8) & 255} ${n & 255}`;
};

/** Series colours plus chart chrome (grid = line, axis = line-strong, de-emphasis = ink-subtle) from the brand tokens, light and dark. */
export function chartCss(): string {
  const block = (series: readonly string[], mode: 'light' | 'dark') =>
    series.map((c, i) => `--chart-${i + 1}: ${c};`).join(' ') +
    ` --chart-grid: rgb(${rgb(semantic.line![mode])} / 0.7); --chart-axis: rgb(${rgb(semantic['line-strong']![mode])});` +
    ` --chart-surface: rgb(${rgb(semantic.surface![mode])}); --chart-muted: rgb(${rgb(semantic['ink-subtle']![mode])});`;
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
