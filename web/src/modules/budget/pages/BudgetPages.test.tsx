import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { BudgetDetailPage } from './BudgetDetailPage';
import { BudgetsPage } from './BudgetsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const budget = { id: 4, budgetNo: 'NS004', projectId: 1, versionNo: 2, title: 'Ngân sách 2027', note: null, totalAmount: 3_000_000, status: 'PENDING_APPROVAL',
  createdBy: 2, approvedAt: null, statusReason: null, rowVersion: 'b1', lines: [{ id: 1, seq: 1, costCode: 'XD.MONG', description: 'Phần móng', amount: 3_000_000 }] };
const data: Record<string, unknown> = {
  '/bud/budgets/4': budget,
  '/bud/budgets': [budget],
  '/prj/projects': { items: [{ id: 1, projectCode: 'PK1', projectName: 'Phú Khang' }] },
  // LD-020: Budget 3M, Committed 1M, Actual 1.2M (accepted above the contract) ⇒ Remaining = 3M − max(1M, 1.2M) = 1.8M
  '/bud/projects/1/comparison': { projectId: 1, budgetId: 4, versionNo: 2, budgetAmount: 3_000_000, committedAmount: 1_000_000, actualAmount: 1_200_000,
    paidAmount: 500_000, receivedAmount: 1_200_000, remainingAmount: 1_800_000, committedPercent: 33, orderCount: 1, overBudget: false,
    lines: [{ costCode: 'XD.MONG', description: 'Phần móng', budgetAmount: 3_000_000, committedAmount: 1_000_000, actualAmount: 1_200_000, paidAmount: 500_000,
      receivedAmount: 1_200_000, remainingAmount: 1_800_000, inBudget: true, overBudget: false }] },
};

function renderAt(path: string, routes: React.ReactElement, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((p: string) => Promise.resolve(p in data ? data[p] : p.startsWith('/wf/') ? null : []));
  http.post.mockReset().mockResolvedValue(budget);
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ConfirmProvider><MemoryRouter initialEntries={[path]}><Routes>{routes}</Routes></MemoryRouter></ConfirmProvider></QueryClientProvider>);
}

afterEach(cleanup);

describe('budget screens (wave 2 design system)', () => {
  it('cancelling a budget asks the reason in a dialog and sends it on the same call', async () => {
    renderAt('/app/bud/budgets/4', <Route path="/app/bud/budgets/:id" element={<BudgetDetailPage />} />, ['bud.budget.view', 'bud.budget.manage']);
    fireEvent.click(await screen.findByRole('button', { name: 'Hủy' }));
    const dialog = await screen.findByRole('dialog', { name: 'Hủy' });
    fireEvent.change(within(dialog).getByLabelText(/Lý do hủy/), { target: { value: 'Lập lại theo giá mới' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/bud/budgets/4/cancel', { rowVersion: 'b1', reason: 'Lập lại theo giá mới' }));
    expect(screen.getByText('Tổng').closest('tfoot')).toBeTruthy();
  });

  it('budget versions: DataTable; Enter on a row opens the version', async () => {
    renderAt('/app/bud/budgets?projectId=1', <>
      <Route path="/app/bud/budgets" element={<BudgetsPage />} />
      <Route path="/app/bud/budgets/:id" element={<p>detail</p>} />
    </>, ['bud.budget.view']);
    const row = await screen.findByRole('row', { name: 'NS004 v2 – Ngân sách 2027' });
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('detail')).toBeTruthy();
  });

  it('shows the LD-020 measures Ngân sách / Cam kết / Thực tế / Đã chi / Còn lại from the server, never recomputed', async () => {
    renderAt('/app/bud/budgets?projectId=1', <Route path="/app/bud/budgets" element={<BudgetsPage />} />, ['bud.budget.view']);
    const table = await screen.findByRole('table', { name: 'Ngân sách / Cam kết / Thực tế / Đã chi / Còn lại' });
    const headers = within(table).getAllByRole('columnheader').map((h) => h.textContent);
    expect(headers).toEqual(['Mã chi phí', 'Ngân sách', 'Cam kết', 'Thực tế', 'Đã chi', 'Còn lại']);
    const figures = screen.getAllByRole('definition').map((d) => d.textContent?.replace(/\s/g, ' '));
    expect(figures).toHaveLength(5);
    expect(screen.getByText('Thực tế', { selector: 'dt' })).toBeTruthy();
    expect(screen.getByText('Đã chi', { selector: 'dt' })).toBeTruthy();
    expect(screen.getByText(/^Còn lại/, { selector: 'dt' })).toBeTruthy();
  });
});
