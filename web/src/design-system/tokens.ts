/**
 * Design tokens (08 §2) – the single source: CSS variables are generated from here at start-up (applyTokens) and the contrast test
 * (tokens.test.ts) checks every declared text pair in light and dark against WCAG AA.
 */
export type Mode = 'light' | 'dark';
type Pair = { light: string; dark: string };

export const semantic: Record<string, Pair> = {
  canvas: { light: '#F8FAFC', dark: '#07152A' },
  surface: { light: '#FFFFFF', dark: '#0E2240' },
  'surface-2': { light: '#F1F4F8', dark: '#14294A' },
  line: { light: '#E5EAF1', dark: '#22385C' },
  'line-strong': { light: '#CBD5E1', dark: '#3A4866' },
  ink: { light: '#172033', dark: '#E6EAF2' },
  'ink-muted': { light: '#526079', dark: '#A6B0C3' },
  'ink-subtle': { light: '#64748B', dark: '#8A96AD' },
  primary: { light: '#0B1F3B', dark: '#5EC8E5' },
  'primary-dark': { light: '#081629', dark: '#A5E3F2' },
  'primary-soft': { light: '#E5EAF1', dark: '#0B2A44' },
  /** Links in tables and text: the brand teal, deepened in light mode to clear 4.5:1 on every surface. */
  link: { light: '#0B6B8C', dark: '#5EC8E5' },
  navy: { light: '#0B1F3B', dark: '#06142A' },
  gold: { light: '#D4AF6B', dark: '#D4AF6B' },
  teal: { light: '#5EC8E5', dark: '#5EC8E5' },
  success: { light: '#16A34A', dark: '#4ADE80' },
  'success-soft': { light: '#F0FDF4', dark: '#052E16' },
  'success-fg': { light: '#166534', dark: '#4ADE80' },
  warning: { light: '#D97706', dark: '#FBBF24' },
  'warning-soft': { light: '#FFFBEB', dark: '#451A03' },
  'warning-fg': { light: '#92400E', dark: '#FBBF24' },
  danger: { light: '#DC2626', dark: '#F87171' },
  'danger-soft': { light: '#FEF2F2', dark: '#450A0A' },
  'danger-fg': { light: '#991B1B', dark: '#F87171' },
  info: { light: '#0284C7', dark: '#38BDF8' },
  'info-soft': { light: '#F0F9FF', dark: '#082F49' },
  'info-fg': { light: '#075985', dark: '#38BDF8' },
  ai: { light: '#4F46E5', dark: '#A5B4FC' },
  'ai-soft': { light: '#EEF2FF', dark: '#1E1B4B' },
};

/** Text pairs that must reach 4.5:1 (foreground on background). */
export const textPairs: Array<[fg: string, bg: string]> = [
  ['ink', 'canvas'], ['ink', 'surface'], ['ink', 'surface-2'], ['ink-muted', 'surface'], ['ink-muted', 'canvas'],
  ['success-fg', 'success-soft'], ['warning-fg', 'warning-soft'], ['danger-fg', 'danger-soft'], ['info-fg', 'info-soft'],
  ['primary-dark', 'primary-soft'], ['link', 'surface'], ['link', 'surface-2'], ['link', 'canvas'],
];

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
  return `:root { ${block('light')} color-scheme: light; } .dark { ${block('dark')} color-scheme: dark; }`;
}

export function applyTokens(doc: Document = document) {
  const el = doc.createElement('style');
  el.dataset.tokens = 'landbase';
  el.textContent = tokensCss();
  doc.head.appendChild(el);
}
