import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useParams } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { CampaignDetailPage } from './CampaignDetailPage';
import { CampaignsPage } from './CampaignsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));
afterEach(cleanup);

const stats = { costTotal: 12_000_000, leads: 40, openLeads: 10, converted: 4, closedLeads: 26, costPerLead: 300_000, costPerConversion: 3_000_000,
  conversionRatePct: 10, budgetUsedPct: 24 };
const campaign = { id: 3, campaignCode: 'FB-T12', campaignName: 'Facebook tháng 12', legalEntityId: 1, projectId: null, channel: 'FACEBOOK', utmCampaign: null,
  startDate: '2026-12-01', endDate: null, plannedBudget: 50_000_000, ownerUserId: 1, note: null, status: 'ACTIVE', statusReason: null, createdBy: 1,
  createdAt: '2026-12-01T03:00:00Z', rowVersion: 'AQ', stats,
  costs: [{ id: 8, costDate: '2026-12-03', amount: 12_000_000, description: 'Quảng cáo tuần 1', vendorName: 'Meta', documentId: null, status: 'RECORDED',
    voidedBy: null, voidedAt: null, voidReason: null, createdBy: 1, createdAt: '2026-12-03T03:00:00Z' }] };

function Detail() { return <p>campaign {useParams().id}</p>; }
function renderAt(path: string, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <ToastProvider><ConfirmProvider>
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route path="/app/campaigns" element={<CampaignsPage />} />
            <Route path="/app/campaigns/:id" element={path === '/app/campaigns' ? <Detail /> : <CampaignDetailPage />} />
          </Routes>
        </MemoryRouter>
      </ConfirmProvider></ToastProvider>
    </QueryClientProvider>,
  );
}

describe('marketing campaigns (wave 2)', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/mkt/campaigns') return { items: [campaign], page: 1, pageSize: 20, total: 1 };
      if (path === '/mkt/campaigns/3') return campaign;
      return [];
    });
    http.post.mockReset().mockResolvedValue({ ...campaign, status: 'PAUSED' });
  });

  it('lists campaigns in a DataTable (money right-aligned) and opens one with Enter', async () => {
    renderAt('/app/campaigns', ['mkt.campaign.view']);
    const row = await screen.findByRole('row', { name: 'FB-T12 · Facebook tháng 12' });
    const table = screen.getByRole('table', { name: 'Chiến dịch marketing' });
    expect(within(table).getByRole('columnheader', { name: 'Chi phí / lead' }).className).toContain('text-right');
    expect(within(row).getByText('12.000.000 ₫').closest('td')!.className).toContain('num');
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('campaign 3')).toBeTruthy();
  });

  it('pausing asks the reason in a dialog (required) and sends it; cancelling sends nothing', async () => {
    renderAt('/app/campaigns/3', ['mkt.campaign.view', 'mkt.campaign.manage']);
    fireEvent.click(await screen.findByRole('button', { name: 'Tạm dừng' }));
    let dialog = await screen.findByRole('dialog', { name: 'Tạm dừng' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Tạm dừng' }));
    dialog = await screen.findByRole('dialog', { name: 'Tạm dừng' });
    const ok = within(dialog).getByRole('button', { name: 'Tạm dừng' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Hết ngân sách tuần' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/mkt/campaigns/3/pause', { rowVersion: 'AQ', reason: 'Hết ngân sách tuần' }));
  });

  it('voiding a cost needs a reason typed in the dialog', async () => {
    renderAt('/app/campaigns/3', ['mkt.campaign.view', 'mkt.cost.manage']);
    fireEvent.click(await screen.findByRole('button', { name: 'Hủy dòng' }));
    const dialog = await screen.findByRole('dialog', { name: 'Hủy dòng' });
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Nhập trùng hóa đơn' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy dòng' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/mkt/costs/8/void', { reason: 'Nhập trùng hóa đơn' }));
  });
});
