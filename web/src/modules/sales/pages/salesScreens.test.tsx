import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { Transaction } from '../api';
import { TransactionTimeline } from '../components/TransactionTimeline';
import { ChangeRequestsCard } from './ChangeRequests';
import { HoldsPage } from './HoldsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const me = (permissions: string[]) => useAuthStore.getState().setMe({ userId: 4, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false,
  workingLegalEntityIds: [1], permissions, stepUpUntil: null });

function wrap(ui: ReactNode) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={['/app/holds']}>
        <ToastProvider><ConfirmProvider>
          <Routes>
            <Route path="/app/holds" element={ui} />
            <Route path="/app/transactions/:id" element={<p>Trang giao dịch</p>} />
          </Routes>
        </ConfirmProvider></ToastProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const hold = { id: 1, holdNo: 'GC-0001', transactionId: 31, transactionNo: 'GD031', projectId: 1, propertyId: 2, propertyCode: 'A-12-05', customerId: 3,
  customerName: 'Trần Thị B', salesUserId: 4, heldAt: '2026-12-20T01:00:00Z', expiresAt: '2026-12-21T01:00:00Z', remainingSeconds: 5400, status: 'ACTIVE',
  extendedCount: 0, closedAt: null, releaseReason: null, rowVersion: 'AAA=' };

describe('HoldsPage (DataTable)', () => {
  afterEach(cleanup);

  it('lists holds with headers, tabular remaining time and opens the transaction with Enter on the row', async () => {
    me(['sal.transaction.view']);
    http.get.mockReset().mockResolvedValue({ items: [hold], page: 1, pageSize: 100, total: 1 });
    wrap(<HoldsPage />);
    expect(screen.getByRole('heading', { level: 1, name: 'Giữ chỗ' })).toBeTruthy();
    const table = await screen.findByRole('table', { name: 'Giữ chỗ' });
    expect(within(table).getByRole('columnheader', { name: 'Còn lại (giờ:phút)' })).toBeTruthy();
    const remaining = await within(table).findByText('1 giờ 30 phút');
    expect(remaining.className).toContain('num');
    expect(remaining.className).toContain('text-right');
    expect(http.get).toHaveBeenCalledWith('/sal/holds', { mine: true, status: 'ACTIVE', pageSize: 100 }, expect.anything());
    const row = screen.getByRole('row', { name: 'GC-0001' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('Trang giao dịch')).toBeTruthy();
  });

  it('release keeps its required reason (5+ characters) and the same request', async () => {
    me(['sal.transaction.view']);
    http.get.mockReset().mockResolvedValue({ items: [hold], page: 1, pageSize: 100, total: 1 });
    http.post.mockReset().mockResolvedValue({ ...hold, status: 'RELEASED' });
    wrap(<HoldsPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Hủy giữ chỗ' }));
    const dialog = await screen.findByRole('dialog', { name: 'Hủy giữ chỗ' });
    const ok = within(dialog).getByRole('button', { name: 'Xác nhận' }) as HTMLButtonElement;
    fireEvent.change(within(dialog).getByRole('textbox', { name: /Lý do/ }), { target: { value: 'abc' } });
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox', { name: /Lý do/ }), { target: { value: 'Khách đổi ý' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/sal/holds/1/release', { id: 1, rowVersion: 'AAA=', reason: 'Khách đổi ý' }));
  });
});

describe('TransactionTimeline', () => {
  afterEach(cleanup);
  it('shows only what the API returned: time, from → to, who, reason', () => {
    render(<TransactionTimeline items={[
      { id: 1, fromStatus: null, toStatus: 'HOLD', reason: null, changedBy: 4, sourceType: null, sourceId: null, createdAt: '2026-12-20T01:00:00Z' },
      { id: 2, fromStatus: 'HOLD', toStatus: 'RELEASED', reason: 'Khách đổi ý', changedBy: 7, sourceType: null, sourceId: null, createdAt: '2026-12-20T03:30:00Z' },
    ]} />);
    const list = screen.getByRole('list', { name: 'Lịch sử trạng thái' });
    expect(within(list).getAllByRole('listitem')).toHaveLength(2);
    expect(screen.getByText('20/12/2026 10:30')).toBeTruthy();
    expect(screen.getByText('Khách đổi ý')).toBeTruthy();
    expect(screen.getByText('Người thực hiện #7')).toBeTruthy();
  });
  it('says honestly when there is no history', () => {
    render(<TransactionTimeline items={[]} />);
    expect(screen.getByText('Chưa có thay đổi trạng thái.')).toBeTruthy();
  });
});

describe('ChangeRequestsCard – discarding a draft request', () => {
  afterEach(cleanup);
  it('asks for the reason in the dialog (replaces window.prompt) and sends nothing under 5 characters', async () => {
    me(['sal.cancellation.view', 'sal.cancellation.create']);
    const native = vi.spyOn(window, 'prompt');
    const draft = { id: 5, cancellationNo: 'HUY-5', transactionId: 31, transactionNo: 'GD031', propertyId: 2, cancelType: 'CUSTOMER_REQUEST', reason: 'Khách xin hủy',
      fromStatus: 'BOOKED', collectedAmount: 0, penaltyAmount: 0, refundAmount: 0, status: 'DRAFT', submittedAt: null, approvedAt: null, completedAt: null,
      discardReason: null, createdAt: '2026-12-20T01:00:00Z', rowVersion: 'BBB=' };
    http.get.mockReset().mockResolvedValue({ items: [draft], page: 1, pageSize: 20, total: 1 });
    http.post.mockReset().mockResolvedValue({ ...draft, status: 'CANCELLED' });
    const tx = { id: 31, status: 'BOOKED', isActive: true, projectId: 1, propertyId: 2 } as Transaction;
    wrap(<ChangeRequestsCard tx={tx} />);
    expect(await screen.findByRole('table', { name: 'Đề nghị hủy / đổi căn' })).toBeTruthy();

    fireEvent.click(await screen.findByRole('button', { name: 'Bỏ đề nghị' }));
    let dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'ngắn' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Bỏ đề nghị' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Bỏ đề nghị' }));
    dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Khách giữ lại căn' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Bỏ đề nghị' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/sal/cancellations/5/discard', { rowVersion: 'BBB=', reason: 'Khách giữ lại căn' }));
    expect(native).not.toHaveBeenCalled();
  });
});
