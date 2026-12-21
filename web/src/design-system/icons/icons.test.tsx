import { cleanup, render } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { DIMENSIONS, defaults, dimensionIcon, resolveStatusMeta } from '../../domain-ui/propertyStatus';
import { MODULE_ICONS, MODULE_KEYS } from '../../platform/businessModel/navModules';
import { navigation } from '../../shells/internal/navigation';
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

  it('includes the LandCore domain icons the product needs (13-ICON-SYSTEM.md §3)', () => {
    const names = new Set(entries.map(([, Icon]) => Icon.iconName));
    for (const n of [
      'parcel', 'project', 'villa', 'townhouse', 'shophouse', 'floorPlan', 'inventory', 'hold', 'unitLock', 'booking', 'deposit', 'contract',
      'contractSigned', 'contractEnd', 'paymentPlan', 'commission', 'agency', 'user', 'key', 'handover', 'certificate', 'legalRisk', 'construction',
      'milestone', 'contractorContract', 'budget', 'asset', 'lease', 'maintenance', 'map', 'landBank', 'workflow', 'approval', 'ruleEngine',
      'assistant', 'report', 'dashboard', 'settings', 'statusUnreleased', 'statusReady', 'statusAvailable', 'statusPaused', 'statusCancelled',
      'statusUnknown',
    ]) expect(names.has(n), n).toBe(true);
  });

  it.each(entries)('%s is announced by its title and stays decorative without one', (_name, Icon) => {
    const { container } = render(<Icon title="Tên" />);
    const svg = container.querySelector('svg')!;
    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.getAttribute('aria-label')).toBe('Tên');
    expect(svg.hasAttribute('aria-hidden')).toBe(false);
  });
});

describe('LandCore icons wired into the product', () => {
  const isLc = (x: unknown) => typeof (x as Icons.LcIcon | undefined)?.iconName === 'string';

  it('gives every menu item and menu group a LandCore icon', () => {
    for (const g of navigation) {
      expect(isLc(g.icon), g.label).toBe(true);
      for (const i of g.items) expect(isLc(i.icon), i.to).toBe(true);
    }
  });

  it('gives every business module a LandCore icon', () => {
    for (const k of MODULE_KEYS) expect(isLc(MODULE_ICONS[k]), k).toBe(true);
    expect(Object.keys(MODULE_ICONS).sort()).toEqual([...MODULE_KEYS].sort());
  });

  it('draws property status dimensions and SALES statuses with LandCore icons, including the unknown-code fallback', () => {
    for (const d of DIMENSIONS) expect(isLc(dimensionIcon[d]), d).toBe(true);
    for (const [code, def] of Object.entries(defaults.SALES)) expect(isLc(def.icon), code).toBe(true);
    expect(dimensionIcon.LEGAL).toBe(Icons.LcCertificate);
    expect(defaults.SALES.LOCKED?.icon).toBe(Icons.LcUnitLock);
    expect(defaults.SALES.DEPOSITED?.icon).toBe(Icons.LcDeposit);
    expect(defaults.SALES.BOOKED?.icon).toBe(Icons.LcBooking);
    expect(resolveStatusMeta(undefined, 'NO_SUCH_DIMENSION', 'X').icon).toBe(Icons.LcStatusUnknown);
    expect(resolveStatusMeta(undefined, 'PAYMENT', 'OVERDUE').icon).toBe(Icons.LcPaymentPlan);
  });
});
