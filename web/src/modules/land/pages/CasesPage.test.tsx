import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { CasesPage } from './CasesPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const cases = [
  { id: 9, caseNo: 'PA-01', title: 'Phương án A', projectId: null, totalInvestment: 1_200_000_000_000, expectedRevenue: 2e12, expectedProfit: 300_000_000_000, irrPct: 14.5,
    paybackMonths: 48, assumptions: null, feasibilityDocumentId: 5, status: 'DRAFT', createdBy: 1, statusReason: null, rowVersion: '4', parcels: [] },
  { id: 10, caseNo: 'PA-02', title: 'Phương án B', projectId: null, totalInvestment: 1e9, expectedRevenue: 2e9, expectedProfit: 1e9, irrPct: null,
    paybackMonths: null, assumptions: null, feasibilityDocumentId: null, status: 'APPROVED', createdBy: 1, statusReason: null, rowVersion: '5', parcels: [] },
];
const me = (permissions: string[]) =>
  useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });

function renderPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><MemoryRouter initialEntries={['/app/ivm/cases']}><ToastProvider><ConfirmProvider>
      <Routes><Route path="/app/ivm/cases" element={<CasesPage />} /><Route path="/app/ivm/cases/:id/analytics" element={<p>analytics page</p>} /></Routes>
    </ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>,
  );
}

describe('CasesPage (wave 2 design system)', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/ivm/cases') return cases;
      throw new Error(`unexpected ${path}`);
    });
    http.post.mockReset().mockImplementation(async () => ({}));
  });

  it('lists cases in a data table with money right-aligned and status badges; no manage buttons without ivm.case.manage', async () => {
    me(['ivm.case.view']);
    renderPage();
    const table = await screen.findByRole('table', { name: 'Phương án đầu tư' });
    const money = await within(table).findByText('1.200.000.000.000 ₫');
    expect(money.closest('td')!.className).toMatch(/text-right/);
    expect(within(table).getByText('Nháp')).toBeTruthy();
    expect(within(table).getByText('Đã duyệt')).toBeTruthy();
    expect(within(table).queryByRole('button', { name: 'Trình duyệt' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Lập phương án' })).toBeNull();
  });

  it('cancel asks for a reason in a dialog (required) and sends it', async () => {
    me(['ivm.case.view', 'ivm.case.manage']);
    renderPage();
    const table = await screen.findByRole('table', { name: 'Phương án đầu tư' });
    fireEvent.click(await within(table).findByRole('button', { name: 'Hủy' }));
    const dialog = await screen.findByRole('dialog', { name: 'Hủy phương án PA-01' });
    const ok = within(dialog).getAllByRole('button', { name: 'Hủy' }).find((b) => b.className.includes('danger')) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Không còn phù hợp' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/ivm/cases/9/cancel', { rowVersion: '4', reason: 'Không còn phù hợp' }));
  });

  it('opens the analytics of a case from the keyboard', async () => {
    me(['ivm.case.view']);
    renderPage();
    const row = await screen.findByRole('row', { name: 'Mở phân tích đầu tư PA-02' });
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('analytics page')).toBeTruthy();
  });
});
