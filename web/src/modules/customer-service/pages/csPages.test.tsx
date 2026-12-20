import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { Ticket } from '../api';
import { TicketDetailPage } from './TicketDetailPage';
import { TicketsPage } from './TicketsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));
vi.mock('../../../domain-ui/AiContextActions', () => ({ AiAskButtons: () => null }));
vi.mock('../../../domain-ui/AiDraft', () => ({ useAiDraftAvailable: () => false, AiDraftButton: () => null, AiDraftNotices: () => null }));
vi.mock('../../../platform/pickers', () => ({ PropertyPicker: () => null }));

function screenWidth(px: number) {
  window.matchMedia = ((query: string) => {
    const max = Number(/max-width:\s*([\d.]+)px/.exec(query)?.[1] ?? Infinity);
    return { matches: px <= max, media: query, onchange: null, addEventListener: () => {}, removeEventListener: () => {}, addListener: () => {},
      removeListener: () => {}, dispatchEvent: () => false } as unknown as MediaQueryList;
  }) as typeof window.matchMedia;
}
const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 7, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });
function mount(node: ReactNode, path = '/', route = '*') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><ToastProvider><ConfirmProvider>
      <MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={node} /><Route path="/app/tickets/:id" element={<h1>Yêu cầu mở</h1>} /></Routes></MemoryRouter>
    </ConfirmProvider></ToastProvider></QueryClientProvider>,
  );
}
const ticket = (patch: Partial<Ticket> = {}): Ticket => ({
  id: 11, ticketNo: 'YC-11', legalEntityId: 1, customerId: 3, customerName: 'Nguyễn Văn A', projectId: null, propertyId: null, propertyCode: 'A-1201', category: 'WARRANTY',
  subCategoryCode: null, priority: 'HIGH', channel: 'HOTLINE', subject: 'Thấm trần nhà tắm', description: 'Trần bị thấm', assignedUserId: 7, assignedAt: null,
  firstResponseDueAt: null, firstRespondedAt: null, resolutionDueAt: '2026-12-20T03:00:00Z', resolvedAt: null, resolvedBy: null, resolution: null, confirmationChannel: null,
  closedAt: null, customerRating: null, customerFeedback: null, reopenCount: 0, status: 'IN_PROGRESS', statusReason: null, responseOverdue: false, resolutionOverdue: true,
  createdBy: 7, createdAt: '2026-12-18T03:00:00Z', rowVersion: 'rv', activities: [], ...patch,
});

describe('CSKH screens (wave 2)', () => {
  beforeEach(() => { screenWidth(1440); http.get.mockReset(); http.post.mockReset(); });
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('ticket list: DataTable with the same columns, overdue badge, keyboard row open, filters sent to the same API', async () => {
    me(['cs.ticket.view']);
    http.get.mockResolvedValue({ items: [ticket()], page: 1, pageSize: 50, total: 1 });
    mount(<TicketsPage />);
    const table = await screen.findByRole('table', { name: 'Yêu cầu & khiếu nại khách hàng' });
    expect(within(table).getAllByRole('columnheader')).toHaveLength(7);
    const row = await within(table).findByRole('row', { name: /YC-11/ });
    expect(within(row).getByText('Quá hạn')).toBeTruthy();
    fireEvent.change(screen.getByRole('combobox', { name: 'Trạng thái' }), { target: { value: 'NEW' } });
    await waitFor(() => expect(http.get).toHaveBeenLastCalledWith('/cs/tickets', { status: 'NEW', category: undefined, overdue: undefined, q: undefined }, expect.anything()));
    fireEvent.keyDown(await within(screen.getByRole('table')).findByRole('row', { name: /YC-11/ }), { key: 'Enter' });
    expect(await screen.findByRole('heading', { name: 'Yêu cầu mở' })).toBeTruthy();
  });

  it('a step that needs text asks in the design-system dialog (no window.prompt) and posts the same body', async () => {
    me(['cs.ticket.manage', 'cs.ticket.view']);
    const promptSpy = vi.spyOn(window, 'prompt');
    http.get.mockResolvedValue(ticket());
    http.post.mockResolvedValue(ticket({ status: 'RESOLVED' }));
    mount(<TicketDetailPage />, '/app/tickets/11', '/app/tickets/:id');
    fireEvent.click(await screen.findByRole('button', { name: 'Đã giải quyết' }));
    const dialog = await screen.findByRole('dialog', { name: 'Đã giải quyết' });
    const ok = within(dialog).getByRole('button', { name: 'Đã giải quyết' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox', { name: /Kết quả giải quyết gửi khách/ }), { target: { value: 'Đã chống thấm lại trần' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/cs/tickets/11/resolve', { rowVersion: 'rv', content: 'Đã chống thấm lại trần' }));
    expect(promptSpy).not.toHaveBeenCalled();
    promptSpy.mockRestore();
  });

  it('phone (390 px): ticket actions move to the sticky bottom bar', async () => {
    screenWidth(390);
    me(['cs.ticket.manage', 'cs.ticket.view']);
    http.get.mockResolvedValue(ticket());
    mount(<TicketDetailPage />, '/app/tickets/11', '/app/tickets/:id');
    const bar = await screen.findByTestId('cs-action-bar');
    expect(within(bar).getAllByRole('button').map((b) => b.textContent)).toEqual(['Chờ khách', 'Đã giải quyết']);
  });
});
