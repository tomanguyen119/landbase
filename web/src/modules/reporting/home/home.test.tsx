import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { countByStatus, foldBuckets, summarizeParcels, type ParcelLite } from './api';
import { ExecutiveOverview } from './ExecutiveOverview';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const parcels: ParcelLite[] = [
  { id: 1, parcelCode: 'T1', province: 'Hà Nội', areaM2: 12_000, legalStatus: 'VERIFIED', landUsePurpose: 'ODT' },
  { id: 2, parcelCode: 'T2', province: 'Hà Nội', areaM2: 3_000, legalStatus: 'UNVERIFIED', landUsePurpose: 'ODT' },
  { id: 3, parcelCode: 'T3', province: 'Đà Nẵng', areaM2: 5_000, legalStatus: 'VERIFIED', landUsePurpose: 'TMD' },
];

describe('home aggregation (only sums what the server returned)', () => {
  it('summarises parcels by legal status and province, largest area first', () => {
    const s = summarizeParcels(parcels);
    expect(s.count).toBe(3);
    expect(s.totalArea).toBe(20_000);
    expect(s.byLegalStatus).toEqual([{ key: 'VERIFIED', count: 2, area: 17_000 }, { key: 'UNVERIFIED', count: 1, area: 3_000 }]);
    expect(s.byProvince.map((b) => b.key)).toEqual(['Hà Nội', 'Đà Nẵng']);
    expect(summarizeParcels([])).toEqual({ count: 0, totalArea: 0, byLegalStatus: [], byProvince: [] });
  });
  it('folds the tail into one "other" bucket and orders project statuses by lifecycle', () => {
    const b = [1, 2, 3, 4].map((i) => ({ key: `P${i}`, count: 1, area: 10 * (5 - i) }));
    expect(foldBuckets(b, 3, 'Khác')).toEqual([b[0], b[1], { key: 'Khác', count: 2, area: 30 }]);
    expect(foldBuckets(b, 8, 'Khác')).toBe(b);
    expect(countByStatus([{ status: 'SELLING' }, { status: 'PLANNING' }, { status: 'SELLING' }, { status: null }]))
      .toEqual([{ status: 'PLANNING', count: 1 }, { status: 'SELLING', count: 2 }]);
  });
});

const dashboard = { from: '2026-12-01', to: '2026-12-20', asOf: '2026-12-20', projectId: null, hiddenCount: 0, kpis: [
  { code: 'SAL_CONTRACT_VALUE', group: 'SALES', name: 'Doanh số ký (trước VAT)', definition: 'd', unit: 'VND', valueType: 'A', timeKind: 'PERIOD', value: 12_500_000_000 },
  { code: 'CRM_LEADS_NEW', group: 'CRM', name: 'Lead mới', definition: 'd', unit: 'COUNT', valueType: 'A', timeKind: 'PERIOD', value: 7 },
] };

function routes(path: string) {
  switch (path) {
    case '/rpt/dashboard': return dashboard;
    case '/land/parcels': return parcels;
    case '/rpt/cash-flow': return { asOf: '2026-12-20', projectId: null, overdueInflow: 0, overdueOutflow: 0, inflowVisible: true, outflowVisible: false,
      months: [{ month: '2027-01', expectedInflow: 1_000_000_000, committedOutflow: null, net: null }] };
    case '/wf/tasks': return { total: 9, items: [{ taskId: 1, instanceId: 1, documentType: 'PO', documentNo: 'PO-01', title: 'Đơn mua thép', amount: 250_000_000,
      stepName: 'Kế toán trưởng', dueAt: '2026-12-18', submittedAt: '2026-12-10', isOverdue: true }] };
    case '/me/notifications': return { unread: 1, items: [{ id: 1, category: 'WF', title: 'Có việc cần duyệt', body: null, createdAt: '2026-12-20T01:00:00Z', readAt: null }] };
    case '/prj/projects': return { total: 2, items: [{ id: 1, projectCode: 'A', projectName: 'A', status: 'SELLING' }, { id: 2, projectCode: 'B', projectName: 'B', status: 'PLANNING' }] };
    default: throw new Error(`unexpected ${path}`);
  }
}

const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });
const renderHome = () => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter><ExecutiveOverview /></MemoryRouter>
  </QueryClientProvider>);

describe('ExecutiveOverview', () => {
  beforeEach(() => { http.get.mockReset().mockImplementation(async (path: string) => routes(path)); });
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('shows the headline KPIs, land totals from the parcel register and an honest empty land-bank value', async () => {
    me(['rpt.dashboard.view', 'land.parcel.view', 'prj.project.view']);
    renderHome();
    expect(await screen.findByText('Doanh số ký (trước VAT)')).toBeTruthy();
    expect(screen.getByText('12,5 tỷ ₫')).toBeTruthy();
    expect(screen.queryByText('Lead mới')).toBeNull(); // not a headline KPI
    expect(await screen.findByText('2 ha')).toBeTruthy(); // 20.000 m² from the stored areas
    expect(screen.getByText('3')).toBeTruthy();
    expect(screen.getByTestId('land-value-empty').textContent).toContain('Chưa có dữ liệu');
    expect(await screen.findByText('Đơn mua thép')).toBeTruthy();
    const approvals = screen.getByRole('region', { name: /Chờ tôi duyệt/ });
    expect(within(approvals).getByText('Quá hạn')).toBeTruthy();
    expect(within(approvals).getByText('9')).toBeTruthy();
    expect(await screen.findByText('Có việc cần duyệt')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Quỹ đất' })).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Dự án' })).toBeTruthy();
  });

  it('hides blocks without their permission and never calls their endpoints', async () => {
    me([]);
    renderHome();
    expect(await screen.findByText('Đơn mua thép')).toBeTruthy();
    const called = http.get.mock.calls.map((c) => c[0]);
    expect(called).not.toContain('/rpt/dashboard');
    expect(called).not.toContain('/land/parcels');
    expect(called).not.toContain('/prj/projects');
    expect(called).not.toContain('/rpt/cash-flow');
    expect(screen.queryByRole('heading', { name: 'Quỹ đất' })).toBeNull();
    expect(screen.queryByText('Giá trị quỹ đất')).toBeNull();
  });
});
