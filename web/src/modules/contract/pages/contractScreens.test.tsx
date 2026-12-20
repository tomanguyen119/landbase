import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { ContractsPage } from './ContractsPage';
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
  it('lists contracts with money right-aligned, pages from the server and opens a contract with Enter', async () => {
    me(1, ['ctr.contract.view']);
    const contract = { id: 12, contractNo: 'HĐ-0012', transactionId: 31, transactionNo: 'GD031', contractValueIncVat: 3_210_000_000, expectedSignDate: '2026-12-30',
      signedDate: null, status: 'DRAFT' };
    http.get.mockReset().mockImplementation((path: string) => Promise.resolve(path === '/ctr/contracts'
      ? { items: [contract], page: 1, pageSize: 50, total: 1 } : []));
    wrap(<ContractsPage />, '/app/contracts');
    const table = await screen.findByRole('table', { name: 'Hợp đồng mua bán' });
    const value = await within(table).findByText('3.210.000.000 ₫');
    expect(value.className).toContain('text-right');
    expect(screen.getByRole('navigation', { name: 'Phân trang' })).toBeTruthy();
    const row = screen.getByRole('row', { name: 'HĐ-0012' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('Trang hợp đồng')).toBeTruthy();
  });
});
