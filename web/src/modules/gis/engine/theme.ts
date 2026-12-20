import type { MapTheme } from './types';

/**
 * Map colours from the design tokens (CSS variables "r g b" written by design-system/tokens.ts). WebGL paint needs concrete colour strings,
 * so they are read at runtime and re-read when the theme changes. Missing variable (tests) → "currentColor"-like neutral grey keyword.
 */
const read = (style: CSSStyleDeclaration, name: string) => {
  const v = style.getPropertyValue(`--${name}`).trim();
  const parts = v.split(/\s+/).map(Number);
  return parts.length === 3 && parts.every((n) => Number.isFinite(n)) ? `rgb(${parts.join(', ')})` : 'gray';
};

export function readMapTheme(el: Element = document.documentElement): MapTheme {
  const s = getComputedStyle(el);
  return {
    canvas: read(s, 'surface-2'), surface: read(s, 'surface'), line: read(s, 'line-strong'), ink: read(s, 'ink'),
    accent: read(s, 'teal'), primary: read(s, 'primary'), warning: read(s, 'warning'), danger: read(s, 'danger'),
  };
}
