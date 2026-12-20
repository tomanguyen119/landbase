import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { AgencyPage } from './AgencyPage';
import { CommissionPage } from './CommissionPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));
afterEach(cleanup);

const partner = { id: 7, partnerCode: 'DL07', partnerName: 'Công ty Đất Xanh Miền Nam', taxCode: '0301234567', address: '12 Lê Lợi, Q.1',
  representative: 'Lê Văn Cường', contactPhone: '0281234567', contactEmail: 'lienhe@example.vn', status: 'ACTIVE', activatedBy: 2,
  activatedAt: '2026-11-01T03:00:00Z', statusReason: null, createdBy: 3, createdAt: '2026-10-01T03:00:00Z', activeContracts: 2, rowVersion: 'P1' };
const policy = { id: 4, legalEntityId: 1, policyCode: 'CS-01', policyName: 'Chính sách chuẩn', versionNo: 2, effectiveFrom: '2026-01-01', effectiveTo: null,
  priority: 10, scope: {}, rules: { base: 'NET_PRICE_EX_VAT', components: [], rounding: { mode: 'DOWN', unit: 1000 } }, stages: [], clawbackMode: 'REVERSE_UNEARNED',
  description: null, status: 'ACTIVE', submittedBy: 3, approvedBy: 2, approvedAt: '2026-01-01T03:00:00Z', retiredAt: null, retireReason: null, rowVersion: 'C1' };

function renderAt(path: string, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <ToastProvider><ConfirmProvider>
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route path="/app/agency" element={<AgencyPage />} />
            <Route path="/app/agency-commission" element={<CommissionPage />} />
          </Routes>
        </MemoryRouter>
      </ConfirmProvider></ToastProvider>
    </QueryClientProvider>,
  );
}

describe('AgencyPage (wave 2)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/agy/partners') return { items: [partner], page: 1, pageSize: 50, total: 1 };
      if (path === '/agy/contracts') return { items: [], page: 1, pageSize: 50, total: 0 };
      return [];
    });
    http.post.mockReset().mockResolvedValue({ ...partner, status: 'SUSPENDED' });
  });

  it('lists partners with avatar initials and opens a contact card with the keyboard', async () => {
    renderAt('/app/agency', ['agy.partner.view', 'agy.contract.view']);
    const row = await screen.findByRole('row', { name: 'DL07 · Công ty Đất Xanh Miền Nam' });
    expect(within(row).getByRole('img', { name: 'Công ty Đất Xanh Miền Nam' }).textContent).toBe('CN');
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: 'Công ty Đất Xanh Miền Nam' });
    const card = within(drawer).getByRole('region', { name: 'Công ty Đất Xanh Miền Nam' });
    expect(within(card).getByText('Lê Văn Cường')).toBeTruthy();
    expect(within(card).getByRole('link', { name: '0281234567' }).getAttribute('href')).toBe('tel:0281234567');
    // Lifecycle steps only for agy.partner.activate.
    expect(within(drawer).queryByRole('button', { name: 'Tạm ngưng' })).toBeNull();
    expect(within(drawer).getByRole('button', { name: 'Hồ sơ thuế' })).toBeTruthy();
  });

  it('suspending asks the reason in a dialog and sends it with the row version', async () => {
    renderAt('/app/agency', ['agy.partner.view', 'agy.partner.activate']);
    fireEvent.click(await screen.findByRole('row', { name: 'DL07 · Công ty Đất Xanh Miền Nam' }));
    const drawer = await screen.findByRole('dialog', { name: 'Công ty Đất Xanh Miền Nam' });
    fireEvent.click(within(drawer).getByRole('button', { name: 'Tạm ngưng' }));
    const ask = await screen.findByRole('dialog', { name: 'Tạm ngưng · DL07' });
    fireEvent.change(within(ask).getByRole('textbox'), { target: { value: 'Vi phạm quy chế bán hàng' } });
    fireEvent.click(within(ask).getByRole('button', { name: 'Tạm ngưng' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/agy/partners/7/suspend', { rowVersion: 'P1', reason: 'Vi phạm quy chế bán hàng' }));
  });
});

describe('CommissionPage (wave 2)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path.endsWith('/policies')) return [policy];
      return [];
    });
    http.post.mockReset().mockResolvedValue({ ...policy, status: 'RETIRED' });
  });

  it('uses accessible tabs and a DataTable for policies', async () => {
    renderAt('/app/agency-commission', ['agy.commission.view']);
    const tabs = screen.getByRole('tablist', { name: 'Hoa hồng đại lý' });
    expect(within(tabs).getByRole('tab', { selected: true }).textContent).toContain('Chính sách');
    const table = await screen.findByRole('table', { name: 'Chính sách hoa hồng' });
    await within(table).findByText('Chính sách chuẩn');
    expect(within(table).queryByRole('button', { name: 'Ngừng áp dụng' })).toBeNull();
  });

  it('retiring a policy (approver only) asks for a reason; an empty reason sends nothing', async () => {
    renderAt('/app/agency-commission', ['agy.commission.view', 'agy.commission.policy.approve']);
    fireEvent.click(await screen.findByRole('button', { name: 'Ngừng áp dụng' }));
    const ask = await screen.findByRole('dialog', { name: 'Ngừng áp dụng · CS-01 v2' });
    const ok = within(ask).getByRole('button', { name: 'Ngừng áp dụng' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(ask).getByRole('textbox'), { target: { value: 'Thay bằng chính sách quý 1' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith(expect.stringContaining('/policies/4/retire'),
      expect.objectContaining({ rowVersion: 'C1', reason: 'Thay bằng chính sách quý 1' })));
  });
});
