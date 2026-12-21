import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { HttpError } from '../../../platform/http/errors';
import { ContractDetailPage } from './ContractDetailPage';
import { OrderDetailPage } from './OrderDetailPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), upload: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

/**
 * LD-020 / BR-FIN-02: FIN_BUDGET_CONTROL = REQUIRE_APPROVAL refuses an over-budget commitment with BUD_OVER_BUDGET_APPROVAL_REQUIRED until the
 * approver gives a reason. The screens ask "Lý do vượt ngân sách" and send the same action again with overBudgetReason.
 */
const serverMessage = 'Cam kết sau PO-0007 là 115.000.000 đ, vượt ngân sách đã duyệt 100.000.000 đ (dung sai 10%: tối đa 110.000.000 đ).';
const approvalRequired = () => new HttpError(422, 'BUD_OVER_BUDGET_APPROVAL_REQUIRED', serverMessage);

const line = { id: 11, seq: 1, description: 'Cọc bê tông', unit: 'lô', quantity: 1, unitPrice: 10_000_000, amount: 10_000_000, receivedQuantity: 0, costCode: 'XD.MONG' };
const order = { id: 7, orderNo: 'PO-0007', supplierId: 4, supplierName: 'Công ty Thép Việt', projectId: 1, requestId: 6, requestNo: 'DNM006',
  orderDate: '2026-12-01', expectedDate: null, subTotal: 10_000_000, vatAmount: 0, totalAmount: 10_000_000, terms: null, paymentTermDays: null, status: 'DRAFT',
  createdBy: 2, issuedAt: null, statusReason: null, rowVersion: 'o1', lines: [line], receipts: [] };
const position = { originalValue: 10_000_000, currentValue: 10_000_000, approvedVariations: 0, acceptedValue: 0, certifiedGross: 0, advancePaid: 0,
  advanceRecovered: 0, advanceOutstanding: 0, retentionHeld: 0, retentionReleased: 0, certifiedNet: 0, invoicedAmount: 0, remainingValue: 10_000_000 };
const boq = { id: 21, seq: 1, itemCode: 'M01', description: 'Bê tông móng', unit: 'm3', quantity: 10, unitPrice: 1_000_000, amount: 10_000_000,
  costCode: 'XD.MONG', variationId: null, acceptedQuantity: 0, acceptedAmount: 0 };
const contract = (status: 'DRAFT' | 'ACTIVE', variations: unknown[] = []) => ({ id: 9, contractNo: 'HD-0009', supplierId: 4, supplierName: 'Công ty Xây dựng A',
  projectId: 1, contractType: 'CONSTRUCTION', priceType: 'FIXED_UNIT_PRICE', title: 'Thi công móng', signedDate: '2026-12-01', originalValue: 10_000_000,
  currentValue: 10_000_000, advanceAmount: 0, advanceRecoveryPct: 0, retentionPct: 0, paymentTermDays: 15, documentId: 55, status, createdBy: 2,
  settlementRequestedBy: null, settledValue: null, statusReason: null, rowVersion: 'c1', lines: [boq], variations, acceptances: [], certificates: [], position });
const variation = { id: 31, variationNo: 'PS-0001', title: 'Gia cố móng', reason: 'Thiết kế điều chỉnh', amount: 0, status: 'DRAFT', createdBy: 2,
  statusReason: null, rowVersion: 'v1', lines: [{ id: 41, contractLineId: 21, description: null, unit: null, unitPrice: null, quantityDelta: 2, amount: 2_000_000 }] };

function renderAt(path: string, routes: React.ReactElement, permissions: string[], data: Record<string, unknown>) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((p: string) => Promise.resolve(p in data ? data[p] : null));
  http.post.mockReset();
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ConfirmProvider><MemoryRouter initialEntries={[path]}><Routes>{routes}</Routes></MemoryRouter></ConfirmProvider></QueryClientProvider>);
}
const renderOrder = () => renderAt('/app/pur/orders/7', <Route path="/app/pur/orders/:id" element={<OrderDetailPage />} />,
  ['pur.order.view', 'pur.order.issue'], { '/pur/orders/7': order, '/pur/orders/7/vendor-activity': { response: null, invoices: [], canReview: false } });
const renderContract = (c: ReturnType<typeof contract>) => renderAt('/app/pur/contracts/9', <Route path="/app/pur/contracts/:id" element={<ContractDetailPage />} />,
  ['pur.contract.view', 'pur.contract.approve'], { '/pur/contracts/9': c });

/** Types a reason in the dialog; the confirm button is enabled only once it has at least 5 characters. */
async function giveReason(confirmLabel: string, reason: string) {
  const dialog = await screen.findByRole('dialog', { name: 'Lý do vượt ngân sách' });
  expect(within(dialog).getByText(serverMessage)).toBeTruthy();
  const ok = within(dialog).getByRole('button', { name: confirmLabel }) as HTMLButtonElement;
  const field = within(dialog).getByLabelText(/Lý do vượt ngân sách/) as HTMLTextAreaElement;
  expect(ok.disabled).toBe(true);
  expect(field.maxLength).toBe(1000);
  fireEvent.change(field, { target: { value: 'abc' } });
  expect(ok.disabled).toBe(true);
  fireEvent.change(field, { target: { value: reason } });
  expect(ok.disabled).toBe(false);
  return { dialog, ok };
}

afterEach(cleanup);

describe('over-budget reason (FIN_BUDGET_CONTROL = REQUIRE_APPROVAL, LD-020)', () => {
  it('issuing an order: the refusal opens the reason dialog and the order is issued again with overBudgetReason', async () => {
    renderOrder();
    http.post.mockRejectedValueOnce(approvalRequired()).mockResolvedValueOnce({ ...order, status: 'ISSUED' });
    fireEvent.click(await screen.findByRole('button', { name: 'Phát hành đơn' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledTimes(1));
    expect(http.post.mock.calls[0]![1]).toMatchObject({ rowVersion: 'o1' });
    expect(http.post.mock.calls[0]![1].overBudgetReason).toBeUndefined();
    const { ok } = await giveReason('Phát hành đơn', '  Vật tư bổ sung đã được giám đốc dự án chấp thuận ');
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledTimes(2));
    expect(http.post.mock.calls[1]).toEqual(['/pur/orders/7/issue', expect.objectContaining({ rowVersion: 'o1',
      overBudgetReason: 'Vật tư bổ sung đã được giám đốc dự án chấp thuận' })]);
    // the first refusal is not left on screen as if the order had failed
    expect(screen.queryByText(/Người duyệt cần ghi lý do/)).toBeNull();
  });

  it('cancelling the dialog sends nothing more', async () => {
    renderOrder();
    http.post.mockRejectedValueOnce(approvalRequired());
    fireEvent.click(await screen.findByRole('button', { name: 'Phát hành đơn' }));
    const dialog = await screen.findByRole('dialog', { name: 'Lý do vượt ngân sách' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Quay lại' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(http.post).toHaveBeenCalledTimes(1);
  });

  it('a block (BUD_OVER_BUDGET) asks nothing and shows the Vietnamese message', async () => {
    renderOrder();
    http.post.mockRejectedValueOnce(new HttpError(422, 'BUD_OVER_BUDGET', 'server text'));
    fireEvent.click(await screen.findByRole('button', { name: 'Phát hành đơn' }));
    expect(await screen.findByText(/quy tắc kiểm soát ngân sách đang chặn/)).toBeTruthy();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(http.post).toHaveBeenCalledTimes(1);
  });

  it('putting a contract in force: same dialog, resent with the signed copy, the signing date and overBudgetReason', async () => {
    renderContract(contract('DRAFT'));
    http.post.mockRejectedValueOnce(approvalRequired()).mockResolvedValueOnce({ ...contract('ACTIVE') });
    fireEvent.click(await screen.findByRole('button', { name: 'Cho hiệu lực' }));
    const { ok } = await giveReason('Cho hiệu lực', 'Phát sinh gia cố móng theo yêu cầu thiết kế');
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledTimes(2));
    const [first, second] = http.post.mock.calls;
    expect(second![0]).toBe('/pur/contracts/9/activate');
    expect(second![1]).toEqual({ ...first![1], overBudgetReason: 'Phát sinh gia cố móng theo yêu cầu thiết kế' });
    expect(second![1].signedDate).toBeTruthy();
  });

  it('approving a variation that raises the contract value: same dialog, resent with overBudgetReason', async () => {
    renderContract(contract('ACTIVE', [variation]));
    http.post.mockRejectedValueOnce(approvalRequired()).mockResolvedValueOnce(contract('ACTIVE'));
    const row = (await screen.findByText('PS-0001')).closest('tr')!;
    fireEvent.click(within(row).getByRole('button', { name: 'Duyệt' }));
    const { ok } = await giveReason('Duyệt', 'Chủ đầu tư chấp thuận phát sinh');
    fireEvent.click(ok);
    await waitFor(() => expect(http.post).toHaveBeenCalledTimes(2));
    expect(http.post.mock.calls[1]![0]).toBe('/pur/variations/31/approve');
    expect(http.post.mock.calls[1]![1]).toEqual(expect.objectContaining({ rowVersion: 'v1', overBudgetReason: 'Chủ đầu tư chấp thuận phát sinh' }));
  });
});
