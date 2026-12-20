import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ApprovalInboxPage, SHORTCUTS } from './ApprovalInboxPage';
import { delegationState } from './DelegationsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const task = (id: number, title: string) => ({
  taskId: id, instanceId: 100 + id, documentType: 'PRICE_LIST', documentId: 5, documentNo: `BG-${id}`, title, amount: 1500000, legalEntityId: 1,
  stepNo: 1, stepName: 'Trưởng phòng', status: 'PENDING', dueAt: null, actedAt: null, submittedBy: 2, submittedAt: '2026-12-01T02:00:00Z',
  delegatedFromUserId: null, instanceStatus: 'PENDING', rowVersion: 'AAA=', isOverdue: id === 2,
});
const instance = { id: 101, documentType: 'PRICE_LIST', documentId: 5, documentNo: 'BG-1', title: 'Bảng giá tháng 12', amount: 1500000, variant: null,
  currentStepNo: 1, submittedBy: 2, submittedByName: 'Lan', submittedAt: '2026-12-01T02:00:00Z', completedAt: null, status: 'PENDING', tasks: [], history: [] };

function setup() {
  http.get.mockReset().mockImplementation((url: string) => Promise.resolve(url === '/wf/tasks'
    ? { items: [task(1, 'Bảng giá tháng 12'), task(2, 'Chính sách bán hàng')], page: 1, pageSize: 20, total: 2 }
    : instance));
  http.post.mockReset().mockResolvedValue(instance);
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={['/app/approvals']}><ApprovalInboxPage /></MemoryRouter></QueryClientProvider>);
}

describe('approval inbox', () => {
  afterEach(cleanup);

  it('lists the tasks and moves focus with the arrow keys', async () => {
    setup();
    const list = await screen.findByRole('list', { name: 'Cần tôi duyệt' });
    const rows = within(list).getAllByRole('button');
    expect(rows).toHaveLength(2);
    const [first, second] = rows as [HTMLElement, HTMLElement];
    expect(within(second).getByText('Quá hạn')).toBeTruthy();
    first.focus();
    fireEvent.keyDown(first, { key: 'ArrowDown' });
    expect(document.activeElement).toBe(second);
    fireEvent.keyDown(second, { key: 'Home' });
    expect(document.activeElement).toBe(first);
  });

  it('opens a task in the drawer and requires a comment to reject', async () => {
    setup();
    const list = await screen.findByRole('list', { name: 'Cần tôi duyệt' });
    fireEvent.click(within(list).getAllByRole('button')[0]!);
    const drawer = await screen.findByRole('dialog');
    fireEvent.click(within(drawer).getByRole('button', { name: 'Từ chối' }));
    const dialog = await screen.findByRole('dialog', { name: 'Từ chối' });
    const submit = within(dialog).getByRole('button', { name: 'Từ chối' }) as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Sai đơn giá' } });
    expect(submit.disabled).toBe(false);
    fireEvent.click(submit);
    await vi.waitFor(() => expect(http.post).toHaveBeenCalledWith('/wf/tasks/1/act', { action: 'REJECT', comment: 'Sai đơn giá', rowVersion: 'AAA=' }));
  });

  it('maps the single-key shortcuts to the three actions', () => {
    expect(SHORTCUTS).toEqual({ a: 'APPROVE', r: 'REJECT', t: 'RETURN' });
  });
});

describe('delegation state', () => {
  const d = { status: 'ACTIVE', startDate: '2026-12-01', endDate: '2026-12-10' } as Parameters<typeof delegationState>[0];
  it('is in force, upcoming, expired or cancelled', () => {
    expect(delegationState(d, '2026-12-05').key).toBe('wf.inForce');
    expect(delegationState(d, '2026-11-20').key).toBe('wf.upcoming');
    expect(delegationState(d, '2026-12-20').key).toBe('wf.expired');
    expect(delegationState({ ...d, status: 'CANCELLED' }, '2026-12-05').key).toBe('wf.cancelled');
  });
});
