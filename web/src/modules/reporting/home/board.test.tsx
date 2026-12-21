import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { closedMonths, ExecutiveBoard } from './ExecutiveBoard';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http, API_BASE: '/api/v1', refreshAccessToken: vi.fn() }));

type Body = { widget: { query: { dataset: string; dimensions: string[] } }; from?: string; to?: string };
const money = (key: string) => ({ key, label: key, type: 'MONEY', kind: 'MEASURE' });
function preview(body: Body) {
  const q = body.widget.query;
  const dim = q.dimensions[0];
  const columns = dim ? [{ key: dim, label: dim, type: dim.endsWith('Month') ? 'MONTH' : 'TEXT', kind: 'DIMENSION' }, money('m')] : [money('m')];
  const rows = !dim ? [[17_400_000_000]] : dim.endsWith('Month') ? [['2026-10', 100_000_000_000], ['2026-11', 133_000_000_000]] : [['A', 5]];
  return { result: { dataset: q.dataset, columns, rows, rowCount: rows.length, truncated: false, limit: 1000, pivot: null, labels: null },
    visual: { x: dim ?? null, series: null, measures: ['m'], orientation: 'VERTICAL', stacked: false, area: false, donut: false, goodWhen: 'UP', dateColumn: null },
    appliedFilters: [], ignoredFilters: [], comparison: null, target: null };
}

let home: number | null = null;
let datasets = ['CONTRACTS', 'RECEIPTS', 'INSTALLMENTS', 'INVENTORY'];
function get(path: string) {
  if (path === '/rpt/dashboards/home') return { dashboardId: home };
  if (path === '/rpt/studio/datasets') return datasets.map((code) => ({ code, name: code, columns: [] }));
  if (path === '/rpt/dashboards/7') return { id: 7, name: 'Bảng của tôi', widgets: [] };
  if (path === '/prj/projects') return { total: 0, items: [] };
  if (path === '/core/me/legal-entities' || path === '/bud/budgets') return [];
  throw new Error(`unexpected ${path}`);
}

const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });
const renderBoard = () => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter><ExecutiveBoard /></MemoryRouter>
  </QueryClientProvider>);

describe('closedMonths', () => {
  it('is the 12 months that ended before the running one', () => {
    expect(closedMonths(new Date(2026, 11, 21))).toEqual({ from: '2025-12-01', to: '2026-11-30' });
    expect(closedMonths(new Date(2027, 0, 3), 3)).toEqual({ from: '2026-10-01', to: '2026-12-31' });
  });
});

describe('ExecutiveBoard (home top section)', () => {
  beforeEach(() => {
    home = null;
    datasets = ['CONTRACTS', 'RECEIPTS', 'INSTALLMENTS', 'INVENTORY'];
    http.get.mockReset().mockImplementation(async (path: string) => get(path));
    http.post.mockReset().mockImplementation(async (_path: string, body: Body) => preview(body));
  });
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('shows the built-in board from the preview endpoint: KPI with month-on-month delta, closed-month period', async () => {
    me(['rpt.report.view']);
    renderBoard();
    expect(await screen.findByRole('heading', { name: 'Điều hành kinh doanh' })).toBeTruthy();
    expect(await screen.findByText('Giá trị HĐ ký trong tháng')).toBeTruthy();
    expect((await screen.findAllByText('+33 %')).length).toBeGreaterThan(0); // 133 vs 100 tỷ, from the server's rows
    expect(screen.getByRole('link', { name: /Mở dashboard/ }).getAttribute('href')).toBe('/app/dashboards');
    const bodies = http.post.mock.calls.map((c) => c[1] as Body);
    expect(http.post.mock.calls.every((c) => c[0] === '/rpt/dashboards/preview')).toBe(true);
    const signed = bodies.find((b) => b.widget.query.dataset === 'CONTRACTS')!;
    expect(signed.to).toBe(closedMonths().to);
    expect(bodies.find((b) => b.widget.query.dataset === 'INSTALLMENTS')!.to).toBeUndefined(); // outstanding = as of now
  });

  it('leaves out widgets whose dataset the viewer may not read', async () => {
    me(['rpt.report.view']);
    datasets = ['INVENTORY'];
    renderBoard();
    expect(await screen.findByText('Giỏ hàng theo trạng thái')).toBeTruthy();
    expect(screen.queryByText('Giá trị HĐ ký trong tháng')).toBeNull();
    expect(http.post.mock.calls.map((c) => (c[1] as Body).widget.query.dataset)).toEqual(['INVENTORY']);
  });

  it('shows the dashboard the viewer chose as home instead of the built-in board', async () => {
    me(['rpt.report.view']);
    home = 7;
    renderBoard();
    expect(await screen.findByRole('heading', { name: 'Bảng của tôi' })).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'Điều hành kinh doanh' })).toBeNull();
  });

  it('renders nothing and calls nothing without rpt.report.view', () => {
    me([]);
    const { container } = renderBoard();
    expect(container.textContent).toBe('');
    expect(http.get).not.toHaveBeenCalled();
  });
});
