import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { InvestmentAnalyticsPage } from './InvestmentAnalyticsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const cashflow = { caseId: 9, status: 'DRAFT', periodUnit: 'YEAR', startDate: '2026-01-01', discountRatePct: 10, financeRatePct: null, reinvestRatePct: null,
  unitsTotal: null, revision: 2, rowVersion: '7', costCodes: [], unbudgetedCodes: ['XD'],
  lines: [{ scenario: 'BASE', periodNo: 0, direction: 'OUTFLOW', categoryCode: 'XD', description: null, amount: 1000 },
    { scenario: 'BASE', periodNo: 1, direction: 'INFLOW', categoryCode: 'BAN', description: null, amount: 1500 }] };

function renderPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><MemoryRouter initialEntries={['/app/ivm/cases/9/analytics']}><ToastProvider><ConfirmProvider>
      <Routes><Route path="/app/ivm/cases/:id/analytics" element={<InvestmentAnalyticsPage />} /></Routes>
    </ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>,
  );
}

describe('InvestmentAnalyticsPage (wave 2 design system)', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });
  beforeEach(() => {
    useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions: ['ivm.case.view', 'ivm.case.manage'], stepUpUntil: null } });
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/ivm/cases/9/cashflow') return cashflow;
      if (path === '/ivm/cases/9/analytics') return { caseId: 9, caseNo: 'PA-01', title: 'Phương án A', status: 'DRAFT', revision: 2, latest: null, approved: null, history: [] };
      throw new Error(`unexpected ${path}`);
    });
  });

  it('uses design-system tabs for scenarios and the reason dialog (not window.prompt) to add a row', async () => {
    const native = vi.spyOn(window, 'prompt');
    renderPage();
    await screen.findByRole('heading', { name: 'PA-01 – Phương án A' });
    const tabs = screen.getByRole('tablist', { name: 'Kịch bản dòng tiền' });
    expect(within(tabs).getByRole('tab', { name: 'Cơ sở' }).getAttribute('aria-selected')).toBe('true');
    expect(screen.getByText('Chưa có kết quả tính.')).toBeTruthy();
    expect(screen.getAllByText('Mã chưa có trong ngân sách (chỉ cảnh báo)').length).toBeGreaterThan(0);
    fireEvent.click(screen.getByRole('button', { name: 'Thêm dòng thu' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm dòng thu' });
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'thue' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Thêm dòng' }));
    // Pre-existing behaviour kept: a new row without amounts is dropped from the lines (fromGrid keeps amounts > 0); the schedule is marked unsaved.
    expect(await screen.findByText('Lưu dòng tiền trước khi tính.')).toBeTruthy();
    fireEvent.click(within(tabs).getByRole('tab', { name: 'Bi quan' }));
    expect(screen.getByText('Chưa có dòng tiền cho kịch bản này.')).toBeTruthy();
    expect(native).not.toHaveBeenCalled();
    native.mockRestore();
  });
});
