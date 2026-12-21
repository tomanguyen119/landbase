import { describe, expect, it } from 'vitest';
import { DIMENSIONS, defaults, legendEntries, resolveStatusMeta, statusTokenFor, type StatusCatalog } from './propertyStatus';

const catalog: StatusCatalog = {
  dimensions: [
    { code: 'SALES', name: 'Bán hàng', ownerModule: 'sal', changeMode: 'EVENT', disabledByCategory: {},
      statuses: [{ code: 'AVAILABLE', labelVi: 'Đang mở bán', labelEn: 'Available', isInitial: false, isTerminal: false, semanticGroup: null, sortOrder: 3 }] },
  ],
  transitions: [],
  constraints: [],
};

describe('resolveStatusMeta', () => {
  it('takes the label from the catalogue and the colour from the default token table', () => {
    const m = resolveStatusMeta(catalog, 'SALES', 'AVAILABLE');
    expect(m).toMatchObject({ label: 'Đang mở bán', short: 'MB', token: 'green', known: true });
  });
  it('shows an unknown code as itself in the neutral tone', () => {
    const m = resolveStatusMeta(catalog, 'SALES', 'SOMETHING_NEW');
    expect(m).toMatchObject({ label: 'SOMETHING_NEW', token: 'slate', known: false });
  });
  it('works before the catalogue has loaded', () => {
    expect(resolveStatusMeta(undefined, 'PAYMENT', 'OVERDUE')).toMatchObject({ label: 'OVERDUE', token: 'red' });
  });
  it('has a default token for every one of the 7 dimensions', () => {
    for (const d of DIMENSIONS) expect(Object.keys(defaults[d]).length).toBeGreaterThan(0);
  });
});

describe('legendEntries', () => {
  const two: StatusCatalog = { ...catalog, dimensions: [{ ...catalog.dimensions[0]!, statuses: [
    { code: 'HOLD', labelVi: 'Giữ chỗ', labelEn: 'Hold', isInitial: false, isTerminal: false, semanticGroup: null, sortOrder: 5 },
    { code: 'AVAILABLE', labelVi: 'Đang mở bán', labelEn: 'Available', isInitial: false, isTerminal: false, semanticGroup: null, sortOrder: 3 },
  ] }] };
  it('lists every status of the lens in catalogue order, with 0 for statuses no unit has', () => {
    expect(legendEntries(two, 'SALES', { HOLD: 2 })).toEqual([
      { code: 'AVAILABLE', label: 'Đang mở bán', count: 0 },
      { code: 'HOLD', label: 'Giữ chỗ', count: 2 },
    ]);
  });
  it('keeps codes the catalogue does not know (never hides a unit)', () => {
    expect(legendEntries(two, 'SALES', { NEW_CODE: 1 }).at(-1)).toEqual({ code: 'NEW_CODE', label: 'NEW_CODE', count: 1 });
    expect(legendEntries(undefined, 'SALES', { AVAILABLE: 4 })).toEqual([{ code: 'AVAILABLE', label: 'AVAILABLE', count: 4 }]);
  });
});

describe('statusTokenFor (one status → colour map for charts and the grid)', () => {
  it('colours a signed contract indigo, never the red of overdue', () => {
    expect(statusTokenFor('INVENTORY', 'SalesStatus', 'CONTRACT_SIGNED')).toBe('indigo');
    expect(statusTokenFor('INVENTORY', 'PaymentStatus', 'OVERDUE')).toBe('red');
  });
  it('uses the same token as the inventory tile for every sales status', () => {
    for (const [code, d] of Object.entries(defaults.SALES)) expect(statusTokenFor('INVENTORY', 'SalesStatus', code)).toBe(d.token);
  });
  it('knows installment statuses by dataset and leaves other columns to the categorical slots', () => {
    expect(statusTokenFor('INSTALLMENTS', 'Status', 'PAID')).toBe('green');
    expect(statusTokenFor('LEADS', 'Status', 'NEW')).toBeNull();
    expect(statusTokenFor('INVENTORY', 'ProjectId', '2')).toBeNull();
    expect(statusTokenFor('INVENTORY', 'SalesStatus', 'SOMETHING_NEW')).toBeNull();
  });
});

describe('statusTokenFor – sales events', () => {
  it('colours an event by the unit state it leads to', () => {
    expect(statusTokenFor('SALES_EVENTS', 'EventType', 'HOLD_CREATED')).toBe('amber');
    expect(statusTokenFor('SALES_EVENTS', 'EventType', 'DEPOSITED')).toBe('purple');
    expect(statusTokenFor('SALES_EVENTS', 'EventType', 'CONTRACT_SIGNED')).toBe('indigo');
    expect(statusTokenFor('CONTRACTS', 'Status', 'SIGNED')).toBe('indigo');
  });
});
