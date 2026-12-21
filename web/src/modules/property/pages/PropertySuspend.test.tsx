import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import '../../../platform/i18n';
import { INVENTORY_REFRESH_MS, PROPERTY_CATEGORIES } from '../api';
import { PropertyDetailPage } from './PropertyDetailPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const base = { id: 7, legalEntityId: 1, projectId: 1, phaseId: null, subdivisionId: 2, propertyCode: 'A-0701', propertyTypeId: 3, propertyTypeCode: 'CH2',
  category: 'APARTMENT', floorNo: '7', unitNo: '01', direction: null, viewDescription: null, bedrooms: 2, bathrooms: 2, netAreaM2: 72.4, grossAreaM2: null,
  landAreaM2: null, constructionAreaM2: null, floorAreaM2: null, priceAreaBasis: 'NET', landUseTerm: null, landUseExpiry: null, statusVersion: 1,
  openDefectCount: 0, openWarrantyRequestCount: 0, openComplaintCount: 0, eligibilityFailed: false, lockReason: null, foreignBuyerEligible: true, rowVersion: 'rv1' };
const statuses = (sales: string) => ({ sales, payment: 'NONE', construction: 'NOT_STARTED', handover: 'NOT_PLANNED', legal: 'DOSSIER_INCOMPLETE',
  occupancy: 'NOT_IN_USE', warranty: 'NOT_STARTED' });

function setup(permissions: string[], sales: string) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const routes: Record<string, unknown> = {
    '/prop/properties/7': { ...base, statuses: statuses(sales), lockReason: sales === 'SUSPENDED' ? 'Tranh chấp' : null },
    '/prop/status-catalog': { dimensions: [], transitions: [], constraints: [] },
    '/prop/properties/7/status-history': [],
  };
  http.get.mockReset().mockImplementation((p: string) => (p in routes ? Promise.resolve(routes[p]) : Promise.resolve(p.startsWith('/core/custom-fields/values') ? { fields: [], values: [] } : [])));
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <ToastProvider>
        <ConfirmProvider>
          <MemoryRouter initialEntries={['/app/properties/7']}>
            <Routes><Route path="/app/properties/:id" element={<PropertyDetailPage />} /></Routes>
          </MemoryRouter>
        </ConfirmProvider>
      </ToastProvider>
    </QueryClientProvider>,
  );
}

describe('ADR-114 – suspend / resume an unsold unit', () => {
  afterEach(cleanup);

  it('is offered only with prop.property.suspend and posts the reason with the row version', async () => {
    setup(['prop.property.view'], 'AVAILABLE');
    expect(await screen.findByText('A-0701')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Tạm ngưng giao dịch' })).toBeNull();
    cleanup();

    http.post.mockReset().mockResolvedValue({ propertyId: 7, dimension: 'SALES', fromStatus: 'AVAILABLE', toStatus: 'SUSPENDED', statusVersion: 2, warnings: [] });
    setup(['prop.property.view', 'prop.property.suspend'], 'AVAILABLE');
    fireEvent.click(await screen.findByRole('button', { name: 'Tạm ngưng giao dịch' }));
    const dialog = await screen.findByRole('dialog', { name: 'Tạm ngưng giao dịch' });
    fireEvent.change(within(dialog).getByLabelText(/Lý do/), { target: { value: 'Ngân hàng chưa giải chấp' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/prop/properties/7/suspend', { reason: 'Ngân hàng chưa giải chấp', rowVersion: 'rv1' }));
  });

  it('a suspended unit offers resume; a unit in a transaction offers neither', async () => {
    setup(['prop.property.view', 'prop.property.suspend'], 'SUSPENDED');
    expect(await screen.findByRole('button', { name: 'Tiếp tục giao dịch' })).toBeTruthy();
    cleanup();
    setup(['prop.property.view', 'prop.property.suspend'], 'HOLD');
    expect(await screen.findByText('A-0701')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Tạm ngưng giao dịch|Tiếp tục giao dịch/ })).toBeNull();
  });

  it('knows the new product categories and refreshes the inventory board', () => {
    expect(PROPERTY_CATEGORIES).toContain('OFFICE');
    expect(PROPERTY_CATEGORIES).toContain('WAREHOUSE');
    expect(INVENTORY_REFRESH_MS).toBeLessThanOrEqual(60_000);
  });
});
