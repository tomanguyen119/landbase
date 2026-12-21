import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { ContractsPage, contractListParams, contractSort, paidPct } from './ContractsPage';
import { SigningAuthoritiesPage } from './SigningAuthoritiesPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const me = (userId: number, permissions: string[]) => useAuthStore.getState().setMe({ userId, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false,
  workingLegalEntityIds: [1], permissions, stepUpUntil: null });

function wrap(ui: ReactNode, path: string) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <ToastProvider><ConfirmProvider>
          <Routes>
            <Route path={path} element={ui} />
            <Route path="/app/contracts/:id" element={<p>Trang hợp đồng</p>} />
          </Routes>
        </ConfirmProvider></ToastProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const authority = { id: 3, legalEntityId: 1, userId: 8, userName: 'Lê Văn C', documentScope: 'SALE_CONTRACT', maxAmount: 5_000_000_000, projectId: null,
  authorizationDocNo: 'UQ-01/2026', documentId: 11, validFrom: '2026-01-01', validTo: null, status: 'PENDING_APPROVAL', createdBy: 2, createdAt: '2026-01-01T00:00:00Z',
  approvedBy: null, approvedAt: null, revokedAt: null, revokeReason: null };

describe('SigningAuthoritiesPage (DataTable, maker–checker)', () => {
  afterEach(cleanup);

  it('shows the limit right-aligned in tabular figures; the maker does not get "Duyệt"', async () => {
    me(2, ['core.signingauthority.view', 'core.signingauthority.manage']);
    http.get.mockReset().mockResolvedValue([authority]);
    wrap(<SigningAuthoritiesPage />, '/app/signing-authorities');
    const table = await screen.findByRole('table', { name: 'Thẩm quyền ký' });
    const limit = await within(table).findByText('5.000.000.000 ₫');
    expect(limit.className).toContain('num');
    expect(screen.queryByRole('button', { name: 'Duyệt' })).toBeNull();
    expect(screen.getByRole('button', { name: 'Thu hồi' })).toBeTruthy();
  });

  it('a second person may approve; revoking asks for the reason in a dialog and keeps the 5-character rule', async () => {
    me(9, ['core.signingauthority.view', 'core.signingauthority.manage']);
    http.get.mockReset().mockResolvedValue([authority]);
    http.post.mockReset().mockResolvedValue({ ...authority, status: 'REVOKED' });
    wrap(<SigningAuthoritiesPage />, '/app/signing-authorities');
    expect(await screen.findByRole('button', { name: 'Duyệt' })).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Thu hồi' }));
    let dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('textbox', { name: /Lý do thu hồi/ })).toBeTruthy();
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'hết' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Thu hồi' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Thu hồi' }));
    dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Hết hạn ủy quyền' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Thu hồi' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/core/signing-authorities/3/revoke', { reason: 'Hết hạn ủy quyền' }));
  });
});

describe('ContractsPage (DataTable)', () => {
  afterEach(cleanup);
  const contract = { id: 12, contractNo: 'HĐ-0012', transactionId: 31, transactionNo: 'GD031', projectId: 4, contractValueIncVat: 3_210_000_000,
    expectedSignDate: '2026-12-30', signedDate: null, status: 'DRAFT', rowVersion: 'AAA=' };
  const summary = { total: 92, byStatus: { DRAFT: 6, CHECKING: 2, LEGAL_REVIEW: 1, PENDING_APPROVAL: 5, APPROVED: 3, SIGNED: 56, CANCELLED: 1 },
    valueIncVat: 612_480_000_000, signedValueIncVat: 500_000_000_000, settled: 18, settledValueIncVat: 90_000_000_000, createdLast30: 28, createdPrev30: 25,
    asOf: '2026-12-21T00:00:00Z' };
  const progress = { contractId: 12, transactionId: 31, contractValueIncVat: 3_210_000_000, hasSchedule: true, due: 3_210_000_000, paid: 321_000_000, waived: 0,
    outstanding: 2_889_000_000, settled: false };
  function mockApi(sum: unknown = summary) {
    http.get.mockReset().mockImplementation((path: string, params?: Record<string, unknown>) => {
      if (path === '/ctr/contracts') return Promise.resolve({ items: [contract], page: 1, pageSize: Number(params?.pageSize ?? 10), total: 1 });
      if (path === '/ctr/contracts/summary') return Promise.resolve(sum);
      if (path === '/ctr/contracts/progress') return Promise.resolve([progress]);
      if (path === '/ctr/contracts/12') return Promise.resolve(contract);
      return Promise.resolve([]);
    });
  }

  it('lists contracts with money right-aligned, pages from the server; Enter opens the side panel and "Xem chi tiết" the contract', async () => {
    me(1, ['ctr.contract.view']);
    mockApi();
    wrap(<ContractsPage />, '/app/contracts');
    const table = await screen.findByRole('table', { name: 'Hợp đồng mua bán' });
    const value = await within(table).findByText('3.210.000.000 ₫');
    expect(value.closest('td')?.className).toContain('text-right');
    expect(screen.getByRole('navigation', { name: 'Phân trang' })).toBeTruthy();
    const row = screen.getByRole('row', { name: 'HĐ-0012' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    const panel = await screen.findByTestId('contract-panel');
    expect(await within(panel).findByText('10%')).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/ctr/contracts/progress', { ids: '12' }, expect.anything());
    fireEvent.click(within(panel).getByRole('button', { name: 'Xem chi tiết' }));
    expect(await screen.findByText('Trang hợp đồng')).toBeTruthy();
  });

  it('shows KPI tiles from the summary; a tile filters exactly what it counts (Đang soạn = DRAFT + CHECKING)', async () => {
    me(1, ['ctr.contract.view']);
    mockApi();
    wrap(<ContractsPage />, '/app/contracts');
    expect(await screen.findByTestId('ctr-kpi-total')).toBeTruthy();
    await waitFor(() => expect(screen.getByTestId('ctr-kpi-total').textContent).toBe('92'));
    expect(screen.getByTestId('ctr-kpi-draft').textContent).toBe('8');
    expect(screen.getByTestId('ctr-kpi-pending').textContent).toBe('6');
    expect(screen.getByTestId('ctr-kpi-signed').textContent).toBe('56');
    expect(screen.getByTestId('ctr-kpi-settled').textContent).toBe('18');
    expect(screen.getByTestId('ctr-kpi-value').textContent).toBe('612,48 tỷ');
    expect(screen.queryByRole('tablist')).toBeNull();   // the tiles are the filter: no second row of counts
    fireEvent.click(screen.getByRole('button', { name: /Đang soạn/ }));
    await waitFor(() => expect(http.get).toHaveBeenCalledWith('/ctr/contracts', expect.objectContaining({ status: 'DRAFT,CHECKING' }), expect.anything()));
    expect(screen.getByRole('button', { name: /Đang soạn/ }).getAttribute('aria-pressed')).toBe('true');
    fireEvent.click(screen.getByRole('button', { name: /Đã tất toán/ }));
    await waitFor(() => expect(http.get).toHaveBeenCalledWith('/ctr/contracts', expect.objectContaining({ settled: 'true' }), expect.anything()));
  });

  it('a malformed summary shows placeholders, never zero', async () => {
    me(1, ['ctr.contract.view']);
    mockApi([]);
    wrap(<ContractsPage />, '/app/contracts');
    await screen.findByRole('table', { name: 'Hợp đồng mua bán' });
    expect(screen.getByTestId('ctr-kpi-total').textContent).toBe('…');
  });

  it('bulk "Trình duyệt" runs the contract check step per eligible contract with a fresh rowVersion; delete stays disabled', async () => {
    me(1, ['ctr.contract.view', 'ctr.contract.create', 'ctr.contract.check']);
    mockApi();
    http.post.mockReset().mockResolvedValue({});
    wrap(<ContractsPage />, '/app/contracts');
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Chọn hợp đồng HĐ-0012' }));
    const bar = await screen.findByTestId('contract-bulk');
    expect(within(bar).getByText('Đã chọn 1 hợp đồng')).toBeTruthy();
    expect((within(bar).getByRole('button', { name: 'Xóa' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(within(bar).getByRole('button', { name: /\(1\)/ }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/ctr/contracts/12/checks/run', { submitForReview: true, rowVersion: 'AAA=' }));
  });
});

describe('contract list helpers', () => {
  it('maps tabs and filters to list params; sort is whitelisted', () => {
    expect(contractListParams('SETTLED', {})).toMatchObject({ settled: 'true' });
    expect(contractListParams('SIGNED', { project: '4', from: '2026-01-01' })).toMatchObject({ status: 'SIGNED', projectId: 4, dateFrom: '2026-01-01' });
    expect(contractListParams('ALL', { project: 'x' }).projectId).toBeUndefined();
    expect(contractSort({ key: 'value', dir: 'desc' })).toBe('-value');
    expect(contractSort(null)).toBeUndefined();
  });
  it('progress percentage needs a schedule; tile groups map to several statuses', () => {
    expect(contractListParams('PENDING', {}).status).toBe('LEGAL_REVIEW,PENDING_APPROVAL');
    expect(contractListParams('CANCELLED', {}).status).toBe('CANCELLED');
    const p = { contractId: 1, transactionId: 1, contractValueIncVat: 0, hasSchedule: true, due: 300, paid: 100, waived: 0, outstanding: 200, settled: false };
    expect(paidPct(p)).toBe(33.3);
    expect(paidPct({ ...p, hasSchedule: false })).toBeNull();
    expect(paidPct({ ...p, due: 0 })).toBeNull();
  });
});
