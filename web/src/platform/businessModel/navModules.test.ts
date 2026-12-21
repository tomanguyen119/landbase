import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { navigation } from '../../shells/internal/navigation';
import { CORE_MODULES, filterNavigationByModules, MODULE_KEYS, moduleForRoute, processEnterpriseTypes, ROUTE_MODULES } from './navModules';

const catalogueCs = readFileSync(resolve(__dirname, '../../../../src/Platform/LandBase.Platform.Rules/BusinessModel/BusinessModelCatalogue.cs'), 'utf8');
/** Module keys declared in the backend catalogue: M("key", ... */
const backendKeys = [...catalogueCs.matchAll(/\bM\("([a-z-]+)"/g)].map((m) => m[1]);
const items = navigation.flatMap((g) => g.items);

/** Entries that belong to no business module on purpose (always visible). */
// Never hidden: the overview, signing authorities and the Business Process Center (documentation for every internal user, ADR-121).
const UNMAPPED = ['/app', '/app/signing-authorities', '/app/processes'];

describe('business model – menu filter (ADR-112)', () => {
  it('uses the same module keys as the backend catalogue', () => {
    expect([...backendKeys].sort()).toEqual([...MODULE_KEYS].sort());
  });

  it('maps every menu entry to a module, except the deliberate exceptions', () => {
    const missing = items.filter((i) => moduleForRoute(i.to) === null).map((i) => i.to);
    expect(missing.sort()).toEqual([...UNMAPPED].sort());
    for (const [, key] of ROUTE_MODULES) expect(MODULE_KEYS).toContain(key);
  });

  it('picks the longest prefix', () => {
    expect(moduleForRoute('/app/admin/ai')).toBe('ai');
    expect(moduleForRoute('/app/admin/users')).toBe('admin');
    expect(moduleForRoute('/app/agency-commission')).toBe('agency');
    expect(moduleForRoute('/app/fin/payables')).toBe('finance');
    expect(moduleForRoute('/app/financial')).toBeNull();   // prefix must end at a path segment
  });

  it('hides the entries of disabled modules, never core modules, and drops empty groups', () => {
    const filtered = filterNavigationByModules(navigation, ['land', 'investment', 'admin', 'workflow']);
    const routes = filtered.flatMap((g) => g.items.map((i) => i.to));
    expect(routes).not.toContain('/app/land/parcels');
    expect(routes).not.toContain('/app/ivm/cases');
    expect(routes).toContain('/app/admin/users');
    expect(routes).toContain('/app/approvals');
    expect(routes).toContain('/app');
    expect(filtered.map((g) => g.label)).not.toContain('nav.landGroup');
    expect(filterNavigationByModules(navigation, [])).toBe(navigation);
    expect([...CORE_MODULES].sort()).toEqual(['admin', 'documents', 'workflow']);
    expect(catalogueCs.match(/core: true/g)?.length).toBe(CORE_MODULES.size);
  });

  it('maps KĐT / KCN developers to the developer processes', () => {
    expect(processEnterpriseTypes(['URBAN_INDUSTRIAL_PARK', 'DEVELOPER', 'LEASING'])).toEqual(['DEVELOPER', 'LEASING']);
  });
});
