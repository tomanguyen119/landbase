import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { CashFlowPage } from '../pages/CashFlowPage';
import { TargetsPage } from './TargetsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const plan = { id: 5, legalEntityId: 1, planCode: 'KH-2027', versionNo: 1, title: 'Kế hoạch 2027', periodType: 'MONTH', note: null, status: 'PENDING_APPROVAL',
  createdBy: 1, statusReason: null, rowVersion: '9', lineCount: 3, lines: [] };
const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });
const wrap = (ui: React.ReactNode) => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><ConfirmProvider>{ui}</ConfirmProvider></QueryClientProvider>);

describe('TargetsPage (wave 2)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/rpt/targets/plans') return [plan];
      if (path === '/rpt/targets/plans/5') return plan;
      if (path === '/rpt/targets/metrics') return [];
      return { items: [] };
    });
    http.post.mockReset().mockResolvedValue({ ...plan, status: 'CANCELLED' });
  });
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('lists plans in a DataTable with a status badge and opens a plan from the keyboard', async () => {
    me(['rpt.target.view', 'rpt.target.manage']);
    wrap(<TargetsPage />);
    await screen.findByText('Kế hoạch 2027');
    const table = screen.getByRole('table', { name: 'Kế hoạch chỉ tiêu' });
    expect(within(table).getByRole('columnheader', { name: 'Mã kế hoạch' })).toBeTruthy();
    expect(within(table).getByText('Chờ duyệt')).toBeTruthy();
    const row = within(table).getByText('Kế hoạch 2027').closest('tr')!;
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByRole('heading', { name: 'KH-2027 v1' })).toBeTruthy();
  });

  it('asks the cancel reason in a dialog (required) and sends it', async () => {
    me(['rpt.target.view', 'rpt.target.manage']);
    wrap(<TargetsPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Hủy' }));
    const dialog = await screen.findByRole('dialog');
    const confirm = within(dialog).getAllByRole('button', { name: 'Hủy' }).at(-1)!;
    expect(confirm).toHaveProperty('disabled', true);
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Đổi kế hoạch kinh doanh' } });
    fireEvent.click(confirm);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/rpt/targets/plans/5/cancel', { rowVersion: '9', reason: 'Đổi kế hoạch kinh doanh' }));
  });
});

describe('CashFlowPage (wave 2)', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });
  it('shows the months in a DataTable with the overdue row first and right-aligned money', async () => {
    http.get.mockReset().mockImplementation(async (path: string) => path === '/rpt/cash-flow'
      ? { asOf: '2026-12-20', projectId: null, overdueInflow: 5_000_000, overdueOutflow: null, inflowVisible: true, outflowVisible: true,
        months: [{ month: '2027-01', expectedInflow: 1_000_000, committedOutflow: 3_000_000, net: -2_000_000 }] }
      : { items: [] });
    me(['rpt.dashboard.view']);
    wrap(<CashFlowPage />);
    await screen.findAllByText('T1/2027');
    const table = screen.getByRole('table', { name: 'Dòng tiền dự kiến' });
    const rows = within(table).getAllByRole('row');
    expect(rows[1]!.textContent).toContain('Quá hạn');
    expect(rows[2]!.textContent).toContain('T1/2027');
    const [net, cumulative] = within(rows[2]!).getAllByText('-2.000.000');
    expect(cumulative).toBeTruthy();
    expect(net!.className).toContain('text-danger-fg');
    expect(screen.getByRole('region', { name: 'Thu dự kiến và chi đã cam kết theo tháng' })).toBeTruthy();
  });
});
