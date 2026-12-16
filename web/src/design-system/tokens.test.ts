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
  }
});
