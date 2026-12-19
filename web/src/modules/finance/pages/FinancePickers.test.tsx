import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { PayablesPage } from './PayablesPage';
import { PaymentRequestsPage } from './PaymentRequestsPage';
import { RefundsPage } from './RefundsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: 20, total: items.length });
const lists: Record<string, unknown> = {
  '/crm/customers': paged([{ id: 7, customerCode: 'KH007', fullName: 'Nguyễn Văn An', phoneMasked: '090****111' }]),
  '/sal/transactions': paged([{ id: 31, transactionNo: 'GD031', projectId: 1, propertyCode: 'A-1201', primaryCustomerId: 7, customerName: 'Nguyễn Văn An',
    status: 'DEPOSITED' }]),
  '/ctr/contracts': paged([{ id: 55, contractNo: 'HD055', transactionId: 31, transactionNo: 'GD031', status: 'SIGNED' }]),
  '/pur/suppliers': [{ id: 4, supplierCode: 'NCC04', supplierName: 'Công ty Thép Việt', status: 'ACTIVE', bankName: 'VCB', bankAccountNoMasked: '****6789' }],
  '/pur/orders': paged([{ id: 90, orderNo: 'PO090', supplierName: 'Công ty Thép Việt', projectId: 1, totalAmount: 162_800_000, status: 'ISSUED' }]),
  '/prj/projects': paged([{ id: 1, projectCode: 'PK1', projectName: 'Dự án Phú Khang', status: 'ACTIVE' }]),
  '/bud/cost-codes': [{ costCode: 'XD.MONG', description: 'Phần móng', inApprovedBudget: true }],
};

function renderPage(page: React.ReactElement, permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((path: string) => Promise.resolve(path in lists ? lists[path] : path === '/fin/payment-requests' ? paged([]) : []));
  http.post.mockReset().mockImplementation((_path: string, body: unknown) => Promise.resolve({ id: 1, requestNo: 'DN1', ...(body as object) }));
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter>{page}</MemoryRouter></QueryClientProvider>);
}

async function pick(label: string, text: string, option: RegExp) {
  fireEvent.change(screen.getByRole('combobox', { name: label }), { target: { value: text } });
  fireEvent.click(await screen.findByRole('option', { name: option }));
}
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
const lastGet = (path: string) => [...http.get.mock.calls].reverse().find((c) => c[0] === path);

describe('finance forms use searchable pickers, the payload still carries ids (ADR-105)', () => {
  afterEach(cleanup);

  it('refund: choosing the deal fills its customer, the contract list follows the deal', async () => {
    renderPage(<RefundsPage />, ['fin.refund.request', 'fin.payment.view']);
    await pick('Giao dịch', 'GD03', /GD031.*Nguyễn Văn An · A-1201/);
    expect((screen.getByRole('combobox', { name: 'Khách hàng' }) as HTMLInputElement).value).toBe('Nguyễn Văn An');
    await pick('Hợp đồng', 'HD', /HD055/);
    expect(lastGet('/ctr/contracts')?.[1]).toMatchObject({ q: 'HD', transactionId: 31 });
    type('Lý do', 'Khách hủy giao dịch theo thỏa thuận');
    type('Số tiền', '5.000.000');
    type('Người nhận', 'Nguyễn Văn An');
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(http.post).toHaveBeenCalled());
    expect(http.post).toHaveBeenCalledWith('/fin/refunds', expect.objectContaining({ customerId: 7, transactionId: 31, contractId: 55, amount: 5_000_000 }),
      expect.objectContaining({ idempotencyKey: expect.any(String) }));
  });

  it('refund: the customer list shows the masked phone only', async () => {
    renderPage(<RefundsPage />, ['fin.refund.request']);
    fireEvent.change(screen.getByRole('combobox', { name: 'Khách hàng' }), { target: { value: 'An' } });
    const o = await screen.findByRole('option', { name: /KH007/ });
    expect(o.textContent).toContain('090****111');
    expect(lastGet('/crm/customers')?.[1]).toMatchObject({ search: 'An' });
  });

  it('supplier invoice against a contract: supplier, project and cost code are picked; ids / code are sent', async () => {
    renderPage(<PayablesPage />, ['pur.invoice.record']);
    await pick('Nhà cung cấp', 'thép', /NCC04/);
    await pick('Dự án', 'phú', /PK1.*Dự án Phú Khang/);
    await pick('Mã chi phí', 'móng', /XD\.MONG.*Phần móng/);
    expect(lastGet('/bud/cost-codes')?.[1]).toMatchObject({ q: 'móng', projectId: 1 });
    type('Số hợp đồng nhà thầu', 'HĐ thi công 01/2026');
    type('Số hóa đơn', '0000123');
    type('Tiền trước thuế', '100.000.000');
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(http.post).toHaveBeenCalled());
    const body = http.post.mock.calls[0]![1] as Record<string, unknown>;
    expect(body).toMatchObject({ supplierId: 4, projectId: 1, costCode: 'XD.MONG', contractRef: 'HĐ thi công 01/2026', amountBeforeTax: 100_000_000 });
    expect(body).not.toHaveProperty('orderId');
  });

  it('supplier invoice against an order: only the order id is sent', async () => {
    renderPage(<PayablesPage />, ['pur.invoice.record']);
    await pick('Nhà cung cấp', 'thép', /NCC04/);
    await pick('Đơn mua (nếu có)', 'PO', /PO090/);
    expect(screen.queryByRole('combobox', { name: 'Dự án' })).toBeNull();
    type('Số hóa đơn', '0000124');
    type('Tiền trước thuế', '148.000.000');
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(http.post).toHaveBeenCalled());
    const body = http.post.mock.calls[0]![1] as Record<string, unknown>;
    expect(body).toMatchObject({ supplierId: 4, orderId: 90 });
    expect(body).not.toHaveProperty('projectId');
  });

  it('payment request: supplier bank account shown from the picked supplier, project and cost code sent as before', async () => {
    renderPage(<PaymentRequestsPage />, ['fin.payment.request']);
    await pick('Nhà cung cấp', 'thép', /NCC04/);
    expect(await screen.findByText(/\*\*\*\*6789/)).toBeTruthy();
    await pick('Dự án', 'PK', /PK1/);
    await pick('Mã chi phí', 'xd.khac', /Dùng mã “xd.khac”/);   // a code no budget declares yet stays allowed
    type('Số tiền (tạm ứng, không gắn hóa đơn)', '2.000.000');
    type('Nội dung', 'Tạm ứng vật tư');
    fireEvent.click(screen.getByRole('button', { name: 'Tạo đề nghị' }));
    await waitFor(() => expect(http.post).toHaveBeenCalled());
    expect(http.post.mock.calls[0]![1]).toMatchObject({ payeeType: 'SUPPLIER', supplierId: 4, projectId: 1, costCode: 'xd.khac', amount: 2_000_000 });
  });
});
