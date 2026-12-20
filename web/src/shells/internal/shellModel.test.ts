import { afterEach, describe, expect, it } from 'vitest';
import { navigation, type NavGroup } from './navigation';
import { breadcrumbFor, contentWidth, findNavItem, mobileTabKeys, quickActionKeys, RAIL_KEY, storedRail, writeRail } from './shellModel';

const tr = (k: string) => `«${k}»`;

describe('breadcrumbFor (ADR-109)', () => {
  it('gives group › entry for a menu page; the last step has no link', () => {
    expect(breadcrumbFor('/app/customers', tr)).toEqual([{ label: '«nav.customerDealGroup»' }, { label: '«nav.customers»' }]);
  });
  it('adds a detail step under the menu entry, which then links back to its list', () => {
    expect(breadcrumbFor('/app/customers/42', tr)).toEqual([
      { label: '«nav.customerDealGroup»' }, { label: '«nav.customers»', to: '/app/customers' }, { label: '«shell2.detail»' },
    ]);
    expect(breadcrumbFor('/app/ivm/cases/7/analytics', tr).map((c) => c.label)).toEqual(['«nav.landGroup»', '«nav.investmentCases»', '«shell2.detail»']);
  });
  it('prefers the longest menu path and never treats /app as a parent', () => {
    expect(findNavItem('/app/gl/entries/9')?.item.to).toBe('/app/gl/entries');
    expect(findNavItem('/app/unknown')).toBeNull();
    expect(breadcrumbFor('/app', tr)).toEqual([{ label: '«nav.overview»' }, { label: '«nav.home»' }]);
  });
  it('places detail pages outside their menu path under the right entry', () => {
    expect(breadcrumbFor('/app/price-list-versions/3', tr)[1]).toEqual({ label: '«nav.priceLists»', to: '/app/price-lists' });
    expect(breadcrumbFor('/app/pur/orders/5', tr)[1]?.to).toBe('/app/pur/requests');
    expect(breadcrumbFor('/app/admin/ai/eval', tr).at(-1)).toEqual({ label: '«aiEval.title»' });
  });
  it('gives one step for shell pages outside the menu and nothing for unknown paths', () => {
    expect(breadcrumbFor('/app/security', tr)).toEqual([{ label: '«auth.security»' }]);
    expect(breadcrumbFor('/app/nowhere', tr)).toEqual([]);
  });
  it('covers the administration home, the Security Center and the notifications page', () => {
    expect(breadcrumbFor('/app/admin', tr).map((c) => c.label)).toEqual(['«nav.adminGroup»', '«admin.home.title»']);
    expect(breadcrumbFor('/app/admin/security', tr).map((c) => c.label)).toEqual(['«nav.adminGroup»', '«admin.home.title»', '«admin.security.title»']);
    expect(breadcrumbFor('/app/admin/users', tr).map((c) => c.label)).toEqual(['«nav.adminGroup»', '«nav.adminUsers»']);
    expect(breadcrumbFor('/app/notifications', tr)).toEqual([{ label: '«notify.title»' }]);
  });
  it('does not repeat a step when the menu entry has the same text as its group (QA: "Quản trị hệ thống › Quản trị hệ thống")', () => {
    const same = (k: string) => (k === 'nav.adminGroup' || k === 'admin.home.title' ? 'Quản trị hệ thống' : `«${k}»`);
    expect(breadcrumbFor('/app/admin', same)).toEqual([{ label: 'Quản trị hệ thống' }]);
    expect(breadcrumbFor('/app/admin/security', same)).toEqual([{ label: 'Quản trị hệ thống', to: '/app/admin' }, { label: '«admin.security.title»' }]);
    expect(breadcrumbFor('/app/admin/users', same)).toEqual([{ label: 'Quản trị hệ thống' }, { label: '«nav.adminUsers»' }]);
  });
  it('follows a menu entry added later (e.g. the map)', () => {
    const withMap: NavGroup[] = [{ ...navigation[0]!, items: [...navigation[0]!.items, { to: '/app/map', label: 'gis.title', icon: navigation[0]!.items[0]!.icon, perms: [] }] }];
    expect(breadcrumbFor('/app/map', tr, withMap)).toEqual([{ label: '«nav.overview»' }, { label: '«gis.title»' }]);
  });
});

describe('contentWidth', () => {
  it('is full-bleed for the map, narrow for reading pages, wide otherwise', () => {
    expect(contentWidth('/app/map')).toBe('bleed');
    expect(contentWidth('/app/help/01-chuc-nang-chung')).toBe('narrow');
    expect(contentWidth('/app/transactions')).toBe('wide');
  });
});

describe('mobile tab bar', () => {
  it('shows overview, approvals, notifications and menu to everybody; the map only when the menu has it for the user', () => {
    expect(mobileTabKeys([])).toEqual(['home', 'approvals', 'notifications', 'menu']);
    const hasMap = navigation.some((g) => g.items.some((i) => i.to === '/app/map'));
    expect(mobileTabKeys(['land.parcel.view', 'gis.map.view']).includes('map')).toBe(hasMap);
  });
});

describe('quick actions', () => {
  it('offers the AI assistant only with ai.assistant.use and the rail toggle only where there is a sidebar', () => {
    expect(quickActionKeys([], { canRail: true })).toEqual(['help', 'security', 'changePassword', 'theme', 'rail', 'logout']);
    expect(quickActionKeys(['ai.assistant.use'], { canRail: false })).toEqual(['assistant', 'help', 'security', 'changePassword', 'theme', 'logout']);
  });
});

describe('rail preference', () => {
  afterEach(() => localStorage.clear());
  it('is unset until chosen, then persisted', () => {
    expect(storedRail()).toBeNull();
    writeRail(true);
    expect(localStorage.getItem(RAIL_KEY)).toBe('1');
    expect(storedRail()).toBe(true);
    writeRail(false);
    expect(storedRail()).toBe(false);
  });
});
