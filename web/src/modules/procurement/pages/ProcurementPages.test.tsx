import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { RequestsPage } from './RequestsPage';
import { SuppliersPage } from './SuppliersPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const supplier = { id: 4, legalEntityId: 1, supplierCode: 'NCC04', supplierName: 'Công ty Thép Việt', taxCode: '0101234567', address: null, contactName: 'Anh Minh',
  contactPhone: '0901', email: null, status: 'ACTIVE', rowVersion: 's1', bankName: null, bankAccountNoMasked: null, bankAccountName: null };
const data: Record<string, unknown> = {
  '/pur/suppliers': [supplier],
  '/pur/requests': { items: [{ id: 6, requestNo: 'DNM006', projectId: 1, title: 'Thép móng', purpose: null, neededBy: null, estimatedAmount: 90_000_000, orderedAmount: 0,
    status: 'APPROVED' }], page: 1, pageSize: 20, total: 1 },
};

function renderAt(path: string, routes: React.ReactElement, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((p: string) => Promise.resolve(p in data ? data[p] : []));
  http.post.mockReset().mockResolvedValue(supplier);
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ConfirmProvider><MemoryRouter initialEntries={[path]}><Routes>{routes}</Routes></MemoryRouter></ConfirmProvider></QueryClientProvider>);
}

afterEach(cleanup);

describe('procurement screens (wave 2 design system)', () => {
  it('blocking a supplier asks the reason in a dialog; an empty reason cannot be sent', async () => {
    renderAt('/app/pur/suppliers', <Route path="/app/pur/suppliers" element={<SuppliersPage />} />, ['pur.supplier.view', 'pur.supplier.manage']);
    fireEvent.click(await screen.findByRole('button', { name: 'Chặn' }));
    const dialog = await screen.findByRole('dialog', { name: 'Chặn – Công ty Thép Việt' });
    const ok = within(dialog).getByRole('button', { name: 'Chặn' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByLabelText(/Lý do/), { target: { value: 'Giao hàng trễ nhiều lần' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/pur/suppliers/4/block', { rowVersion: 's1', reason: 'Giao hàng trễ nhiều lần' }));
  });

  it('purchase requests: DataTable, amounts right-aligned, Enter opens the request', async () => {
    renderAt('/app/pur/requests', <>
      <Route path="/app/pur/requests" element={<RequestsPage />} />
      <Route path="/app/pur/requests/:id" element={<p>detail</p>} />
    </>, ['pur.request.view']);
    const row = await screen.findByRole('row', { name: 'DNM006 – Thép móng' });
    expect(within(row).getByText('90.000.000 ₫').closest('td')!.className).toContain('text-right');
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('detail')).toBeTruthy();
  });
});
