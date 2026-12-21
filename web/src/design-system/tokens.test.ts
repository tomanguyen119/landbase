import { describe, expect, it } from 'vitest';
import { contrast, palette, semantic, shadows, textPairs, tokensCss, uiPairs } from './tokens';

/** Keys used by 200+ screens through Tailwind: they may be re-valued but never removed or renamed (ADR-108). */
const LEGACY_KEYS = ['canvas', 'surface', 'surface-2', 'line', 'line-strong', 'ink', 'ink-muted', 'ink-subtle', 'primary', 'primary-dark',
  'primary-soft', 'navy', 'gold', 'teal', 'success', 'success-soft', 'success-fg', 'warning', 'warning-soft', 'warning-fg', 'danger', 'danger-soft',
  'danger-fg', 'info', 'info-soft', 'info-fg', 'ai', 'ai-soft'];

describe('design tokens – WCAG AA (08 §2, ADR-108)', () => {
  for (const mode of ['light', 'dark'] as const) {
    it.each(textPairs)(`%s on %s ≥ 4.5:1 (${mode})`, (fg, bg) => {
      expect(contrast(semantic[fg]![mode], semantic[bg]![mode])).toBeGreaterThanOrEqual(4.5);
    });
    it.each(uiPairs)(`UI %s on %s ≥ 3:1 (${mode})`, (fg, bg) => {
      expect(contrast(semantic[fg]![mode], semantic[bg]![mode])).toBeGreaterThanOrEqual(3);
    });
    it.each(Object.keys(palette))(`status palette %s: label/icon colour ≥ 4.5:1 on its background (${mode})`, (token) => {
      const s = palette[token as keyof typeof palette][mode];
      expect(contrast(s.fg, s.bg)).toBeGreaterThanOrEqual(4.5);
    });
    it.each(Object.keys(palette))(`inventory cell %s: label ≥ 4.5:1 on the border wash under it (${mode})`, (token) => {
      const s = palette[token as keyof typeof palette][mode];
      const ch = (h: string, i: number) => parseInt(h.slice(1 + 2 * i, 3 + 2 * i), 16);
      // InventoryGrid cellStyle: 15 % wash over the swatch background (light); 12 % wash over the card surface (dark).
      const a = (mode === 'light' ? 0x26 : 0x1f) / 255;
      const under = mode === 'light' ? s.bg : semantic.surface!.dark;
      const mixed = '#' + [0, 1, 2].map((i) => Math.round(ch(s.border, i) * a + ch(under, i) * (1 - a)).toString(16).padStart(2, '0')).join('');
      expect(contrast(s.fg, mixed)).toBeGreaterThanOrEqual(4.5);
    });
  }
  it('keeps every legacy key', () => {
    for (const k of LEGACY_KEYS) expect(semantic[k], k).toBeDefined();
  });
  it('uses the LandCore palette values where they pass AA', () => {
    expect(semantic.canvas).toEqual({ light: '#F5F6F8', dark: '#101318' });
    expect(semantic.surface).toEqual({ light: '#FFFFFF', dark: '#191E26' });
    expect(semantic['surface-elevated']!.dark).toBe('#232A35');
    expect(semantic.primary!.light).toBe('#2563EB');
    expect(semantic['primary-dark']!.light).toBe('#1D4ED8');
    expect(semantic.ink).toEqual({ light: '#17191C', dark: '#F5F7FA' });
    expect(semantic.line).toEqual({ light: '#E5E7EB', dark: '#343D49' });
    expect(semantic['map-accent']!.light).toBe('#0EA5A4');
  });
  it('every token is a 6-digit hex in both modes and the CSS declares variables, shadows and motion', () => {
    for (const [k, v] of Object.entries(semantic)) {
      expect(v.light, k).toMatch(/^#[0-9A-F]{6}$/i);
      expect(v.dark, k).toMatch(/^#[0-9A-F]{6}$/i);
    }
    const css = tokensCss();
    expect(css).toContain('--surface-elevated: 255 255 255;');
    for (const k of Object.keys(shadows)) expect(css).toContain(`--shadow-${k}:`);
    expect(css).toContain('--duration-base: 200ms;');
  });
});
