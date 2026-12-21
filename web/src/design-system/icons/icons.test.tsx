import { cleanup, render } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import * as Icons from '.';
import * as Paths from './paths';

afterEach(cleanup);

const entries = Object.entries(Icons).filter(([k]) => /^Lc[A-Z]/.test(k) && k !== 'LcIcon') as [string, Icons.LcIcon][];

describe('LandCore icon set', () => {
  it('exports one component per drawing', () => {
    expect(entries.length).toBe(Object.keys(Paths).length);
    expect(entries.length).toBeGreaterThanOrEqual(80);
  });

  it.each(entries)('%s renders a decorative 24 × 24 svg', (_name, Icon) => {
    const { container } = render(<Icon />);
    const svg = container.querySelector('svg')!;
    expect(svg).toBeTruthy();
    expect(svg.getAttribute('viewBox')).toBe('0 0 24 24');
    expect(svg.getAttribute('aria-hidden')).toBe('true');
    expect(svg.getAttribute('focusable')).toBe('false');
    expect(svg.getAttribute('stroke')).toBe('currentColor');
    expect(svg.querySelectorAll('path').length).toBeGreaterThan(0);
  });

  it('becomes an image with an accessible name when given a title', () => {
    const { container } = render(<Icons.LcProject title="Dự án" />);
    const svg = container.querySelector('svg')!;
    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.getAttribute('aria-label')).toBe('Dự án');
    expect(svg.hasAttribute('aria-hidden')).toBe(false);
    expect(svg.querySelector('title')?.textContent).toBe('Dự án');
  });

  it('paints accents in the brand gold only with tone="brand"', () => {
    const mono = render(<Icons.LcOverview />).container;
    expect([...mono.querySelectorAll('path')].every((p) => !p.getAttribute('fill') || p.getAttribute('fill') === 'currentColor')).toBe(true);
    cleanup();
    const brand = render(<Icons.LcOverview tone="brand" size={48} className="h-6" />).container;
    const svg = brand.querySelector('svg')!;
    expect(svg.getAttribute('width')).toBe('48');
    expect(svg.getAttribute('class')).toBe('lc-icon h-6');
    expect([...brand.querySelectorAll('path')].some((p) => p.getAttribute('fill') === Icons.LC_ICON_ACCENT)).toBe(true);
  });

  it('keeps every drawing inside the 24 px grid', () => {
    for (const [name, data] of Object.entries(Paths)) {
      for (const d of [...data.b, ...(data.a ?? []), ...(data.f ?? [])]) {
        // Absolute coordinates only (relative segments are small offsets): none may leave the 0–24 box.
        for (const m of d.matchAll(/[ML]\s*(-?[\d.]+)[ ,](-?[\d.]+)/g)) {
          const [x, y] = [Number(m[1]), Number(m[2])];
          expect(x >= 0 && x <= 24 && y >= 0 && y <= 24, `${name}: ${x},${y}`).toBe(true);
        }
      }
    }
  });
});
