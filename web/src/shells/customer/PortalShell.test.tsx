import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ComponentType } from 'react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../platform/i18n';
import { AgencyShell } from '../agency/AgencyShell';
import { VendorShell } from '../vendor/VendorShell';
import { CustomerShell } from './CustomerShell';

const session = vi.hoisted(() => ({ logout: vi.fn(() => Promise.resolve()) }));
vi.mock('../../platform/auth/session', () => session);

/** Screen width for useMediaQuery (390 px = a phone). */
function screenWidth(px: number) {
  window.matchMedia = ((query: string) => {
    const max = Number(/max-width:\s*([\d.]+)px/.exec(query)?.[1] ?? Infinity);
    return { matches: px <= max, media: query, onchange: null, addEventListener: () => {}, removeEventListener: () => {}, addListener: () => {},
      removeListener: () => {}, dispatchEvent: () => false } as unknown as MediaQueryList;
  }) as typeof window.matchMedia;
}

function mount(base: string, Shell: ComponentType, path = base) {
  const router = createMemoryRouter([
    { path: base, element: <Shell />, children: [{ index: true, element: <h1>Trang đầu</h1> }, { path: '*', element: <h1>Trang con</h1> }] },
    { path: '/auth/login', element: <h1>Đăng nhập</h1> },
  ], { initialEntries: [path] });
  render(<RouterProvider router={router} />);
  return router;
}

const hrefs = (nav: HTMLElement) => within(nav).getAllByRole('link').map((a) => [a.textContent, a.getAttribute('href')]);

describe('Portal shells (wave 2, mobile)', () => {
  beforeEach(() => screenWidth(1440));
  afterEach(cleanup);

  it('desktop: glass top bar with the same destinations as before, no bottom tab bar', () => {
    mount('/portal', CustomerShell);
    const nav = screen.getByRole('navigation', { name: 'Menu' });
    expect(hrefs(nav)).toEqual([['Tài sản của tôi', '/portal'], ['Yêu cầu hỗ trợ', '/portal/tickets'], ['Bảo mật tài khoản', '/portal/security']]);
    expect(nav.closest('header')).toBeTruthy();
    expect(screen.getAllByRole('navigation')).toHaveLength(1);
    // Same navy + gold frame as the internal shell.
    expect(nav.closest('header')?.getAttribute('data-tone')).toBe('navy');
    expect(within(nav).getByRole('link', { name: 'Tài sản của tôi' }).className).toContain('bg-white/15');
  });

  it('phone (390 px): the destinations move to a bottom tab bar with the active tab marked', () => {
    screenWidth(390);
    mount('/portal', CustomerShell, '/portal/tickets');
    const nav = screen.getByRole('navigation', { name: 'Menu' });
    expect(nav.closest('header')).toBeNull();
    expect(nav.className).toContain('fixed');
    expect(hrefs(nav).map(([, h]) => h)).toEqual(['/portal', '/portal/tickets', '/portal/security']);
    expect(within(nav).getByRole('link', { name: /Yêu cầu hỗ trợ/ }).getAttribute('aria-current')).toBe('page');
    expect(screen.getByRole('main').className).toContain('pb-24');
  });

  it.each([
    ['/agency', AgencyShell, ['/agency', '/agency/deals', '/agency/commission', '/agency/security']],
    ['/vendor', VendorShell, ['/vendor', '/vendor/invoices', '/vendor/security']],
  ] as const)('%s keeps its destinations on phones', (base, Shell, expected) => {
    screenWidth(390);
    mount(base, Shell);
    expect(hrefs(screen.getByRole('navigation', { name: 'Menu' })).map(([, h]) => h)).toEqual(expected);
  });

  it('signs out from the top bar on every screen size', async () => {
    screenWidth(390);
    const router = mount('/vendor', VendorShell);
    fireEvent.click(screen.getByRole('button', { name: 'Đăng xuất' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/auth/login'));
    expect(session.logout).toHaveBeenCalled();
  });
});
