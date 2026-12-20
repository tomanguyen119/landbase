import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { AccountsPage } from './AccountsPage';
import { JournalDetailPage } from './JournalDetailPage';
import { JournalsPage } from './JournalsPage';
import { TrialBalancePage } from './TrialBalancePage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const journal = {
  id: 5, legalEntityId: 1, entryNo: 'BT0005', entryDate: '2026-12-01', periodId: 1, periodCode: '2026-12', description: 'Chi tạm ứng', sourceType: 'MANUAL',
  reversalOfEntryId: null, reversedByEntryId: null, totalDebit: 2_000_000, totalCredit: 2_000_000, status: 'SUBMITTED', createdBy: 2, createdAt: '2026-12-01T01:00:00Z',
  submittedBy: 2, postedBy: null, postedAt: null, statusReason: null, rowVersion: 'rv1',
  lines: [
    { id: 1, lineNo: 1, accountId: 11, accountCode: '141', accountName: 'Tạm ứng', debit: 2_000_000, credit: 0, description: null, projectId: null },
    { id: 2, lineNo: 2, accountId: 12, accountCode: '1111', accountName: 'Tiền mặt', debit: 0, credit: 2_000_000, description: null, projectId: null },
  ],
};
const data: Record<string, unknown> = {
  '/gl/entries': { items: [journal], page: 1, pageSize: 20, total: 1 },
  '/gl/entries/5': journal,
  '/gl/periods': [{ id: 3, legalEntityId: 1, periodCode: '2026-11', startDate: '2026-11-01', endDate: '2026-11-30', status: 'OPEN', lockedAt: null, rowVersion: 'p1' }],
  '/gl/trial-balance': { from: '2026-12-01', to: '2026-12-20', totalPeriodDebit: 2_000_000, totalPeriodCredit: 2_000_000, balanced: true, rows: [
    { accountId: 11, accountCode: '141', accountName: 'Tạm ứng', openingDebit: 0, openingCredit: 0, periodDebit: 2_000_000, periodCredit: 0, closingDebit: 2_000_000, closingCredit: 0 },
  ] },
};

function renderAt(path: string, routes: React.ReactElement, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((p: string) => Promise.resolve(p in data ? data[p] : []));
  http.post.mockReset().mockResolvedValue({ ...journal, id: 9 });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ConfirmProvider><MemoryRouter initialEntries={[path]}><Routes>{routes}</Routes></MemoryRouter></ConfirmProvider></QueryClientProvider>);
}

afterEach(cleanup);

describe('accounting screens (wave 2 design system)', () => {
  it('journal list: DataTable with headers, amounts right-aligned, Enter on a row opens the entry', async () => {
    renderAt('/app/gl/entries', <>
      <Route path="/app/gl/entries" element={<JournalsPage />} />
      <Route path="/app/gl/entries/:id" element={<p>detail</p>} />
    </>, ['gl.journal.view']);
    const row = await screen.findByRole('row', { name: 'BT0005 – Chi tạm ứng' });
    expect(screen.getByRole('columnheader', { name: 'Số tiền' })).toBeTruthy();
    expect(within(row).getByText('2.000.000 ₫').closest('td')!.className).toContain('text-right');
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(await screen.findByText('detail')).toBeTruthy();
  });

  it('return a submitted entry: the reason is asked in a dialog (required), the same API call carries it; cancelling sends nothing', async () => {
    renderAt('/app/gl/entries/5', <Route path="/app/gl/entries/:id" element={<JournalDetailPage />} />, ['gl.journal.view', 'gl.journal.post']);
    fireEvent.click(await screen.findByRole('button', { name: 'Trả lại' }));
    expect(screen.getByRole('button', { name: 'Ghi sổ' })).toBeTruthy();
    let dialog = await screen.findByRole('dialog', { name: 'Trả lại' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Quay lại' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Trả lại' }));
    dialog = await screen.findByRole('dialog', { name: 'Trả lại' });
    const ok = within(dialog).getByRole('button', { name: 'Trả lại' }) as HTMLButtonElement;
    expect(ok.disabled).toBe(true);
    fireEvent.change(within(dialog).getByLabelText(/Lý do/), { target: { value: 'Sai tài khoản' } });
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/gl/entries/5/return', { rowVersion: 'rv1', reason: 'Sai tài khoản' }));
  });

  it('the author cannot post their own entry (four-eyes): no "Ghi sổ" button', async () => {
    renderAt('/app/gl/entries/5', <Route path="/app/gl/entries/:id" element={<JournalDetailPage />} />, ['gl.journal.view', 'gl.journal.post']);
    useAuthStore.getState().setMe({ userId: 2, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1],
      permissions: ['gl.journal.view', 'gl.journal.post'], stepUpUntil: null });
    await screen.findByText('Tạm ứng');
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Ghi sổ' })).toBeNull());
    // debit / credit columns and the totals row (tfoot) in tabular figures
    const foot = screen.getByText('Cộng').closest('tr')!;
    expect(foot.parentElement!.tagName).toBe('TFOOT');
    expect(within(foot).getAllByText('2.000.000 ₫')).toHaveLength(2);
  });

  it('locking a period asks for confirmation in a dialog with the same text', async () => {
    renderAt('/app/gl/accounts', <Route path="/app/gl/accounts" element={<AccountsPage />} />, ['gl.account.view', 'gl.period.lock']);
    fireEvent.click(await screen.findByRole('button', { name: 'Khóa kỳ' }));
    const dialog = await screen.findByRole('dialog', { name: /Khóa kỳ 2026-11\?/ });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Khóa kỳ' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/gl/periods/3/lock', { id: 3, rowVersion: 'p1' }));
  });

  it('trial balance: grouped Nợ / Có headers and a totals row', async () => {
    renderAt('/app/gl/trial-balance', <Route path="/app/gl/trial-balance" element={<TrialBalancePage />} />, ['gl.journal.view']);
    await screen.findByText('Tạm ứng');
    expect(screen.getAllByRole('columnheader', { name: 'Nợ' })).toHaveLength(3);
    expect(screen.getByRole('columnheader', { name: 'Phát sinh' }).getAttribute('colspan')).toBe('2');
    expect(screen.getByText('Cộng').closest('tfoot')).toBeTruthy();
  });
});
