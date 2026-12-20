import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { ReceiptsPage } from './ReceiptsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const receipt = { id: 7, receiptNo: 'PT-0007', legalEntityId: 1, transactionId: 9, transactionNo: 'GD009', projectId: 1, payerCustomerId: 3, payerName: 'Nguyễn Văn A',
  receiptChannel: 'BANK_TRANSFER', receivedDate: '2026-12-18', amount: 250_000_000, allocatedAmount: 0, unallocated: 0, currencyCode: 'VND', bankReference: 'FT123',
  description: null, status: 'PENDING_CONFIRMATION', createdBy: 5, createdAt: '2026-12-18T02:00:00Z', confirmedBy: null, confirmedAt: null, cancelReason: null,
  allocations: [], deposits: [] };

function renderPage(userId: number, permissions: string[]) {
  useAuthStore.getState().setMe({ userId, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockResolvedValue({ items: [receipt], page: 1, pageSize: 50, total: 1 });
  http.post.mockReset().mockResolvedValue({ ...receipt, status: 'CONFIRMED', deposits: [] });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><MemoryRouter><ToastProvider><ConfirmProvider><ReceiptsPage /></ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>,
  );
}

describe('ReceiptsPage (wave 2 design system)', () => {
  afterEach(cleanup);
  beforeEach(() => { vi.restoreAllMocks(); });

  it('renders the receipts table with right-aligned tabular money and the header', async () => {
    renderPage(6, ['pay.receipt.view']);
    expect(screen.getByRole('heading', { level: 1, name: 'Phiếu thu' })).toBeTruthy();
    const table = await screen.findByRole('table', { name: 'Phiếu thu' });
    const amount = within(table).getByText('250.000.000 ₫');
    expect(amount.className).toContain('num');
    expect(amount.className).toContain('text-right');
    expect(within(table).getByRole('columnheader', { name: 'Số tiền (VND)' })).toBeTruthy();
  });

  it('four-eyes: the person who recorded the receipt is not offered "Xác nhận"', async () => {
    renderPage(5, ['pay.receipt.view', 'pay.receipt.confirm']);
    await screen.findByText('PT-0007');
    expect(screen.queryByRole('button', { name: 'Xác nhận' })).toBeNull();
  });

  it('confirm goes through the confirmation dialog with the same question; cancel keeps nothing sent', async () => {
    const native = vi.spyOn(window, 'confirm');
    renderPage(6, ['pay.receipt.view', 'pay.receipt.confirm']);
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận' }));
    const dialog = await screen.findByRole('dialog', { name: /Xác nhận đã đối chiếu khoản tiền này/ });
    expect(within(dialog).getByText('FT123')).toBeTruthy();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    const again = await screen.findByRole('dialog');
    fireEvent.click(within(again).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/pay/receipts/7/confirm', {}));
    expect(native).not.toHaveBeenCalled();
  });

  it('cancelling a receipt still requires a reason of at least 5 characters', async () => {
    renderPage(6, ['pay.receipt.view', 'pay.receipt.create']);
    fireEvent.click(await screen.findByRole('button', { name: 'Hủy phiếu' }));
    let dialog = await screen.findByRole('dialog');
    const box = within(dialog).getByRole('textbox', { name: /Lý do hủy phiếu/ });
    const ok = within(dialog).getByRole('button', { name: 'Hủy phiếu' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(box, { target: { value: 'sai' } });
    fireEvent.click(ok);
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Hủy phiếu' }));
    dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: '  nhập trùng phiếu  ' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy phiếu' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/pay/receipts/7/cancel', { reason: 'nhập trùng phiếu' }));
  });
});
