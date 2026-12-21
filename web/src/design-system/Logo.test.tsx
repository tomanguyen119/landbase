import { cleanup, render } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { LOGO_COLORS, Logo, LogoMark } from './Logo';

afterEach(cleanup);

const HEX = /#[0-9a-f]{3,8}\b/i;

describe('LogoMark', () => {
  it('colour variant (default) keeps the brand colours as fallbacks of overridable custom properties', () => {
    const { container } = render(<LogoMark />);
    const svg = container.querySelector('svg')!;
    expect(svg.getAttribute('data-variant')).toBe('color');
    expect(svg.getAttribute('aria-hidden')).toBe('true');
    expect(svg.getAttribute('focusable')).toBe('false');
    const fills = [...svg.querySelectorAll('rect')].map((r) => r.getAttribute('style') ?? '');
    expect(fills).toHaveLength(6);
    for (const { var: name, value } of Object.values(LOGO_COLORS)) {
      expect(fills.some((f) => f.includes(`var(${name}, ${value})`))).toBe(true);
    }
    // No bare hex fill attribute – every colour goes through a custom property.
    expect([...svg.querySelectorAll('rect')].some((r) => r.hasAttribute('fill'))).toBe(false);
  });

  it('brand values are unchanged (light and dark look the same as before the variant work)', () => {
    expect(Object.fromEntries(Object.entries(LOGO_COLORS).map(([k, v]) => [k, v.value]))).toEqual({
      parcel: '#D4AF6B', parcelShade: '#C99E55', parcelLight: '#E2C48C', core: '#5EC8E5', coreInk: '#0B1F3B',
    });
  });

  it('mono variant draws everything in currentColor, with no hex colour', () => {
    const { container } = render(<LogoMark variant="mono" className="h-6 w-6 text-ink" />);
    const svg = container.querySelector('svg')!;
    expect(svg.getAttribute('data-variant')).toBe('mono');
    expect(svg.getAttribute('fill')).toBe('currentColor');
    expect(svg.getAttribute('class')).toBe('h-6 w-6 text-ink');
    // The gap between core and parcels is a mask, not a painted background, so it works on any surface.
    const mask = svg.querySelector('mask')!;
    expect(mask).not.toBeNull();
    expect(svg.querySelector(`g[mask="url(#${mask.id})"]`)?.querySelectorAll('rect')).toHaveLength(4);
    const markup = svg.outerHTML.replace(/fill="(white|black)"/g, '');
    expect(markup).not.toMatch(HEX);
    expect(markup).not.toMatch(/style=/);
  });

  it('mono masks get unique ids per instance', () => {
    const { container } = render(<><LogoMark variant="mono" /><LogoMark variant="mono" /></>);
    const ids = [...container.querySelectorAll('mask')].map((m) => m.id);
    expect(ids).toHaveLength(2);
    expect(new Set(ids).size).toBe(2);
    ids.forEach((id) => expect(id).toMatch(/^[\w-]+$/));
  });
});

describe('Logo', () => {
  it('keeps the accessible name and tagline', () => {
    const { container, getByText } = render(<Logo />);
    expect(container.firstElementChild?.getAttribute('aria-label')).toBe('LandCore – Land & Real Estate Intelligence Platform');
    expect(getByText('Land & Real Estate Intelligence Platform')).toBeTruthy();
  });

  it('compact hides the tagline', () => {
    const { queryByText } = render(<Logo compact />);
    expect(queryByText('Land & Real Estate Intelligence Platform')).toBeNull();
  });

  it('tone picks the colour ink', () => {
    expect(render(<Logo tone="light" />).getByText('LandCore').className).toContain('text-white');
    cleanup();
    expect(render(<Logo tone="dark" />).getByText('LandCore').className).toContain('text-navy');
  });

  it('mono lockup uses currentColor for mark, wordmark and tagline', () => {
    const { container, getByText } = render(<Logo variant="mono" tone="dark" />);
    expect(container.querySelector('svg')?.getAttribute('data-variant')).toBe('mono');
    expect(getByText('LandCore').className).toContain('text-current');
    expect(getByText('LandCore').className).not.toContain('text-navy');
    expect(getByText('Land & Real Estate Intelligence Platform').className).toContain('text-current');
  });
});
