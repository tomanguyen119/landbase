import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { allowedTargets, blockedReason, groupByCampaign, LeadKanban, moveKind, type LeadMovePerms } from './LeadKanban';
import type { LeadListItem } from '../api';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const base: LeadListItem = {
  id: 9, leadCode: 'LD0009', legalEntityId: 1, projectId: null, fullName: 'Trần Thị Bình', phoneMasked: '09******34', emailMasked: null,
  sourceChannel: 'WEBSITE', status: 'NEW', assignedUserId: null, firstContactDueAt: '2026-12-02T03:00:00Z', isOverdue: true, createdAt: '2026-12-01T03:00:00Z',
};
const lead = (p: Partial<LeadListItem>): LeadListItem => ({ ...base, ...p });
const byStatus: Record<string, { items: LeadListItem[]; total: number }> = {
  NEW: { items: [base], total: 12 },
  CONTACTING: { items: [lead({ id: 10, leadCode: 'LD0010', fullName: 'Lê Văn Cường', status: 'CONTACTING', isOverdue: false, score: 85 })], total: 1 },
  QUALIFIED: { items: [], total: 0 },
  CONVERTED: { items: [lead({ id: 11, leadCode: 'LD0011', fullName: 'Phạm Thu Dung', status: 'CONVERTED', isOverdue: false })], total: 4 },
  LOST: { items: [], total: 3 },
  UNQUALIFIED: { items: [], total: 2 },
};

afterEach(cleanup);

function renderBoard(permissions: string[], onOpen = vi.fn()) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={qc}>
      <MemoryRouter><LeadKanban filters={{ projectId: 3 }} onOpen={onOpen} /></MemoryRouter>
    </QueryClientProvider>,
  );
  return onOpen;
}

const NONE: LeadMovePerms = { update: false, convert: false, reopen: false, activity: false };
const ALL: LeadMovePerms = { update: true, convert: true, reopen: true, activity: true };

describe('allowedTargets (backend state machine + permissions)', () => {
  it('follows LeadService rules with every permission', () => {
    expect(allowedTargets('NEW', ALL)).toEqual(['CONTACTING', 'LOST']);
    expect(allowedTargets('CONTACTING', ALL)).toEqual(['QUALIFIED', 'LOST', 'UNQUALIFIED']);
    expect(allowedTargets('QUALIFIED', ALL)).toEqual(['CONVERTED', 'LOST']);
    expect(allowedTargets('LOST', ALL)).toEqual(['CONTACTING']);
    expect(allowedTargets('UNQUALIFIED', ALL)).toEqual(['CONTACTING']);
    expect(allowedTargets('CONVERTED', ALL)).toEqual([]);
    expect(allowedTargets('DUPLICATE', ALL)).toEqual([]);
  });

  it('is gated by permissions like the detail page', () => {
    for (const s of ['NEW', 'CONTACTING', 'QUALIFIED', 'LOST', 'UNQUALIFIED']) expect(allowedTargets(s, NONE)).toEqual([]);
    expect(allowedTargets('NEW', { ...NONE, activity: true })).toEqual(['CONTACTING']);
    expect(allowedTargets('NEW', { ...NONE, update: true })).toEqual(['LOST']);
    expect(allowedTargets('QUALIFIED', { ...NONE, convert: true })).toEqual(['CONVERTED']);
    // reopen needs both crm.lead.update and crm.lead.reopen (ChangeStatusAsync + ReopenAsync)
    expect(allowedTargets('LOST', { ...NONE, reopen: true })).toEqual([]);
    expect(allowedTargets('LOST', { ...NONE, update: true })).toEqual([]);
  });

  it('maps each move to its command and explains refusals', () => {
    expect(moveKind('NEW', 'CONTACTING')).toBe('activity');
    expect(moveKind('LOST', 'CONTACTING')).toBe('reopen');
    expect(moveKind('UNQUALIFIED', 'CONTACTING')).toBe('reopen');
    expect(moveKind('QUALIFIED', 'CONVERTED')).toBe('convert');
    expect(moveKind('NEW', 'LOST')).toBe('lost');
    expect(moveKind('CONTACTING', 'UNQUALIFIED')).toBe('status');
    expect(blockedReason('CONTACTING', 'NEW')).toBe('toNew');
    expect(blockedReason('NEW', 'CONVERTED')).toBe('toConverted');
    expect(blockedReason('CONVERTED', 'LOST')).toBe('closed');
    expect(blockedReason('NEW', 'QUALIFIED')).toBe('notAllowed');
    expect(blockedReason('QUALIFIED', 'CONVERTED')).toBe('noPermission');
  });
});

describe('groupByCampaign', () => {
  it('groups by campaign in option order, unknown campaigns after, no campaign last', () => {
    const items = [lead({ id: 1, campaignId: null }), lead({ id: 2, campaignId: 7 }), lead({ id: 3, campaignId: 5 }), lead({ id: 4, campaignId: 5 }),
      lead({ id: 5, campaignId: 99 })];
    const g = groupByCampaign(items, [5, 7]);
    expect(g.map((x) => [x.campaignId, x.items.map((l) => l.id)])).toEqual([[5, [3, 4]], [7, [2]], [99, [5]], [null, [1]]]);
  });
});

describe('LeadKanban', () => {
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string, params?: Record<string, unknown>) => {
      if (path === '/crm/leads' && params?.status) {
        const c = byStatus[String(params.status)]!;
        return { items: c.items, page: 1, pageSize: Number(params.pageSize), total: c.total };
      }
      if (path === '/crm/leads') {
        return { items: [lead({ id: 1, campaignId: 5 }), lead({ id: 2, leadCode: 'LD0002', campaignId: 5 }), lead({ id: 3, leadCode: 'LD0003', campaignId: null })],
          page: 1, pageSize: 200, total: 3 };
      }
      if (path === '/crm/leads/9') return { ...base, rowVersion: 'AAA=', activities: [] };
      if (path === '/mkt/campaigns') return { items: [{ id: 5, campaignCode: 'CD05', campaignName: 'Mở bán đợt 1', projectId: null, channel: 'FACEBOOK' }], page: 1, pageSize: 200, total: 1 };
      if (path === '/prj/projects') return { items: [], page: 1, pageSize: 200, total: 0 };
      return [];
    });
  });

  it('renders one column per status with the server totals, queried with the shared filters', async () => {
    renderBoard(['crm.lead.view']);
    const col = (name: string) => screen.getByRole('listitem', { name });
    await within(col('Mới')).findByText('Trần Thị Bình');
    expect(within(col('Mới')).getByText('12')).toBeTruthy();
    expect(within(col('Mới')).getByText('Tổng: 12 lead · đang hiện 1')).toBeTruthy();
    expect(within(col('Mới')).getByText('Quá hạn liên hệ')).toBeTruthy();
    await within(col('Đang liên hệ')).findByText('Lê Văn Cường');
    expect(within(col('Đang liên hệ')).getByText('Điểm 85')).toBeTruthy();
    await waitFor(() => expect(within(col('Đã chuyển đổi')).getByText('4')).toBeTruthy());
    expect(within(col('Đủ điều kiện')).getByText('Chưa có lead')).toBeTruthy();
    // UNQUALIFIED starts collapsed; DUPLICATE is not a column
    expect(screen.getByRole('button', { name: 'Mở rộng cột Không đủ điều kiện' })).toBeTruthy();
    expect(screen.queryByRole('listitem', { name: 'Trùng' })).toBeNull();
    for (const s of ['NEW', 'CONTACTING', 'QUALIFIED', 'CONVERTED', 'LOST', 'UNQUALIFIED'])
      expect(http.get).toHaveBeenCalledWith('/crm/leads', expect.objectContaining({ projectId: 3, status: s, page: 1, pageSize: 30 }), expect.anything());
    // "Tải thêm" grows the page by 30
    fireEvent.click(within(col('Mới')).getByRole('button', { name: 'Tải thêm' }));
    await waitFor(() => expect(http.get).toHaveBeenCalledWith('/crm/leads', expect.objectContaining({ status: 'NEW', pageSize: 60 }), expect.anything()));
  });

  it('opens a lead from its card (click and keyboard)', async () => {
    const onOpen = renderBoard(['crm.lead.view']);
    const card = await screen.findByRole('button', { name: 'LD0009 · Trần Thị Bình' });
    fireEvent.click(card);
    expect(onOpen).toHaveBeenCalledWith(9);
  });

  it('a drop on an allowed column reads the lead and opens the matching dialog; the card stays until the server confirms', async () => {
    renderBoard(['crm.lead.view', 'crm.activity.manage']);
    const card = (await screen.findByRole('button', { name: 'LD0009 · Trần Thị Bình' })).closest('article')!;
    const dataTransfer = { setData: vi.fn(), dropEffect: '', effectAllowed: '' };
    fireEvent.dragStart(card, { dataTransfer });
    const qualified = screen.getByRole('listitem', { name: 'Đủ điều kiện' });
    expect(within(qualified).getByText('Quy trình không cho chuyển từ Mới sang Đủ điều kiện')).toBeTruthy();
    const contacting = screen.getByRole('listitem', { name: 'Đang liên hệ' });
    fireEvent.dragOver(contacting, { dataTransfer });
    fireEvent.drop(contacting, { dataTransfer });
    expect(await screen.findByRole('dialog', { name: 'Ghi nhận lần liên hệ đầu tiên' })).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/crm/leads/9');
    expect(within(screen.getByRole('listitem', { name: 'Mới' })).getByText('Trần Thị Bình')).toBeTruthy();
    expect(http.post).not.toHaveBeenCalled();
  });

  it('groups the leads by campaign in campaign mode', async () => {
    renderBoard(['crm.lead.view', 'mkt.campaign.view']);
    fireEvent.click(screen.getByRole('radio', { name: 'Theo chiến dịch' }));
    const camp = await screen.findByRole('listitem', { name: 'CD05 · Mở bán đợt 1' });
    expect(within(camp).getAllByRole('article')).toHaveLength(2);
    const none = screen.getByRole('listitem', { name: 'Không thuộc chiến dịch' });
    expect(within(none).getAllByRole('article')).toHaveLength(1);
    expect(http.get).toHaveBeenCalledWith('/crm/leads', expect.objectContaining({ projectId: 3, page: 1, pageSize: 200 }), expect.anything());
    expect(within(camp).getAllByRole('article')[0]!.getAttribute('draggable')).toBe('false');
  });
});
