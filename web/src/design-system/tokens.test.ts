import { describe, expect, it } from 'vitest';
import { contrast, palette, semantic, textPairs } from './tokens';

describe('design tokens – WCAG AA (08 §2)', () => {
  for (const mode of ['light', 'dark'] as const) {
    it.each(textPairs)(`%s on %s ≥ 4.5:1 (${mode})`, (fg, bg) => {
      expect(contrast(semantic[fg]![mode], semantic[bg]![mode])).toBeGreaterThanOrEqual(4.5);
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
});
