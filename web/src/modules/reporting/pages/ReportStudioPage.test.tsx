import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { ReportStudioPage } from './ReportStudioPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const dataset = { code: 'LEADS', name: 'Lead', description: 'Lead theo nguồn', permission: 'crm.lead.view', columns: [
  { key: 'SourceChannel', label: 'Nguồn', type: 'TEXT', dimension: true, aggregations: [], filterOps: ['eq'], values: null },
  { key: 'Id', label: 'Mã', type: 'ID', dimension: false, aggregations: ['count'], filterOps: ['eq'], values: null },
] };
const report = { id: 3, name: 'Lead theo kênh', description: null, dataset: 'LEADS', datasetName: 'Lead', visibility: 'PRIVATE', ownerUserId: 1, ownerName: null,
  isOwner: true, createdAt: '2026-12-01', updatedAt: null, rowVersion: '7', definition: { dimensions: ['SourceChannel'], measures: [{ column: 'Id', agg: 'count' }], filters: [], sort: [], limit: 1000 } };
const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });

describe('ReportStudioPage (wave 2)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/rpt/studio/datasets') return [dataset];
      if (path === '/rpt/studio/reports') return [report];
      if (path === '/rpt/settings/aging') throw new Error('no');
      if (path === '/core/me/legal-entities') return [];
      return { items: [] };
    });
    http.post.mockReset().mockResolvedValue({ dataset: 'LEADS', rowCount: 2, truncated: false, limit: 1000, labels: null,
      columns: [{ key: 'SourceChannel', label: 'Nguồn', type: 'TEXT', kind: 'DIMENSION' }, { key: 'count_Id', label: 'Số lead', type: 'NUMBER', kind: 'MEASURE' }],
      rows: [['FACEBOOK', 1234], ['ZALO', 1]] });
    http.del.mockReset().mockResolvedValue({ id: 3 });
  });
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('shows the result in a DataTable (numbers right-aligned) and keeps CSV / Excel export', async () => {
    me(['rpt.report.view', 'rpt.report.manage', 'rpt.report.export']);
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><ConfirmProvider><ReportStudioPage /></ConfirmProvider></QueryClientProvider>);
    fireEvent.click(await screen.findByRole('button', { name: /^Lead theo kênh/ }));
    const table = await screen.findByRole('table', { name: 'Lead theo kênh' });
    const cell = within(table).getByText('1.234');
    expect(cell.closest('td')!.className).toContain('text-right');
    // export sits in the report's "…" menu (ui-polish 2026-12)
    fireEvent.click(screen.getByRole('button', { name: 'Thao tác với báo cáo Lead theo kênh' }));
    expect(screen.getByRole('menuitem', { name: /CSV/ })).toBeTruthy();
    expect(screen.getByRole('menuitem', { name: /Excel/ })).toBeTruthy();
  });

  it('deletes a saved report only after the confirm dialog', async () => {
    me(['rpt.report.view', 'rpt.report.manage']);
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><ConfirmProvider><ReportStudioPage /></ConfirmProvider></QueryClientProvider>);
    const menu = await screen.findByRole('button', { name: 'Thao tác với báo cáo Lead theo kênh' });
    fireEvent.click(menu);
    fireEvent.click(screen.getByRole('menuitem', { name: 'Xóa' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: /Hủy|Không/ }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.del).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Thao tác với báo cáo Lead theo kênh' }));
    fireEvent.click(screen.getByRole('menuitem', { name: 'Xóa' }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Xóa' }));
    await waitFor(() => expect(http.del).toHaveBeenCalledWith('/rpt/studio/reports/3', { query: { rowVersion: '7' } }));
  });
});
