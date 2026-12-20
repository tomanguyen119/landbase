import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { CashAccountsPage } from './CashAccountsPage';
import { PayablesPage } from './PayablesPage';
import { PaymentRequestsPage } from './PaymentRequestsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const request = {
  id: 12, legalEntityId: 1, requestNo: 'DN012', payeeType: 'SUPPLIER', supplierId: 4, refundId: null, projectId: null, costCode: null, purpose: 'Thanh toán thép đợt 1',
  amount: 150_000_000, method: 'BANK_TRANSFER', payeeName: 'Công ty Thép Việt', payeeBankName: 'VCB', payeeBankAccountNo: '0011006789', payeeBankAccountName: 'THEP VIET',
  dueDate: null, budgetCheck: 'WITHIN', budgetNote: null, status: 'APPROVED', createdBy: 7, createdAt: '2026-12-10T02:00:00Z', approvedBy: 8, statusReason: null,
  rowVersion: 'r1', bankChangePending: false, allocations: [{ invoiceId: 3, invoiceNo: 'HD0003', dueDate: '2026-12-31', invoiceTotal: 150_000_000, amount: 150_000_000 }],
  payments: [],
};
const data: Record<string, unknown> = {
  '/fin/payment-requests': { items: [{ ...request, allocations: undefined, payments: undefined }], page: 1, pageSize: 20, total: 1 },
  '/fin/payment-requests/12': request,
  '/fin/cash-accounts': [{ id: 2, legalEntityId: 1, accountCode: 'NH01', accountName: 'VCB chính', kind: 'BANK', bankName: 'VCB', bankAccountNo: '001', openingBalance: 0,
    openingDate: '2026-01-01', glAccountId: null, status: 'ACTIVE', rowVersion: 'c1', balance: 500_000_000 }],
  '/fin/cash-accounts/2/book': { account: {}, from: '2026-12-01', to: '2026-12-20', openingBalance: 100_000_000, totalIn: 400_000_000, totalOut: 0,
    closingBalance: 500_000_000, lines: [{ date: '2026-12-05', kind: 'RECEIPT', documentId: 1, documentNo: 'PT001', description: null, in: 400_000_000, out: 0, balance: 500_000_000 }] },
  '/fin/payables/aging': { asOf: '2026-12-20', buckets: ['NOT_DUE', 'D1_30'], rows: [{ supplierId: 4, supplierName: 'Công ty Thép Việt', buckets: { NOT_DUE: 100, D1_30: 50 }, total: 150, invoiceCount: 2 }],
    totals: { NOT_DUE: 100, D1_30: 50 }, total: 150 },
  '/fin/settings': { matchTolerancePct: null, matchToleranceAmount: null, budgetCheck: 'WARN', isDefault: true },
};

function renderPage(page: React.ReactElement, permissions: string[], userId = 1) {
  useAuthStore.getState().setMe({ userId, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((p: string) => Promise.resolve(p in data ? data[p] : []));
  http.post.mockReset().mockResolvedValue(request);
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter>{page}</MemoryRouter></QueryClientProvider>);
}

afterEach(cleanup);

describe('finance screens (wave 2 design system)', () => {
  it('payment requests: DataTable list; Enter on a row opens the request in a side drawer with its allocations and totals', async () => {
    renderPage(<PaymentRequestsPage />, ['fin.payment.view', 'fin.payment.execute']);
    const row = await screen.findByRole('row', { name: 'DN012 – Công ty Thép Việt' });
    expect(within(row).getByText('150.000.000 ₫').closest('td')!.className).toContain('num');
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: 'DN012 – Công ty Thép Việt' });
    expect(await within(drawer).findByText('HD0003')).toBeTruthy();
    expect(within(drawer).getByText('Tổng cộng').closest('tfoot')).toBeTruthy();
    // a second person pays: the pay form is there for a holder of fin.payment.execute who is not the author
    expect(within(drawer).getByRole('button', { name: 'Lập phiếu chi' })).toBeTruthy();
  });

  it('payment requests: the author of the request is not offered the payment (SoD)', async () => {
    renderPage(<PaymentRequestsPage />, ['fin.payment.view', 'fin.payment.execute'], 7);
    fireEvent.click(await screen.findByRole('row', { name: 'DN012 – Công ty Thép Việt' }));
    const drawer = await screen.findByRole('dialog', { name: 'DN012 – Công ty Thép Việt' });
    await within(drawer).findByText('HD0003');
    expect(within(drawer).queryByRole('button', { name: 'Lập phiếu chi' })).toBeNull();
  });

  it('payables: AP aging in a dense table with a totals row; a supplier row opens its ledger by keyboard', async () => {
    renderPage(<PayablesPage />, ['fin.payable.view']);
    const row = await screen.findByRole('row', { name: 'Công ty Thép Việt' });
    expect(screen.getByRole('columnheader', { name: 'Chưa đến hạn' }).className).toContain('text-right');
    const foot = screen.getAllByText('Tổng cộng').map((e) => e.closest('tfoot')).find(Boolean)!;
    expect(within(foot).getByText('150 ₫')).toBeTruthy();
    fireEvent.keyDown(row, { key: 'Enter' });
    await waitFor(() => expect(http.get.mock.calls.some((c) => c[0] === '/fin/payables/suppliers/4/ledger')).toBe(true));
  });

  it('cash book: opening row, movements and the closing totals row', async () => {
    renderPage(<CashAccountsPage />, ['fin.cash.view']);
    fireEvent.click(await screen.findByRole('row', { name: 'NH01 – VCB chính' }));
    const opening = (await screen.findByText('Số dư đầu kỳ')).closest('tr')!;
    expect(within(opening).getByText('100.000.000 ₫')).toBeTruthy();
    const closing = screen.getByText('Cuối kỳ').closest('tr')!;
    expect(closing.parentElement!.tagName).toBe('TFOOT');
    expect(within(closing).getAllByText('500.000.000 ₫').length).toBeGreaterThan(0);
  });
});
