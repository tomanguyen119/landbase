import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { LatePenaltiesPage } from './LatePenaltiesPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const notice = { id: 4, noticeNo: 'TBP-0004', legalEntityId: 1, transactionId: 9, transactionNo: 'GD009', projectId: 1, periodTo: '2026-12-15', totalAmount: 1_200_000,
  lineCount: 1, status: 'ISSUED', createdBy: 2, createdAt: '2026-12-15T01:00:00Z', approvedBy: 3, approvedAt: null, issuedBy: 2, issuedAt: null, waiveFromStatus: null,
  waiveRequestedBy: null, waiveRequestedAt: null, waiveReason: null, waiveApprovedBy: null, waiveApprovedAt: null, cancelReason: null, waivedAmount: 0,
  outstandingAmount: 1_200_000, lines: [{ id: 1, installmentId: 5, seqNo: 2, installmentName: 'Đợt 2', policyId: 1, periodFrom: '2026-11-01', periodTo: '2026-12-15',
    accrualDays: 45, overdueAtPeriodEnd: 100_000_000, cumulativeAmount: 1_200_000, previouslyAssessed: 0, amount: 1_200_000, capApplied: false, detailJson: '{}' }] };

function renderPage(permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 2, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((path: string) => Promise.resolve(
    path === '/col/penalties/notices' ? [notice] : path === '/col/installments' ? { items: [], page: 1, pageSize: 50, total: 0, totals: { count: 0, outstanding: 0, overdueOutstanding: 0 } } : []));
  http.post.mockReset().mockResolvedValue({ ...notice, status: 'WAIVE_PENDING' });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><ToastProvider><ConfirmProvider><LatePenaltiesPage /></ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>);
}

describe('LatePenaltiesPage – notices (Tabs, DataTable, dialogs instead of window.prompt)', () => {
  afterEach(cleanup);

  it('switches tabs with the keyboard-accessible Tabs and opens the notice lines in a side panel', async () => {
    renderPage(['col.penalty.view']);
    fireEvent.click(screen.getByRole('tab', { name: 'Thông báo phạt' }));
    expect(screen.getByRole('tab', { name: 'Thông báo phạt' }).getAttribute('aria-selected')).toBe('true');
    const row = await screen.findByRole('row', { name: 'TBP-0004' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: /TBP-0004/ });
    expect(within(drawer).getByText('Đợt 2', { exact: false })).toBeTruthy();
  });

  it('waiver request: amount (default = what is left) then a required reason, same request as before', async () => {
    const native = vi.spyOn(window, 'prompt');
    renderPage(['col.penalty.view', 'col.penalty.notice.manage']);
    fireEvent.click(screen.getByRole('tab', { name: 'Thông báo phạt' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Đề nghị miễn phạt' }));
    let dialog = await screen.findByRole('dialog');
    const amount = within(dialog).getByRole('textbox') as HTMLTextAreaElement;
    expect(amount.value).toBe('1200000');
    fireEvent.change(amount, { target: { value: '500000' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(screen.getByRole('textbox', { name: /Nhập lý do/ })).toBeTruthy());
    dialog = screen.getByRole('dialog');
    const ok = within(dialog).getByRole('button', { name: 'Đề nghị miễn phạt' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Khách khó khăn tạm thời' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/col/penalties/notices/4/waive-request', { reason: 'Khách khó khăn tạm thời', amount: 500000 }));
    expect(native).not.toHaveBeenCalled();
  });

  it('a waiver above what is left is not sent', async () => {
    renderPage(['col.penalty.view', 'col.penalty.notice.manage']);
    fireEvent.click(screen.getByRole('tab', { name: 'Thông báo phạt' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Đề nghị miễn phạt' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: '9999999' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();
  });
});
