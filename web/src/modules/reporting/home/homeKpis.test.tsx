import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { sumGates } from './api';
import { ExecutiveOverview } from './ExecutiveOverview';
import { DEFAULT_KPIS, EXTRA_PERMISSION, HOME_KPI_SETS, homeKpiSet, homeProfile } from './homeKpis';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

/** Dashboard codes DashboardService serves today (src/Modules/Reporting/.../DashboardService.cs) – a set may only use these. */
const SERVED = ['INV_UNITS_TOTAL', 'INV_UNITS_AVAILABLE', 'INV_UNITS_IN_PROCESS', 'INV_UNITS_SOLD', 'INV_UNITS_PAYMENT_OVERDUE', 'SAL_HOLDS_CREATED',
  'SAL_DEPOSITS', 'SAL_HOLD_TO_DEPOSIT_RATE', 'SAL_CANCELLATIONS', 'SAL_UNITS_SOLD', 'SAL_CONTRACT_VALUE', 'CTR_PENDING_SIGN_COUNT', 'CRM_LEADS_NEW',
  'CRM_LEADS_UNCONTACTED', 'COL_CASH_IN', 'COL_CASH_IN_TOTAL', 'COL_DUE', 'COL_OVERDUE', 'COL_OVERDUE_RATIO', 'HDO_UNITS_DUE', 'HDO_HANDED_OVER',
  'HDO_OPEN_DEFECTS'];

describe('LD-055 KPI set by enterprise type', () => {
  it('maps the primary enterprise type to a set; every other type keeps the default', () => {
    expect(homeProfile('DEVELOPER')).toBe('DEVELOPER');
    expect(homeProfile('PROJECT_DEVELOPMENT')).toBe('DEVELOPER');
    for (const t of ['DISTRIBUTOR', 'EXCHANGE', 'BROKERAGE'] as const) expect(homeProfile(t)).toBe('DISTRIBUTION');
    expect(homeProfile('ASSET_MANAGEMENT')).toBe('ASSET');
    expect(homeProfile('LEASING')).toBe('ASSET');
    for (const t of ['INVESTMENT', 'CONGLOMERATE', 'URBAN_INDUSTRIAL_PARK', null, undefined] as const) expect(homeProfile(t)).toBe('DEFAULT');
    expect(HOME_KPI_SETS.DEFAULT.kpis).toEqual(['SAL_CONTRACT_VALUE', 'COL_CASH_IN', 'COL_OVERDUE', 'INV_UNITS_AVAILABLE']);
  });

  it('uses only KPI codes the dashboard serves, and no lease KPI', () => {
    for (const set of Object.values(HOME_KPI_SETS)) for (const c of set.kpis) expect(SERVED).toContain(c);
    expect(HOME_KPI_SETS.ASSET.kpis).toEqual([]);
    expect(JSON.stringify(HOME_KPI_SETS)).not.toMatch(/LEASE|OCCUPANCY/);
  });

  it('keeps only the extras whose page the viewer may open', () => {
    expect(homeKpiSet('DEVELOPER', () => false).extras).toEqual([]);
    expect(homeKpiSet('DEVELOPER', (p) => p === EXTRA_PERMISSION.LEGAL_GATE).extras).toEqual(['LEGAL_GATE']);
    expect(homeKpiSet('ASSET', (p) => p === 'cs.ticket.view').extras).toEqual(['MAINTENANCE']);
  });

  it('adds up gate counts per project as the server returned them', () => {
    expect(sumGates([{ projectId: 1, gatesOpen: 2, gatesAboveDossier: 1, pendingDecisions: 0 }, { projectId: 2, gatesOpen: 3, gatesAboveDossier: 0, pendingDecisions: 1 }]))
      .toEqual({ open: 5, aboveDossier: 1, pendingDecisions: 1 });
    expect(sumGates([])).toEqual({ open: 0, aboveDossier: 0, pendingDecisions: 0 });
  });
});

const kpi = (code: string, name: string, value: number, unit = 'COUNT') => ({ code, group: 'X', name, definition: 'd', unit, valueType: 'A', timeKind: 'PERIOD', value });
const dashboard = { from: '2026-12-01', to: '2026-12-20', asOf: '2026-12-20', projectId: null, hiddenCount: 0, kpis: [
  kpi('SAL_CONTRACT_VALUE', 'Doanh số ký (trước VAT)', 12_500_000_000, 'VND'),
  kpi('INV_UNITS_AVAILABLE', 'Sản phẩm đang mở bán còn trống', 41),
  kpi('COL_DUE', 'Phải thu đến hạn (dư nợ)', 3_000_000_000, 'VND'),
  kpi('SAL_HOLDS_CREATED', 'Lượt giữ chỗ', 17),
  kpi('CRM_LEADS_NEW', 'Lead mới', 7),
] };

let primary: string | null = null;
function routes(path: string, params?: Record<string, unknown>) {
  switch (path) {
    case '/core/business-model': return { versionNo: 1, catalogueVersion: '1', enterpriseTypes: primary ? [primary] : [], primaryEnterpriseType: primary,
      notes: null, setupCompletedAt: null, modules: [], legalEntityProfiles: [] };
    case '/rpt/dashboard': return dashboard;
    case '/lgl/risk-dashboard': return { asOf: '2026-12-20', withinDays: 30, high: 2, medium: 4, low: 1, items: [],
      projects: [{ projectId: 1, gatesOpen: 3, gatesAboveDossier: 1, pendingDecisions: 0 }, { projectId: 2, gatesOpen: 2, gatesAboveDossier: 0, pendingDecisions: 1 }] };
    case '/ast/assets': return { items: [], total: 128 };
    case '/cs/tickets': return { items: [], page: 1, pageSize: 1, total: params?.overdue ? 3 : 11 };
    case '/wf/tasks': return { total: 0, items: [] };
    case '/me/notifications': return { unread: 0, items: [] };
    default: throw new Error(`unexpected ${path}`);
  }
}

const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });
function renderHome(type: string | null, permissions: string[]) {
  primary = type;
  http.get.mockReset().mockImplementation(async (path: string, params?: Record<string, unknown>) => routes(path, params));
  me(permissions);
  return render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter><ExecutiveOverview /></MemoryRouter>
    </QueryClientProvider>);
}
const called = () => http.get.mock.calls.map((c) => c[0]);

describe('home KPI row by business model', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('developer: inventory and collections from the dashboard, legal gate status from the risk dashboard', async () => {
    renderHome('DEVELOPER', ['core.bizconfig.view', 'rpt.dashboard.view', 'lgl.risk.view']);
    expect(await screen.findByText('Sản phẩm đang mở bán còn trống')).toBeTruthy();
    expect(screen.getByText('Phải thu đến hạn (dư nợ)')).toBeTruthy();
    expect(screen.queryByText('Doanh số ký (trước VAT)')).toBeNull(); // not in the developer set
    expect(screen.getByTestId('home-kpi-profile').textContent).toContain('Chủ đầu tư');
    expect(await screen.findByText('Cổng đang mở')).toBeTruthy();
    expect(screen.getByText('5')).toBeTruthy(); // 3 + 2 open gates
    expect(screen.getByText('Cổng mở vượt hồ sơ')).toBeTruthy();
    expect(screen.getByText('Rủi ro cao')).toBeTruthy();
    expect(called()).not.toContain('/land/parcels');
  });

  it('distributor: funnel and holds; commission is an honest empty tile, only with the commission permission', async () => {
    renderHome('BROKERAGE', ['core.bizconfig.view', 'rpt.dashboard.view', 'agy.commission.view']);
    expect(await screen.findByText('Lượt giữ chỗ')).toBeTruthy();
    expect(screen.getByText('Lead mới')).toBeTruthy();
    expect(screen.queryByText('Sản phẩm đang mở bán còn trống')).toBeNull();
    expect(screen.getByTestId('commission-empty').textContent).toContain('Chưa có số tổng hợp');
    cleanup();
    renderHome('BROKERAGE', ['core.bizconfig.view', 'rpt.dashboard.view']);
    expect(await screen.findByText('Lượt giữ chỗ')).toBeTruthy();
    expect(screen.queryByTestId('commission-empty')).toBeNull();
  });

  it('asset management: asset and maintenance totals from the server, no dashboard KPI and no lease figure', async () => {
    renderHome('ASSET_MANAGEMENT', ['core.bizconfig.view', 'rpt.dashboard.view', 'ast.asset.view', 'cs.ticket.view']);
    expect(await screen.findByText('128')).toBeTruthy();
    expect(await screen.findByText('11')).toBeTruthy();
    expect(screen.getByText('3')).toBeTruthy();
    expect(called()).not.toContain('/rpt/dashboard');
    const tickets = http.get.mock.calls.filter((c) => c[0] === '/cs/tickets').map((c) => c[1]);
    expect(tickets).toEqual(expect.arrayContaining([expect.objectContaining({ category: 'MAINTENANCE', status: 'NEW' }),
      expect.objectContaining({ category: 'MAINTENANCE', overdue: true })]));
    expect(screen.queryByText(/thuê/i)).toBeNull();
  });

  it('a viewer who may not read the business profile gets the default set and the profile is never requested', async () => {
    renderHome('DEVELOPER', ['rpt.dashboard.view']);
    expect(await screen.findByText('Doanh số ký (trước VAT)')).toBeTruthy();
    expect(screen.queryByText('Phải thu đến hạn (dư nợ)')).toBeNull();
    expect(screen.queryByTestId('home-kpi-profile')).toBeNull();
    expect(called()).not.toContain('/core/business-model');
    expect(DEFAULT_KPIS).toHaveLength(4);
  });

  it('other enterprise types keep the default set (with land tiles when allowed)', async () => {
    renderHome('INVESTMENT', ['core.bizconfig.view', 'rpt.dashboard.view']);
    expect(await screen.findByText('Doanh số ký (trước VAT)')).toBeTruthy();
    expect(screen.getByText('Sản phẩm đang mở bán còn trống')).toBeTruthy();
    expect(screen.queryByText('Lượt giữ chỗ')).toBeNull();
  });
});
