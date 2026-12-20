import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { AssetsPage } from './AssetsPage';
import { DepreciationPage } from './DepreciationPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const run = { id: 3, runNo: 'KH-2026-11', periodCode: '2026-11', periodEndDate: '2026-11-30', totalAmount: 1_500_000, assetCount: 1, status: 'DRAFT', createdBy: 2,
  confirmedBy: null, confirmedAt: null, cancelReason: null, rowVersion: 'k1',
  lines: [{ id: 1, assetId: 9, assetCode: 'TS009', assetName: 'Xe công trình', category: 'XE', projectId: null, monthIndex: 3, amount: 1_500_000, accumulatedBefore: 3_000_000, accumulatedAfter: 4_500_000 }] };
const data: Record<string, unknown> = {
  '/ast/depreciation-runs': [run],
  '/ast/depreciation-runs/3': run,
  '/ast/assets': { items: [{ id: 9, assetCode: 'TS009', assetName: 'Xe công trình', category: 'XE', serialNo: null, acquisitionDate: '2026-08-01', acquisitionCost: 54_000_000,
    location: 'Kho A', status: 'ACTIVE' }], page: 1, pageSize: 20, total: 1 },
};

function renderAt(path: string, routes: React.ReactElement, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((p: string) => Promise.resolve(p in data ? data[p] : []));
  http.post.mockReset().mockResolvedValue(run);
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ConfirmProvider><MemoryRouter initialEntries={[path]}><Routes>{routes}</Routes></MemoryRouter></ConfirmProvider></QueryClientProvider>);
}

afterEach(cleanup);

describe('asset screens (wave 2 design system)', () => {
  it('depreciation: a run opens by keyboard; another person confirms; cancel asks the reason in a dialog', async () => {
    renderAt('/app/ast/depreciation', <Route path="/app/ast/depreciation" element={<DepreciationPage />} />,
      ['ast.asset.view', 'ast.depreciation.prepare', 'ast.depreciation.confirm']);
    fireEvent.keyDown(await screen.findByRole('row', { name: 'KH-2026-11 · 2026-11' }), { key: 'Enter' });
    expect(await screen.findByRole('button', { name: 'Xác nhận' })).toBeTruthy();   // created by user 2, viewed by user 1
    expect(screen.getByText('Tổng').closest('tfoot')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Hủy' }));
    const dialog = await screen.findByRole('dialog', { name: 'Hủy' });
    fireEvent.change(within(dialog).getByLabelText(/Lý do hủy/), { target: { value: 'Sai kỳ khấu hao' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/ast/depreciation-runs/3/cancel', { rowVersion: 'k1', reason: 'Sai kỳ khấu hao' }));
  });

  it('asset register: translated status badge, cost right-aligned, Enter opens the asset', async () => {
    renderAt('/app/ast/assets', <>
      <Route path="/app/ast/assets" element={<AssetsPage />} />
      <Route path="/app/ast/assets/:id" element={<p>detail</p>} />
    </>, ['ast.asset.view']);
    const row = await screen.findByRole('row', { name: 'TS009 – Xe công trình' });
    expect(within(row).getByText('Đang sử dụng')).toBeTruthy();
    expect(within(row).getByText('54.000.000 ₫').closest('td')!.className).toContain('text-right');
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('detail')).toBeTruthy();
  });
});
