import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import '../../../platform/i18n';
import { PriceVersionPage } from './PriceVersionPage';
import { PropertyListPage } from './PropertyListPage';
import { PropertyTypesPage } from './PropertyTypesPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const statuses = { sales: 'AVAILABLE', payment: 'NONE', construction: 'NOT_STARTED', handover: 'NOT_PLANNED', legal: 'DOSSIER_IN_PROGRESS', occupancy: 'NOT_IN_USE', warranty: 'NOT_STARTED' };
const catalog = { dimensions: [], transitions: [], constraints: [] };

function setup(permissions: string[], routes: Record<string, unknown>, path: string, element: ReactNode, url: string) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((p: string) => (p in routes ? Promise.resolve(routes[p]) : Promise.reject(new Error(`unexpected ${p}`))));
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <ConfirmProvider>
        <MemoryRouter initialEntries={[url]}>
          <Routes>
            <Route path={path} element={element} />
            <Route path="/app/properties/:id" element={<p>Trang chi tiết</p>} />
          </Routes>
        </MemoryRouter>
      </ConfirmProvider>
    </QueryClientProvider>,
  );
}

describe('PropertyListPage', () => {
  afterEach(cleanup);
  const prop = { id: 7, propertyCode: 'A-0701', propertyTypeCode: 'CH2', floorNo: '7', netAreaM2: 72.4, statuses };
  const routes = {
    '/prop/status-catalog': catalog,
    '/prj/projects': { items: [], page: 1, pageSize: 200, total: 0 },
    '/prop/properties': { items: [prop], page: 1, pageSize: 50, total: 1 },
    '/core/custom-fields': [],
  };

  it('lists properties in a DataTable with right-aligned areas and opens a row with the keyboard', async () => {
    http.get.mockReset();
    setup(['prop.property.view'], routes, '/app/properties', <PropertyListPage />, '/app/properties');
    const table = await screen.findByRole('table', { name: 'Danh sách sản phẩm' });
    const row = await within(table).findByRole('row', { name: 'A-0701' });
    expect(within(row).getByText('72,4 m²').closest('td')!.className).toContain('text-right');
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('Trang chi tiết')).toBeTruthy();
  });
});

describe('PriceVersionPage – remove a line asks first (useConfirm)', () => {
  afterEach(cleanup);
  const version = { id: 5, priceListId: 3, projectId: 1, versionNo: 2, effectiveFrom: '2026-12-01T00:00:00Z', effectiveTo: null, status: 'DRAFT', submittedBy: null,
    submittedAt: null, approvedBy: null, approvedAt: null, activatedAt: null, pricingNote: null, lineCount: 1, totalValueExVat: 3e9, totalPrice: 3.3e9,
    ruleVersionsJson: null, calculatedAt: null, createdBy: 1, masked: false, rowVersion: 'r1' };
  const line = { id: 9, propertyId: 7, propertyCode: 'A-0701', floorNo: '7', unitNo: '01', priceAreaBasis: 'NET', area: 72.4, unitPriceExVat: 40_000_000,
    priceExVat: 2.896e9, landValueDeductible: 0, vatBase: 2.896e9, vatAmount: 289_600_000, priceIncVat: 3.1856e9, maintenanceFee: 57_920_000, totalPrice: 3.24352e9,
    salesStatus: 'NOT_RELEASED', note: null };
  const routes = {
    '/prop/status-catalog': catalog,
    '/prop/price-list-versions/5': version,
    '/prop/price-list-versions/5/lines': [line],
    '/prop/price-lists/3': { id: 3, priceListCode: 'BG-01', priceListName: 'Bảng giá đợt 1', projectId: 1, subdivisionId: null, status: 'ACTIVE', versions: [] },
  };

  it('cancelling the dialog keeps the line; confirming calls the same DELETE as before', async () => {
    http.del.mockReset().mockResolvedValue(version);
    setup(['prop.pricelist.manage'], routes, '/app/price-list-versions/:vid', <PriceVersionPage />, '/app/price-list-versions/5');
    const remove = await screen.findByRole('button', { name: 'Bỏ dòng A-0701' });
    fireEvent.click(remove);
    const dialog = await screen.findByRole('dialog', { name: 'Bỏ căn A-0701 khỏi phiên bản nháp?' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.del).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Bỏ dòng A-0701' }));
    const again = await screen.findByRole('dialog', { name: 'Bỏ căn A-0701 khỏi phiên bản nháp?' });
    fireEvent.click(within(again).getByRole('button', { name: 'Bỏ dòng' }));
    await waitFor(() => expect(http.del).toHaveBeenCalledWith('/prop/price-list-versions/5/lines/7'));
  });
});

describe('PropertyTypesPage', () => {
  afterEach(cleanup);
  it('shows the catalogue in a DataTable; the edit action needs prop.propertytype.manage', async () => {
    const routes = { '/prop/property-types': [{ id: 1, typeCode: 'CH2', typeName: 'Căn hộ 2PN', category: 'APARTMENT', isResidential: true, defaultAreaBasis: 'NET', status: 'ACTIVE', rowVersion: 'x' }] };
    setup(['prop.property.view'], routes, '/app/property-types', <PropertyTypesPage />, '/app/property-types');
    expect(await screen.findByText('Căn hộ 2PN')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Sửa CH2/ })).toBeNull();
    cleanup();
    setup(['prop.propertytype.manage'], routes, '/app/property-types', <PropertyTypesPage />, '/app/property-types');
    fireEvent.click(await screen.findByRole('button', { name: /CH2$/ }));
    expect(await screen.findByRole('dialog')).toBeTruthy();
  });
});
