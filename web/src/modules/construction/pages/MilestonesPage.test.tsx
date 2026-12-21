import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider, ToastProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { MilestonesPage } from './MilestonesPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const ms = (id: number, code: string, status: string, reportedBy: number | null) => ({ id, projectId: 3, subdivisionId: null, milestoneCode: code, milestoneName: `Mốc ${code}`,
  plannedDate: '2026-12-01', status, reachedDate: status === 'PLANNED' ? null : '2026-12-10', evidenceDocumentId: status === 'PLANNED' ? null : 77, reportedBy,
  confirmedBy: null, confirmedAt: null, installmentsDated: 0, note: null, statusReason: null, rowVersion: `${id}0` });

const me = (permissions: string[], userId = 1) =>
  useAuthStore.setState({ me: { userId, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });

function renderPage(url = '/app/ops/milestones?projectId=3') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}><MemoryRouter initialEntries={[url]}><ToastProvider><ConfirmProvider><MilestonesPage /></ConfirmProvider></ToastProvider></MemoryRouter></QueryClientProvider>,
  );
}

describe('MilestonesPage (wave 2 design system)', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });
  beforeEach(() => {
    http.get.mockReset().mockImplementation(async (path: string) => {
      if (path === '/prj/projects') return { items: [{ id: 3, projectCode: 'DA-01', projectName: 'Dự án A' }] };
      if (path === '/ops/milestones') return [ms(1, 'MONG', 'REPORTED', 2), ms(2, 'NOC', 'PLANNED', null), ms(3, 'HT', 'REPORTED', 1)];
      if (path === '/ops/milestone-maps') return [];
      throw new Error(`unexpected ${path}`);
    });
    http.post.mockReset().mockImplementation(async () => ({}));
  });

  it('asks to choose a project first', async () => {
    me(['ops.milestone.view']);
    renderPage('/app/ops/milestones');
    expect(await screen.findAllByText('Chọn dự án để xem mốc tiến độ')).not.toHaveLength(0);
    expect(http.get.mock.calls.map((c) => c[0])).toEqual(['/prj/projects']);
  });

  it('confirms a reported milestone through the dialog; the reporter is not offered confirmation', async () => {
    me(['ops.milestone.view', 'ops.milestone.confirm'], 1);
    renderPage();
    const table = await screen.findByRole('table', { name: 'Mốc tiến độ thi công' });
    await within(table).findByText('MONG');
    expect(within(table).getAllByText('01/12/2026', { selector: 'td' })[0]!.className).toMatch(/text-right/);
    // MONG was reported by user 2 → confirm offered; HT was reported by me → only "Trả lại".
    expect(within(table).getAllByRole('button', { name: 'Xác nhận' })).toHaveLength(1);
    expect(within(table).getAllByRole('button', { name: 'Trả lại' })).toHaveLength(2);
    fireEvent.click(within(table).getByRole('button', { name: 'Xác nhận' }));
    const dialog = await screen.findByRole('dialog', { name: /Xác nhận mốc MONG\?/ });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/ops/milestones/1/confirm', expect.objectContaining({ id: 1, action: 'confirm', rowVersion: '10' })));
  });

  it('send-back requires a reason', async () => {
    me(['ops.milestone.view', 'ops.milestone.confirm'], 1);
    renderPage();
    const table = await screen.findByRole('table', { name: 'Mốc tiến độ thi công' });
    await within(table).findByText('HT');
    fireEvent.click(within(table).getAllByRole('button', { name: 'Trả lại' })[1]!);
    const dialog = await screen.findByRole('dialog', { name: 'Trả lại mốc HT' });
    const ok = within(dialog).getByRole('button', { name: 'Trả lại' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Thiếu biên bản' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/ops/milestones/3/send-back', expect.objectContaining({ reason: 'Thiếu biên bản', rowVersion: '30' })));
  });

  it('report opens a form dialog with the reached date and the acceptance record', async () => {
    me(['ops.milestone.view', 'ops.milestone.report'], 1);
    renderPage();
    const table = await screen.findByRole('table', { name: 'Mốc tiến độ thi công' });
    fireEvent.click(await within(table).findByRole('button', { name: 'Báo cáo đạt' }));
    const dialog = await screen.findByRole('dialog', { name: 'Báo cáo đạt mốc NOC' });
    expect(within(dialog).getByLabelText(/Ngày đạt/)).toBeTruthy();
    expect((within(dialog).getByRole('button', { name: 'Báo cáo đạt' }) as HTMLButtonElement).disabled).toBe(true); // no record chosen yet
    expect(http.post).not.toHaveBeenCalled();
  });
});
