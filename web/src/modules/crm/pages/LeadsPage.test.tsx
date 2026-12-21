import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { toCsv } from '../csv';
import type { LeadListItem, LeadSummary } from '../api';
import { bulkEligible } from './leadBulk';
import { sortParam } from './LeadList';
import { LeadsPage, deltaPct, leadKpis, listParams, summaryParams } from './LeadsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const row = (id: number, status: string, extra: Partial<LeadListItem> = {}): LeadListItem => ({
  id, leadCode: `LD${String(id).padStart(4, '0')}`, legalEntityId: 1, projectId: null, fullName: `Khách ${id}`, phoneMasked: '09******34', emailMasked: null,
  sourceChannel: 'WEBSITE', status, assignedUserId: null, firstContactDueAt: null, isOverdue: false, createdAt: '2026-12-01T03:00:00Z', ...extra,
});
const summary: LeadSummary = {
  from: '2026-12-01', to: '2026-12-10', bucket: 'DAY', total: 20, overdue: 2,
  byStatus: { NEW: 5, CONTACTING: 6, QUALIFIED: 3, CONVERTED: 4, LOST: 2, DUPLICATE: 1 },
  previous: { from: '2026-11-21', to: '2026-11-30', total: 16, byStatus: { NEW: 5, CONTACTING: 4, QUALIFIED: 3, CONVERTED: 2, LOST: 2 } },
  funnel: { total: 20, contacted: 15, qualified: 7, converted: 4 }, bySource: [], byCampaign: [], byAssignee: [], series: [],
};

describe('lead workspace helpers', () => {
  it('maps the shared URL filters to the list and the summary parameters', () => {
    const f = { q: ' an ', status: 'NEW', source: 'WEBSITE', project: '3', staff: '7', campaign: '2', from: '2026-12-01', to: '2026-12-10', overdue: '1' };
    expect(listParams(f)).toEqual({ search: 'an', status: 'NEW', sourceChannel: 'WEBSITE', projectId: 3, assignedUserId: 7, campaignId: 2,
      createdFrom: '2026-12-01', createdTo: '2026-12-10', overdue: 'true' });
    // the summary has no status / text / overdue filter: the KPIs are about the whole cohort of the period
    expect(summaryParams(f)).toEqual({ projectId: 3, sourceChannel: 'WEBSITE', assignedUserId: 7, campaignId: 2, from: '2026-12-01', to: '2026-12-10' });
    expect(listParams({ project: 'x' }).projectId).toBeUndefined();
  });

  it('computes the six KPIs from the summary only, with the rate of the same cohort', () => {
    const all = leadKpis(summary);
    const k = (key: string) => all.find((x) => x.key === key)!;
    expect(k('total').value).toBe(20);
    expect(k('new').value).toBe(5);
    expect(k('contacting').value).toBe(6);
    expect(k('qualified').value).toBe(3);
    expect(k('converted').value).toBe(4);
    expect(k('rate').value).toBe(20); // 4 / 20
    expect(k('rate').prev).toBe(12.5); // 2 / 16
    expect(k('total').prev).toBe(16);
    expect(leadKpis(undefined).every((x) => x.value === null)).toBe(true);
    expect(leadKpis({ ...summary, total: 0, byStatus: {}, previous: null }).find((x) => x.key === 'rate')!.value).toBeNull();
  });

  it('gives no % change without a previous figure (never a fake 0 %)', () => {
    expect(deltaPct(20, 16)).toBe(25);
    expect(deltaPct(5, 0)).toBeNull();
    expect(deltaPct(5, null)).toBeNull();
    expect(deltaPct(4, 8)).toBe(-50);
  });

  it('sends only whitelisted sort keys to the server', () => {
    expect(sortParam({ key: 'score', dir: 'desc' })).toBe('-score');
    expect(sortParam({ key: 'code', dir: 'asc' })).toBe('code');
    expect(sortParam({ key: 'status', dir: 'asc' })).toBeUndefined();
    expect(sortParam(null)).toBeUndefined();
  });

  it('lets a bulk action touch only the leads that may take it', () => {
    const rows = [row(1, 'NEW'), row(2, 'CONTACTING'), row(3, 'CONVERTED'), row(4, 'QUALIFIED')];
    expect(bulkEligible('assign', rows).ok.map((r) => r.id)).toEqual([1, 2, 4]);
    expect(bulkEligible('status', rows, 'QUALIFIED').ok.map((r) => r.id)).toEqual([2]);
    expect(bulkEligible('status', rows, 'LOST').ok.map((r) => r.id)).toEqual([1, 2, 4]);
    expect(bulkEligible('status', rows, 'LOST').skipped.map((r) => r.id)).toEqual([3]);
  });

  it('writes CSV that Excel opens in Vietnamese and cannot run a formula', () => {
    const csv = toCsv(['Tên', 'Ghi chú'], [['=HYPERLINK("x")', 'a,b'], ['Bình', null]]);
    expect(csv.startsWith('\uFEFF')).toBe(true);
    expect(csv).toContain(`"'=HYPERLINK(""x"")"`);
    expect(csv).toContain('"a,b"');
  });
});

function Where() { const l = useLocation(); return <p data-testid="where">{l.pathname}{l.search}</p>; }
function renderPage(path: string, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <Routes><Route path="/app/leads" element={<><LeadsPage /><Where /></>} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('LeadsPage – workspace', () => {
  afterEach(cleanup);
  beforeEach(() => {
    localStorage.clear();
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/crm/leads/summary') return summary;
      if (path === '/crm/leads') return { items: [row(1, 'NEW'), row(2, 'CONTACTING', { score: 82 })], page: 1, pageSize: 20, total: 2 };
      return [];
    });
  });

  it('shows the title, the three views, the header actions and the KPIs with the change vs the previous period', async () => {
    renderPage('/app/leads?from=2026-12-01&to=2026-12-10', ['crm.lead.view', 'crm.lead.create']);
    expect(screen.getByRole('heading', { name: 'Khách tiềm năng' })).toBeTruthy();
    for (const v of ['Danh sách', 'Kanban', 'Báo cáo']) expect(screen.getByRole('tab', { name: v })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Thêm lead' })).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Nhập Excel' }) as HTMLButtonElement).disabled).toBe(true);
    expect(await screen.findByTestId('kpi-total')).toBeTruthy();
    await waitFor(() => expect(screen.getByTestId('kpi-total').textContent).toBe('20'));
    expect(screen.getByTestId('kpi-rate').textContent).toBe('20 %');
    const kpis = screen.getByTestId('lead-kpis');
    expect(within(kpis).getByText(/25 %/)).toBeTruthy(); // total 16 → 20
    expect(within(kpis).getByText(/7,5 điểm %/)).toBeTruthy(); // rate 12.5 → 20
    expect(http.get).toHaveBeenCalledWith('/crm/leads/summary', expect.objectContaining({ from: '2026-12-01', to: '2026-12-10' }), expect.anything());
    expect(http.get).toHaveBeenCalledWith('/crm/leads', expect.objectContaining({ createdFrom: '2026-12-01', createdTo: '2026-12-10', page: 1, pageSize: 20 }),
      expect.anything());
  });

  it('asks for a period instead of showing a change when there is no date range', async () => {
    renderPage('/app/leads', ['crm.lead.view']);
    await waitFor(() => expect(screen.getByTestId('kpi-total').textContent).toBe('20'));
    expect(screen.getAllByText('Chọn kỳ để so sánh').length).toBe(6);
  });

  it('keeps the view and filters in the URL and removes a filter from its chip', async () => {
    renderPage('/app/leads?status=NEW', ['crm.lead.view']);
    await screen.findByRole('table');
    expect(http.get).toHaveBeenCalledWith('/crm/leads', expect.objectContaining({ status: 'NEW' }), expect.anything());
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ lọc Mới' }));
    await waitFor(() => expect(screen.getByTestId('where').textContent).toBe('/app/leads'));
    fireEvent.click(screen.getByRole('tab', { name: 'Kanban' }));
    await waitFor(() => expect(screen.getByTestId('where').textContent).toBe('/app/leads?view=kanban'));
  });

  it('shows the bulk bar for selected rows with only the actions the user may run', async () => {
    renderPage('/app/leads', ['crm.lead.view', 'crm.lead.assign']);
    await screen.findByRole('row', { name: 'LD0001 · Khách 1' });
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn lead LD0001' }));
    const bar = screen.getByTestId('bulk-bar');
    expect(within(bar).getByText('Đã chọn 1')).toBeTruthy();
    expect(within(bar).getByRole('button', { name: 'Gán nhân viên' })).toBeTruthy();
    expect(within(bar).queryByRole('button', { name: 'Cập nhật trạng thái' })).toBeNull();
    expect((within(bar).getByRole('button', { name: 'Chuyển chiến dịch' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(within(bar).getByRole('button', { name: 'Bỏ chọn' }));
    expect(screen.queryByTestId('bulk-bar')).toBeNull();
  });

  it('shows the stored score and sorts on the server', async () => {
    renderPage('/app/leads', ['crm.lead.view']);
    await screen.findByRole('row', { name: 'LD0002 · Khách 2' });
    expect(screen.getByText('82')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /Điểm tiềm năng/ }));
    await waitFor(() => expect(http.get).toHaveBeenCalledWith('/crm/leads', expect.objectContaining({ sort: expect.stringMatching(/^-?score$/) }), expect.anything()));
  });
});
