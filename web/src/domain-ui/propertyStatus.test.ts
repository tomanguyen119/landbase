import { describe, expect, it } from 'vitest';
import { DIMENSIONS, defaults, legendEntries, resolveStatusMeta, type StatusCatalog } from './propertyStatus';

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
