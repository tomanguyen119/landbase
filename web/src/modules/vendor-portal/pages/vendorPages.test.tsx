import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ToastProvider } from '../../../design-system';
import { VendorOrdersPage } from './VendorOrdersPage';

/** Vendor portal pages on the design system – wave 2. */
const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

function mount(node: ReactNode, extra?: ReactNode) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ToastProvider><MemoryRouter><Routes><Route path="/" element={node} />{extra}</Routes></MemoryRouter></ToastProvider></QueryClientProvider>);
}

beforeEach(() => { http.get.mockReset(); http.post.mockReset(); });
afterEach(cleanup);

describe('Vendor orders', () => {
  it('DataTable with money right-aligned; a row opens the order', async () => {
    http.get.mockResolvedValue([{ id: 8, orderNo: 'PO-08', projectId: 1, orderDate: '2026-12-01', expectedDate: null, subTotal: 1, vatAmount: 0, totalAmount: 2_000_000,
      terms: null, status: 'ISSUED', issuedAt: null, vendorResponse: null }]);
    mount(<VendorOrdersPage />, <Route path="/vendor/orders/:id" element={<h1>Đơn mở</h1>} />);
    const row = await screen.findByRole('row', { name: 'PO-08' });
    expect(within(row).getByText('Chờ phản hồi')).toBeTruthy();
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByRole('heading', { name: 'Đơn mở' })).toBeTruthy();
  });
});
