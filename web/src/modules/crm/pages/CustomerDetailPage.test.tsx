import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { CustomerDetailPage } from './CustomerDetailPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));
afterEach(cleanup);

const customer = {
  id: 5, customerCode: 'KH0005', customerType: 'INDIVIDUAL', fullName: 'Nguyễn Văn An', dateOfBirthMasked: '**/**/1990', gender: 'M', nationalityCode: 'VN',
  isForeigner: false, taxCode: null, ownerUserId: null, segmentCode: null, sourceChannel: null, status: 'ACTIVE', legalEntityIds: [1],
  identities: [{ id: 21, idType: 'CCCD', idNumberMasked: '0****9', issuedDate: null, issuedPlace: null, expiryDate: null, isPrimary: true, verifiedAt: null }],
  contactPoints: [{ id: 31, channel: 'PHONE', addressType: null, valueMasked: '09******12', isPrimary: true, isVerified: false, isActive: true }],
  createdAt: '2026-12-01T03:00:00Z', rowVersion: 'AA', tags: [],
};
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: 20, total: items.length });

function renderPage(permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <ToastProvider><ConfirmProvider>
        <MemoryRouter initialEntries={['/app/customers/5']}>
          <Routes><Route path="/app/customers/:id" element={<CustomerDetailPage />} /></Routes>
        </MemoryRouter>
      </ConfirmProvider></ToastProvider>
    </QueryClientProvider>,
  );
}

describe('CustomerDetailPage (wave 2)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/crm/customers/5') return customer;
      if (path.startsWith('/core/custom-fields/values/')) return { fields: [] };
      if (path === '/sal/transactions') return paged([{ id: 41, transactionNo: 'GD0041', propertyCode: 'A-1201', status: 'DEPOSITED', isActive: true, createdAt: '2026-12-02T03:00:00Z' }]);
      if (path === '/ctr/contracts') return paged([{ id: 51, contractNo: 'HD0051', transactionId: 41, transactionNo: 'GD0041', status: 'SIGNED', contractValueIncVat: 2_000_000_000, signedDate: '2026-12-05' }]);
      if (path === '/cs/tickets') return paged([{ id: 61, ticketNo: 'TK0061', subject: 'Hỏi tiến độ', category: 'INFO', status: 'OPEN', createdAt: '2026-12-06T03:00:00Z', responseOverdue: false, resolutionOverdue: false }]);
      return [];
    });
    http.post.mockReset().mockResolvedValue({ items: [{ kind: 'CONTACT_POINT', id: 31, value: '0912345612' }], revealedAt: '2026-12-20T03:00:00Z', revealId: 1 });
  });

  it('shows a contact card with avatar initials and masked values', async () => {
    renderPage(['crm.customer.view']);
    const card = await screen.findByRole('region', { name: 'Nguyễn Văn An' });
    expect(within(card).getByRole('img', { name: 'Nguyễn Văn An' }).textContent).toBe('NA');
    expect(within(card).getByText('09******12')).toBeTruthy();
    // No reveal without crm.customer.contact.view.
    expect(within(card).queryByRole('button', { name: 'Xem' })).toBeNull();
  });

  it('reveals a contact point with a reason through the same audited call', async () => {
    renderPage(['crm.customer.view', 'crm.customer.contact.view']);
    const card = await screen.findByRole('region', { name: 'Nguyễn Văn An' });
    fireEvent.click(within(card).getByRole('button', { name: 'Xem' }));
    const dialog = await screen.findByRole('dialog', { name: 'Xem dữ liệu đầy đủ' });
    const submit = within(dialog).getByRole('button', { name: 'Xem' }) as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    fireEvent.change(within(dialog).getByLabelText(/Lý do xem/), { target: { value: 'Gọi xác nhận lịch ký' } });
    fireEvent.click(submit);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/crm/customers/5/pii/reveal',
      { items: [{ kind: 'CONTACT_POINT', id: 31 }], reason: 'Gọi xác nhận lịch ký' }));
    expect((await screen.findAllByText('0912345612')).length).toBeGreaterThan(0);
  });

  it('relationships show only what the existing list APIs return, as links', async () => {
    renderPage(['crm.customer.view', 'sal.transaction.view', 'ctr.contract.view', 'cs.ticket.view']);
    fireEvent.click(await screen.findByRole('tab', { name: 'Quan hệ' }));
    expect((await screen.findByRole('link', { name: 'GD0041' })).getAttribute('href')).toBe('/app/transactions/41');
    expect((await screen.findByRole('link', { name: 'HD0051' })).getAttribute('href')).toBe('/app/contracts/51');
    expect((await screen.findByRole('link', { name: 'TK0061' })).getAttribute('href')).toBe('/app/tickets/61');
    expect(http.get).toHaveBeenCalledWith('/sal/transactions', { customerId: 5, pageSize: 20 }, expect.anything());
    expect(http.get).toHaveBeenCalledWith('/ctr/contracts', { transactionId: 41, pageSize: 50 }, expect.anything());
    expect(http.get).toHaveBeenCalledWith('/cs/tickets', { customerId: 5, pageSize: 20 }, expect.anything());
  });

  it('asks no relationship API the user may not see', async () => {
    renderPage(['crm.customer.view']);
    fireEvent.click(await screen.findByRole('tab', { name: 'Quan hệ' }));
    expect((await screen.findAllByText('Bạn không có quyền xem mục này.')).length).toBe(3);
    const paths = http.get.mock.calls.map((c) => c[0]);
    expect(paths).not.toContain('/sal/transactions');
    expect(paths).not.toContain('/ctr/contracts');
    expect(paths).not.toContain('/cs/tickets');
  });
});
