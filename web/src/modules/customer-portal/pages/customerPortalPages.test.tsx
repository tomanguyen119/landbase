import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ToastProvider } from '../../../design-system';
import { PortalHomePage } from './PortalHomePage';
import { PortalTicketsPage } from './PortalTicketsPage';

/** Customer portal pages on the design system – wave 2. */
const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

function mount(node: ReactNode, extra?: ReactNode) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ToastProvider><MemoryRouter><Routes><Route path="/" element={node} />{extra}</Routes></MemoryRouter></ToastProvider></QueryClientProvider>);
}

beforeEach(() => { http.get.mockReset(); http.post.mockReset(); });
afterEach(cleanup);

describe('Customer portal', () => {
  it('home: deals and schedule as DataTables with tabular money', async () => {
    http.get.mockImplementation(async (path: string) => {
      if (path === '/customer/me/transactions') return [{ id: 1, transactionNo: 'GD-1', projectId: 1, propertyId: 3, propertyCode: 'A-1201', status: 'CONTRACT_SIGNED', isActive: true,
        partyRole: 'PRIMARY', ownershipPct: null, statusChangedAt: '2026-01-01' }];
      if (path === '/customer/me/installments') return [{ id: 2, transactionId: 1, transactionNo: 'GD-1', scheduleKind: 'X', seqNo: 1, installmentName: 'Đợt 1', component: 'P',
        dueDate: '2026-12-30', amountDue: 100_000_000, amountPaid: 40_000_000, amountWaived: 0, outstanding: 60_000_000, status: 'DUE' }];
      return [];
    });
    mount(<PortalHomePage />);
    const deals = await screen.findByRole('table', { name: 'Căn hộ / giao dịch' });
    expect(within(deals).getByText('A-1201')).toBeTruthy();
    const schedule = await screen.findByRole('table', { name: /Lịch thanh toán/ });
    expect(within(schedule).getAllByText(/60\.000\.000/)[0]!.closest('td')?.className).toContain('num');
  });

  it('new request: design-system fields, same payload, success toast', async () => {
    http.get.mockResolvedValue([]);
    http.post.mockResolvedValue({ id: 5, ticketNo: 'YC-05' });
    mount(<PortalTicketsPage />);
    fireEvent.change(await screen.findByLabelText(/Tiêu đề/), { target: { value: 'Hỏi lịch bàn giao' } });
    fireEvent.change(screen.getByLabelText(/Nội dung/), { target: { value: 'Khi nào nhận nhà?' } });
    fireEvent.click(screen.getByRole('button', { name: 'Gửi yêu cầu' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/customer/me/tickets', { category: 'INQUIRY', subject: 'Hỏi lịch bàn giao', description: 'Khi nào nhận nhà?' }));
    expect(await screen.findByText(/Đã gửi yêu cầu YC-05/)).toBeTruthy();
  });
});
