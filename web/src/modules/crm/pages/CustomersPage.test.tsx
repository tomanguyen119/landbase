import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useParams } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { CustomersPage } from './CustomersPage';
import { LeadsPage } from './LeadsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const customer = { id: 5, customerCode: 'KH0005', customerType: 'INDIVIDUAL', fullName: 'Nguyễn Văn An', phoneMasked: '09******12', idNumberMasked: '0****9',
  segmentCode: null, status: 'ACTIVE', createdAt: '2026-12-01T03:00:00Z', tags: [] };
const lead = { id: 9, leadCode: 'LD0009', legalEntityId: 1, projectId: null, fullName: 'Trần Thị Bình', phoneMasked: '09******34', emailMasked: null,
  sourceChannel: 'WEBSITE', status: 'NEW', assignedUserId: null, firstContactDueAt: '2026-12-02T03:00:00Z', isOverdue: true, createdAt: '2026-12-01T03:00:00Z' };

afterEach(cleanup);

function Detail() { return <p>detail {useParams().id}</p>; }
function renderAt(path: string, el: JSX.Element, permissions: string[] = []) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/app/customers" element={el} />
          <Route path="/app/leads" element={el} />
          <Route path="/app/customers/:id" element={<Detail />} />
          <Route path="/app/leads/:id" element={<Detail />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('CustomersPage (wave 2 design system)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/crm/customers') return { items: [customer], page: 1, pageSize: 50, total: 1 };
      return [];
    });
  });

  it('lists customers in a DataTable with avatar initials and masked values, same query as before', async () => {
    renderAt('/app/customers', <CustomersPage />, ['crm.customer.view', 'crm.customer.create']);
    await screen.findByRole('row', { name: 'KH0005 · Nguyễn Văn An' });
    const table = screen.getByRole('table', { name: 'Khách hàng' });
    for (const h of ['Mã KH', 'Họ tên', 'Điện thoại', 'Số giấy tờ', 'Trạng thái', 'Ngày tạo']) expect(within(table).getByRole('columnheader', { name: h })).toBeTruthy();
    expect(within(table).getByRole('img', { name: 'Nguyễn Văn An' }).textContent).toBe('NA');
    expect(within(table).getByText('09******12')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Thêm khách hàng' })).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/crm/customers', expect.objectContaining({ page: 1, pageSize: 50 }), expect.anything());
  });

  it('opens a customer from the keyboard (Enter on the row)', async () => {
    renderAt('/app/customers', <CustomersPage />, ['crm.customer.view']);
    const row = await screen.findByRole('row', { name: 'KH0005 · Nguyễn Văn An' });
    row.focus();
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('detail 5')).toBeTruthy();
  });

  it('sends the phone search exactly as typed, back on page 1', async () => {
    renderAt('/app/customers', <CustomersPage />, ['crm.customer.view']);
    await screen.findByRole('table');
    fireEvent.change(screen.getByRole('searchbox', { name: 'SĐT (khớp chính xác)' }), { target: { value: '0912345612' } });
    await waitFor(() => expect(http.get).toHaveBeenLastCalledWith('/crm/customers', expect.objectContaining({ phone: '0912345612', page: 1 }), expect.anything()));
  });
});

describe('LeadsPage (wave 2 design system)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/crm/leads') return { items: [lead], page: 1, pageSize: 50, total: 1 };
      if (path === '/crm/leads/9') return { ...lead, customerId: null, interest: null, note: null, statusReason: null, duplicateOfLeadId: null, assignedAt: null,
        firstContactedAt: null, externalSource: null, externalRef: null, rowVersion: 'AA', activities: [], lostReasonCode: null };
      return [];
    });
  });

  it('shows leads in a DataTable with the overdue badge and opens the shared drawer with Enter', async () => {
    renderAt('/app/leads', <LeadsPage />, ['crm.lead.view']);
    await screen.findByRole('row', { name: 'LD0009 · Trần Thị Bình' });
    const table = screen.getByRole('table', { name: 'Khách tiềm năng' });
    expect(within(table).getByRole('columnheader', { name: 'Hạn liên hệ đầu' })).toBeTruthy();
    expect(within(table).getByText('quá hạn')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Thêm lead' })).toBeNull();
    const row = screen.getByRole('row', { name: 'LD0009 · Trần Thị Bình' });
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: 'Chi tiết khách tiềm năng' });
    expect(await within(drawer).findByText('Trần Thị Bình')).toBeTruthy();
    fireEvent.click(within(drawer).getByRole('link', { name: /Mở trang chi tiết/ }));
    expect(await screen.findByText('detail 9')).toBeTruthy();
  });

  it('filters by status through the same list parameter', async () => {
    renderAt('/app/leads', <LeadsPage />, ['crm.lead.view']);
    await screen.findByRole('table');
    fireEvent.change(screen.getByLabelText('Trạng thái'), { target: { value: 'QUALIFIED' } });
    await waitFor(() => expect(http.get).toHaveBeenLastCalledWith('/crm/leads', expect.objectContaining({ status: 'QUALIFIED', page: 1 }), expect.anything()));
  });
});
