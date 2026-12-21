import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { LeadSummary } from '../api';
import { LeadReport, bucketLabel, funnelSteps, highlightParams, pct } from './LeadReport';


const api = vi.hoisted(() => ({ useLeadSummary: vi.fn(), useLeads: vi.fn(), useCampaignOptions: vi.fn() }));
vi.mock('../api', async (orig) => ({ ...(await orig<typeof import('../api')>()), ...api }));
const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const summary: LeadSummary = {
  from: '2026-12-01', to: '2026-12-31', bucket: 'MONTH', total: 10,
  byStatus: { NEW: 3, CONTACTING: 2, QUALIFIED: 2, CONVERTED: 2, LOST: 1, DUPLICATE: 4 }, overdue: 1, previous: null,
  funnel: { total: 10, contacted: 7, qualified: 4, converted: 2 },
  bySource: [{ code: 'WEBSITE', total: 6, converted: 2 }, { code: 'HOTLINE', total: 4, converted: 0 }],
  byCampaign: [{ campaignId: 7, total: 6, qualified: 3, converted: 2 }, { campaignId: null, total: 4, qualified: 1, converted: 0 }],
  byAssignee: [{ userId: 11, total: 8, contacted: 6, qualified: 3, converted: 2, overdue: 1 }, { userId: null, total: 2, contacted: 0, qualified: 0, converted: 0, overdue: 0 }],
  series: [{ bucketStart: '2026-11-01', created: 4, converted: 1 }, { bucketStart: '2026-12-01', created: 6, converted: 1 }, { bucketStart: '2027-01-01', created: 0, converted: 0 }],
};
const lead = { id: 9, leadCode: 'LD0009', legalEntityId: 1, projectId: null, fullName: 'Trần Thị Bình', phoneMasked: null, emailMasked: null,
  sourceChannel: 'WEBSITE', status: 'QUALIFIED', assignedUserId: 11, firstContactDueAt: null, isOverdue: false, createdAt: '2026-12-01T03:00:00Z',
  score: 87, updatedAt: '2026-12-10T03:00:00Z' };

const ok = <T,>(data: T) => ({ data, isPending: false, isError: false, error: null, refetch: vi.fn() });

afterEach(cleanup);
beforeEach(() => {
  api.useLeadSummary.mockReset().mockReturnValue(ok(summary));
  api.useLeads.mockReset().mockReturnValue(ok({ items: [lead, { ...lead, id: 10, leadCode: 'LD0010', score: null }], page: 1, pageSize: 5, total: 2 }));
  api.useCampaignOptions.mockReset().mockReturnValue(ok([{ id: 7, campaignCode: 'C7', campaignName: 'Mở bán Tết', projectId: null, channel: 'FB' }]));
  http.get.mockReset().mockImplementation(async (path: string) => {
    if (path === '/core/user-directory') return [{ id: 11, userName: 'an', fullName: 'Lê Văn An' }];
    if (path.startsWith('/core/catalogues/')) return [{ id: 1, typeCode: 'CRM_LEAD_SOURCE', code: 'WEBSITE', label: 'Website', sortOrder: 1, isActive: true,
      parentCode: null, colorHex: null, isSystem: true, isUsed: true, rowVersion: '1' }];
    return [];
  });
});

function renderReport(props: Partial<Parameters<typeof LeadReport>[0]> = {}, permissions = ['mkt.campaign.view']) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const onDrill = vi.fn(), onOpen = vi.fn();
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={qc}>
      <LeadReport params={{ from: '2026-12-01', to: '2026-12-31', projectId: 3 }} onDrill={onDrill} onOpen={onOpen} {...props} />
    </QueryClientProvider>,
  );
  return { onDrill, onOpen };
}

describe('pure helpers', () => {
  it('pct rounds to one decimal and has no value without a denominator', () => {
    expect(pct(1, 3)).toBe(33.3);
    expect(pct(2, 2)).toBe(100);
    expect(pct(0, 5)).toBe(0);
    expect(pct(3, 0)).toBeNull();
    expect(pct(3, -1)).toBeNull();
  });

  it('funnelSteps gives each stage its share of the total and its drill status', () => {
    expect(funnelSteps(summary)).toEqual([
      { key: 'total', count: 10, pct: 100 },
      { key: 'contacted', count: 7, pct: 70, status: 'CONTACTING' },
      { key: 'qualified', count: 4, pct: 40, status: 'QUALIFIED' },
      { key: 'converted', count: 2, pct: 20, status: 'CONVERTED' },
    ]);
    expect(funnelSteps({ funnel: { total: 0, contacted: 0, qualified: 0, converted: 0 } }).map((s) => s.pct)).toEqual([null, null, null, null]);
  });

  it('bucketLabel and highlightParams', () => {
    expect(bucketLabel('2026-12-07', 'DAY')).toBe('07/12');
    expect(bucketLabel('2026-11-01', 'MONTH')).toBe('T11/2026');
    expect(bucketLabel('2026-10-01T00:00:00Z', 'QUARTER')).toBe('Q4/2026');
    expect(bucketLabel('2026-01-01', 'YEAR')).toBe('2026');
    expect(highlightParams({ from: '2026-12-01', to: '2026-12-31', campaignId: 7 }, 'overdue'))
      .toEqual(expect.objectContaining({ overdue: 'true', createdFrom: '2026-12-01', createdTo: '2026-12-31', campaignId: 7, pageSize: 5 }));
    expect(highlightParams({}, 'score').sort).toBe('-score');
    expect(highlightParams({}, 'recent').sort).toBe('-updated');
  });
});

describe('LeadReport', () => {
  it('asks the summary once with the page filters and the bucket', () => {
    renderReport({ bucket: 'WEEK', onBucket: vi.fn() });
    expect(api.useLeadSummary).toHaveBeenCalledWith({ from: '2026-12-01', to: '2026-12-31', projectId: 3, bucket: 'WEEK' });
    expect(new Set(api.useLeadSummary.mock.calls.map((c) => JSON.stringify(c[0]))).size).toBe(1);
  });

  it('switches the bucket through the page', () => {
    const onBucket = vi.fn();
    renderReport({ bucket: 'MONTH', onBucket });
    fireEvent.click(screen.getByRole('radio', { name: 'Quý' }));
    expect(onBucket).toHaveBeenCalledWith('QUARTER');
  });

  it('renders the trend with the caption and a rate per bucket', () => {
    renderReport();
    expect(screen.getByText('Theo ngày tạo lead; tỷ lệ = số lead của kỳ đã chuyển đổi / số lead tạo trong kỳ')).toBeTruthy();
    const chart = screen.getByRole('img', { name: /Biểu đồ lead tạo mới/ });
    expect(chart.getAttribute('aria-label')).toContain('T11/2026: 4 lead tạo mới, 1 đã chuyển đổi (25%)');
    expect(chart.getAttribute('aria-label')).toContain('T1/2027: 0 lead tạo mới, 0 đã chuyển đổi (—)');
  });

  it('status donut leaves duplicates out and drills by status', () => {
    const { onDrill } = renderReport();
    const card = screen.getByRole('article', { name: 'Cơ cấu lead theo trạng thái' });
    expect(within(card).getByText('Không tính 4 lead trùng')).toBeTruthy();
    fireEvent.click(within(card).getByRole('button', { name: 'Đang liên hệ: 2 lead (20%) – xem danh sách' }));
    expect(onDrill).toHaveBeenCalledWith({ status: 'CONTACTING' });
  });

  it('source donut uses catalogue labels and drills by source', async () => {
    const { onDrill } = renderReport();
    const card = screen.getByRole('article', { name: 'Cơ cấu lead theo nguồn' });
    fireEvent.click(await within(card).findByRole('button', { name: 'Website: 6 lead (60%) – xem danh sách' }));
    expect(onDrill).toHaveBeenCalledWith({ sourceChannel: 'WEBSITE' });
  });

  it('campaign table names campaigns, shows the cost note and drills by campaign', () => {
    const { onDrill } = renderReport();
    const card = screen.getByRole('article', { name: 'Hiệu quả theo chiến dịch' });
    expect(within(card).getByText('Không thuộc chiến dịch')).toBeTruthy();
    expect(within(card).getByText('Chi phí / CPL / CPA xem tại Chiến dịch marketing')).toBeTruthy();
    fireEvent.click(within(card).getByRole('row', { name: 'Mở bán Tết' }));
    expect(onDrill).toHaveBeenCalledWith({ campaignId: 7 });
  });

  it('campaign ids are shown as #id without the campaign permission', () => {
    renderReport({}, []);
    expect(api.useCampaignOptions).toHaveBeenCalledWith(false);
    expect(within(screen.getByRole('article', { name: 'Hiệu quả theo chiến dịch' })).getByText('#7')).toBeTruthy();
  });

  it('staff table names people and drills by assignee', async () => {
    const { onDrill } = renderReport();
    const card = screen.getByRole('article', { name: 'Hiệu quả theo nhân viên' });
    expect(within(card).getByText('Chưa phân công')).toBeTruthy();
    fireEvent.keyDown(await within(card).findByRole('row', { name: 'Lê Văn An' }), { key: 'Enter' });
    expect(onDrill).toHaveBeenCalledWith({ assignedUserId: 11 });
  });

  it('funnel shows the share of the total and drills by stage', () => {
    const { onDrill } = renderReport();
    const card = screen.getByRole('article', { name: 'Phễu chuyển đổi' });
    expect(within(card).getByText('70% tổng lead')).toBeTruthy();
    fireEvent.click(within(card).getByRole('button', { name: 'Đủ điều kiện: 4 lead (40%) – xem danh sách' }));
    expect(onDrill).toHaveBeenCalledWith({ status: 'QUALIFIED' });
  });

  it('highlights: scored leads only, other tabs change the list params, a row opens the lead', () => {
    const { onOpen } = renderReport();
    const card = screen.getByRole('article', { name: 'Danh sách lead nổi bật' });
    expect(api.useLeads).toHaveBeenLastCalledWith(expect.objectContaining({ sort: '-score', projectId: 3, createdFrom: '2026-12-01', createdTo: '2026-12-31' }));
    expect(within(card).queryByRole('row', { name: 'LD0010 · Trần Thị Bình' })).toBeNull();
    fireEvent.click(within(card).getByRole('row', { name: 'LD0009 · Trần Thị Bình' }));
    expect(onOpen).toHaveBeenCalledWith(9);
    fireEvent.click(within(card).getByRole('tab', { name: 'Quá hạn chăm sóc' }));
    expect(api.useLeads).toHaveBeenLastCalledWith(expect.objectContaining({ overdue: 'true' }));
    expect(within(card).getByRole('row', { name: 'LD0010 · Trần Thị Bình' })).toBeTruthy();
  });

  it('shows skeletons while loading, an error state and an empty state', () => {
    api.useLeadSummary.mockReturnValue({ data: undefined, isPending: true, isError: false, error: null, refetch: vi.fn() });
    renderReport();
    expect(screen.getAllByTestId('report-skeleton').length).toBeGreaterThanOrEqual(6);
    cleanup();
    api.useLeadSummary.mockReturnValue({ data: undefined, isPending: false, isError: true, error: new Error('boom'), refetch: vi.fn() });
    renderReport();
    expect(screen.getAllByRole('alert').length).toBe(6);
    cleanup();
    api.useLeadSummary.mockReturnValue(ok({ ...summary, total: 0, byStatus: {}, funnel: { total: 0, contacted: 0, qualified: 0, converted: 0 },
      bySource: [], byCampaign: [], byAssignee: [], series: [] }));
    renderReport();
    expect(screen.getAllByText('Chưa có lead trong phạm vi lọc').length).toBe(6);
  });
});
