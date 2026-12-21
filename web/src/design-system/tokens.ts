/**
 * Design tokens (08 §2) – the single source: CSS variables are generated from here at start-up (applyTokens) and the contrast test
 * (tokens.test.ts) checks every declared text pair in light and dark against WCAG AA.
 */
export type Mode = 'light' | 'dark';
type Pair = { light: string; dark: string };

/**
 * LandCore palette (ADR-108). Values from the product owner's palette; where a value failed WCAG AA for text in a pair the app uses, the hue was
 * kept and only the lightness moved (see docs/design/ui-transformation/10-DESIGN-SYSTEM.md §2 "Deviations"). Never remove or rename a key:
 * 200+ screens use them through Tailwind (bg-surface, text-ink-muted, …). New keys are additive.
 */
export const semantic: Record<string, Pair> = {
  // Surfaces – canvas is the app background, surface the card, surface-2 hover / zebra / inset, surface-elevated popovers and floating panels.
  canvas: { light: '#F5F6F8', dark: '#101318' },
  surface: { light: '#FFFFFF', dark: '#191E26' },
  'surface-2': { light: '#EEF0F3', dark: '#1F252E' },
  'surface-elevated': { light: '#FFFFFF', dark: '#232A35' },
  line: { light: '#E5E7EB', dark: '#343D49' },
  'line-strong': { light: '#C9CED6', dark: '#4A5462' },
  // Text
  ink: { light: '#17191C', dark: '#F5F7FA' },
  'ink-muted': { light: '#666C76', dark: '#9AA4B2' },
  'ink-subtle': { light: '#717782', dark: '#8792A1' },
  // Brand – primary is also used as text (links, active values), so it passes AA on surface and canvas in both modes.
  primary: { light: '#2563EB', dark: '#6B9BFA' },
  'primary-dark': { light: '#1D4ED8', dark: '#9BBCFF' },
  'primary-soft': { light: '#EAF0FE', dark: '#1B2A45' },
  'on-primary': { light: '#FFFFFF', dark: '#0B0F15' },
  /** Links in tables and text (ui-polish 2026-12, additive): the primary blue, so it passes AA on every surface like primary does. */
  link: { light: '#2563EB', dark: '#6B9BFA' },
  focus: { light: '#2563EB', dark: '#7AA7FF' },
  // navy = deep brand ink for brand surfaces (legacy headers, portal bars); gold de-emphasised (accent marks only); teal = map accent.
  navy: { light: '#121A2B', dark: '#0B0F15' },
  'on-navy': { light: '#FFFFFF', dark: '#F5F7FA' },
  gold: { light: '#C9A35F', dark: '#D4AF6B' },
  teal: { light: '#0EA5A4', dark: '#2DC4C2' },
  'map-accent': { light: '#0EA5A4', dark: '#2DC4C2' },
  'map-accent-soft': { light: '#E3F5F5', dark: '#0E2E2F' },
  'map-accent-fg': { light: '#0A6E6D', dark: '#5EE0DD' },
  // Status – the base colour is used as text across the app (text-success / -warning / -danger), so it passes AA on surface and canvas.
  success: { light: '#117D52', dark: '#34C88A' },
  'success-soft': { light: '#E8F6EF', dark: '#0F2A1F' },
  'success-fg': { light: '#0F6E47', dark: '#4ADE9A' },
  warning: { light: '#986111', dark: '#F0B35A' },
  'warning-soft': { light: '#FDF4E4', dark: '#33250E' },
  'warning-fg': { light: '#8A560D', dark: '#F5C470' },
  danger: { light: '#D22828', dark: '#F07070' },
  'danger-soft': { light: '#FDEDED', dark: '#3A1618' },
  'danger-fg': { light: '#B02E2E', dark: '#FF8F8F' },
  'on-danger': { light: '#FFFFFF', dark: '#0B0F15' },
  info: { light: '#0273AE', dark: '#4FB3F0' },
  'info-soft': { light: '#EAF4FB', dark: '#0D2638' },
  'info-fg': { light: '#0B6FA8', dark: '#6CC3F5' },
  ai: { light: '#4F46E5', dark: '#A5B4FC' },
  'ai-soft': { light: '#EFEEFD', dark: '#221F4D' },
  /**
   * "Đã ký" – a signed contract / won deal (ui-polish 2026-12): the indigo of the "Đã ký hợp đồng" unit status (palette.indigo), so one state
   * wears one colour on badges, pills and Bảng hàng tiles alike – never the green of "paid" or the red of "overdue".
   */
  signed: { light: '#4F46E5', dark: '#818CF8' },
  'signed-soft': { light: '#EEF2FF', dark: '#1E1B4B' },
  'signed-fg': { light: '#3730A3', dark: '#A5B4FC' },
  // Scrim behind modal dialogs / drawers (used with an alpha: bg-overlay/40).
  overlay: { light: '#0B0F15', dark: '#000000' },
};

/** The owner's original swatches, for the record (ADR-108): the tokens above deviate only where AA required it. */
export const brandReference = {
  light: { background: '#F5F6F8', surface: '#FFFFFF', primary: '#2563EB', primaryDark: '#1D4ED8', text: '#17191C', textSecondary: '#747B86',
    border: '#E5E7EB', success: '#16A36A', warning: '#E9A23B', danger: '#DC4545', mapAccent: '#0EA5A4' },
  dark: { background: '#101318', surface: '#191E26', elevated: '#232A35', text: '#F5F7FA', textSecondary: '#9AA4B2', border: '#343D49' },
} as const;

/** Text pairs that must reach 4.5:1 (foreground on background). */
export const textPairs: Array<[fg: string, bg: string]> = [
  ['ink', 'canvas'], ['ink', 'surface'], ['ink', 'surface-2'], ['ink', 'surface-elevated'],
  ['ink-muted', 'surface'], ['ink-muted', 'canvas'], ['ink-muted', 'surface-2'], ['ink-muted', 'surface-elevated'],
  ['ink-subtle', 'surface'],
  ['primary', 'surface'], ['primary', 'canvas'], ['primary', 'surface-elevated'],
  ['on-primary', 'primary'], ['on-primary', 'primary-dark'], ['on-navy', 'navy'], ['on-danger', 'danger'],
  ['success', 'surface'], ['success', 'canvas'], ['warning', 'surface'], ['warning', 'canvas'], ['danger', 'surface'], ['danger', 'canvas'],
  ['info', 'surface'], ['info', 'canvas'], ['ai', 'surface'],
  // The base status colour is also written on its own soft tint and on hover rows (badges, alerts, table cells) – 257 places in the app.
  ['success', 'success-soft'], ['warning', 'warning-soft'], ['danger', 'danger-soft'], ['info', 'info-soft'],
  ['success', 'surface-2'], ['warning', 'surface-2'], ['danger', 'surface-2'], ['info', 'surface-2'],
  ['success', 'surface-elevated'], ['warning', 'surface-elevated'], ['danger', 'surface-elevated'],
  ['success-fg', 'success-soft'], ['warning-fg', 'warning-soft'], ['danger-fg', 'danger-soft'], ['info-fg', 'info-soft'],
  ['primary-dark', 'primary-soft'], ['map-accent-fg', 'map-accent-soft'], ['ai', 'ai-soft'],
  ['link', 'surface'], ['link', 'surface-2'], ['link', 'canvas'],
  ['signed-fg', 'signed-soft'], ['signed-fg', 'surface'], ['signed', 'surface'],
];

/** Non-text pairs that must reach 3:1 (WCAG 1.4.11): focus ring and map accent strokes against the surfaces they sit on. */
export const uiPairs: Array<[fg: string, bg: string]> = [
  ['focus', 'surface'], ['focus', 'canvas'], ['map-accent', 'surface'], ['primary', 'surface-2'],
];

/** Soft shadows (ADR-108): one value per mode – dark mode leans on a hairline highlight instead of a darker shadow that would vanish. */
export const shadows: Record<'card' | 'popover' | 'overlay', Pair> = {
  card: { light: '0 1px 2px rgb(16 24 40 / 0.04), 0 1px 3px rgb(16 24 40 / 0.06)',
    dark: '0 1px 2px rgb(0 0 0 / 0.30), inset 0 1px 0 rgb(255 255 255 / 0.03)' },
  popover: { light: '0 4px 12px -2px rgb(16 24 40 / 0.08), 0 2px 4px -2px rgb(16 24 40 / 0.06)',
    dark: '0 8px 24px -4px rgb(0 0 0 / 0.55), 0 0 0 1px rgb(255 255 255 / 0.04)' },
  overlay: { light: '0 24px 48px -12px rgb(16 24 40 / 0.18), 0 8px 16px -8px rgb(16 24 40 / 0.10)',
    dark: '0 24px 56px -12px rgb(0 0 0 / 0.70), 0 0 0 1px rgb(255 255 255 / 0.05)' },
};

/** Motion tokens (ADR-108): honoured through CSS (index.css switches them off under prefers-reduced-motion). */
export const motion = {
  duration: { fast: '120ms', base: '200ms', slow: '320ms' },
  easing: { standard: 'cubic-bezier(0.2, 0, 0, 1)', emphasized: 'cubic-bezier(0.3, 0, 0, 1)', exit: 'cubic-bezier(0.4, 0, 1, 1)' },
} as const;

/** Palette for property status colour tokens (08 §2.2): fg/bg/border, light and dark. Tenants pick a token, never a free hex value. */
export type PaletteToken = 'slate' | 'zinc' | 'stone' | 'sky' | 'blue' | 'indigo' | 'teal' | 'green' | 'amber' | 'orange' | 'red' | 'rose' | 'purple';
export type Swatch = { fg: string; bg: string; border: string };
export const palette: Record<PaletteToken, Record<Mode, Swatch>> = {
  slate: { light: { fg: '#475569', bg: '#F1F5F9', border: '#94A3B8' }, dark: { fg: '#CBD5E1', bg: '#1E293B', border: '#64748B' } },
  zinc: { light: { fg: '#3F3F46', bg: '#E4E4E7', border: '#52525B' }, dark: { fg: '#D4D4D8', bg: '#27272A', border: '#71717A' } },
  stone: { light: { fg: '#57534E', bg: '#F5F5F4', border: '#A8A29E' }, dark: { fg: '#D6D3D1', bg: '#292524', border: '#78716C' } },
  sky: { light: { fg: '#075985', bg: '#F0F9FF', border: '#38BDF8' }, dark: { fg: '#7DD3FC', bg: '#082F49', border: '#0EA5E9' } },
  blue: { light: { fg: '#1E40AF', bg: '#EFF6FF', border: '#3B82F6' }, dark: { fg: '#93C5FD', bg: '#172554', border: '#3B82F6' } },
  indigo: { light: { fg: '#3730A3', bg: '#EEF2FF', border: '#6366F1' }, dark: { fg: '#A5B4FC', bg: '#1E1B4B', border: '#6366F1' } },
  teal: { light: { fg: '#115E59', bg: '#F0FDFA', border: '#14B8A6' }, dark: { fg: '#5EEAD4', bg: '#042F2E', border: '#14B8A6' } },
  green: { light: { fg: '#166534', bg: '#F0FDF4', border: '#22C55E' }, dark: { fg: '#86EFAC', bg: '#052E16', border: '#22C55E' } },
  amber: { light: { fg: '#92400E', bg: '#FFFBEB', border: '#F59E0B' }, dark: { fg: '#FCD34D', bg: '#3B2604', border: '#F59E0B' } },
  orange: { light: { fg: '#9A3412', bg: '#FFF7ED', border: '#F97316' }, dark: { fg: '#FDBA74', bg: '#431407', border: '#F97316' } },
  red: { light: { fg: '#991B1B', bg: '#FEF2F2', border: '#EF4444' }, dark: { fg: '#FCA5A5', bg: '#450A0A', border: '#EF4444' } },
  rose: { light: { fg: '#9F1239', bg: '#FFF1F2', border: '#F43F5E' }, dark: { fg: '#FDA4AF', bg: '#4C0519', border: '#F43F5E' } },
  purple: { light: { fg: '#6B21A8', bg: '#FAF5FF', border: '#A855F7' }, dark: { fg: '#D8B4FE', bg: '#2E1065', border: '#A855F7' } },
};

const hexToRgb = (hex: string) => {
  const n = parseInt(hex.slice(1), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255] as const;
};

export function contrast(a: string, b: string): number {
  const lum = (hex: string) => {
    const [r, g, bl] = hexToRgb(hex).map((c) => {
      const s = c / 255;
      return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
    }) as [number, number, number];
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p) as [number, number];
  return (x + 0.05) / (y + 0.05);
}

export function tokensCss(): string {
  const block = (mode: Mode) =>
    Object.entries(semantic).map(([k, v]) => `--${k}: ${hexToRgb(v[mode]).join(' ')};`).join(' ');
  const shadow = (mode: Mode) => Object.entries(shadows).map(([k, v]) => `--shadow-${k}: ${v[mode]};`).join(' ');
  const m = [...Object.entries(motion.duration).map(([k, v]) => `--duration-${k}: ${v};`), ...Object.entries(motion.easing).map(([k, v]) => `--ease-${k}: ${v};`)].join(' ');
  return `:root, .light { ${block('light')} ${shadow('light')} ${m} color-scheme: light; } .dark { ${block('dark')} ${shadow('dark')} color-scheme: dark; }`;
}

/**
 * Runtime injection – kept for tests and back-compat only. Production uses the static stylesheet design-system/tokens.css (generated from
 * tokensCss() + chartCss(), checked by tokensCss.test.ts) because the site CSP (style-src 'self') blocks injected <style> elements.
 */
export function applyTokens(doc: Document = document) {
  const el = doc.createElement('style');
  el.dataset.tokens = 'landbase';
  el.textContent = tokensCss();
  doc.head.appendChild(el);
}
