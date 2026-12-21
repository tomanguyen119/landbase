import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { useIdempotentMutation } from '../../platform/http/idempotency';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type Supplier = { id: number; legalEntityId: number; supplierCode: string; supplierName: string; taxCode: string | null; address: string | null; contactName: string | null;
  contactPhone: string | null; email: string | null; note: string | null; status: string; statusReason: string | null; rowVersion: string;
  /** ADR-096 (BQ-181): approved bank details; the number is always masked here. */
  bankName?: string | null; bankAccountNoMasked?: string | null; bankAccountName?: string | null; bankChangedAt?: string | null };
export type Item = { id: number; seq: number; description: string; unit: string; quantity: number; unitPrice: number; amount: number; receivedQuantity: number; costCode?: string | null };
export type PurchaseRequest = { id: number; requestNo: string; projectId: number; title: string; purpose: string | null; neededBy: string | null;
  estimatedAmount: number; orderedAmount: number; status: string; createdBy: number | null; statusReason: string | null; rowVersion: string; lines: Item[] };
export type Receipt = { id: number; receiptNo: string; receivedDate: string; note: string | null; lines: { orderLineId: number; quantity: number }[] };
export type Order = { id: number; orderNo: string; supplierId: number; supplierName: string; projectId: number; requestId: number; requestNo: string;
  orderDate: string; expectedDate: string | null; subTotal: number; vatAmount: number; totalAmount: number; terms: string | null; paymentTermDays?: number | null; status: string;
  createdBy: number | null; issuedAt: string | null; statusReason: string | null; rowVersion: string; lines: Item[]; receipts: Receipt[] };
export type OrderListItem = { id: number; orderNo: string; supplierName: string; requestNo: string; orderDate: string; totalAmount: number; status: string };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export type ItemInput = { description: string; unit: string; quantity: string; unitPrice: string; costCode?: string };

const useLe = () => useLegalEntityStore((s) => s.current);

export function useSuppliers(q?: string) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'suppliers', le, q], queryFn: ({ signal }) => http.get<Supplier[]>('/pur/suppliers', { q }, signal) });
}
export function useRequests(params: { status?: string; q?: string; projectId?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'requests', le, params], queryFn: ({ signal }) => http.get<Paged<PurchaseRequest>>('/pur/requests', params, signal) });
}
export function useRequest(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'request', le, id], queryFn: ({ signal }) => http.get<PurchaseRequest>(`/pur/requests/${id}`, undefined, signal) });
}
export function useOrders(params: { requestId?: number; status?: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'orders', le, params], queryFn: ({ signal }) => http.get<Paged<OrderListItem>>('/pur/orders', params, signal) });
}
export function useOrder(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'order', le, id], queryFn: ({ signal }) => http.get<Order>(`/pur/orders/${id}`, undefined, signal) });
}
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'projects', le], queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal) });
}

function usePurMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['pur'] }) });
}
/** Bank detail changes of a supplier (ADR-096): proposed by one person, approved by another who did not create the supplier's portal account. */
export type SupplierBankChange = { id: number; supplierId: number; bankName: string; bankAccountNo: string; bankAccountName: string; reason: string;
  status: 'PENDING' | 'APPROVED' | 'REJECTED'; createdBy: number | null; createdAt: string; reviewedBy: number | null; reviewedAt: string | null;
  reviewReason: string | null };
export function useSupplierBankChanges(supplierId: number) {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['pur', 'suppliers', 'bank-changes', supplierId, le],
    queryFn: ({ signal }) => http.get<SupplierBankChange[]>(`/pur/suppliers/${supplierId}/bank-changes`, undefined, signal) });
}
export const useRequestBankChange = () => usePurMutation((v: { supplierId: number; bankName: string; bankAccountNo: string; bankAccountName: string; reason: string }) =>
  http.post<SupplierBankChange>(`/pur/suppliers/${v.supplierId}/bank-changes`, v));
export const useReviewBankChange = () => usePurMutation((v: { id: number; action: 'approve' | 'reject'; reason?: string }) =>
  http.post<SupplierBankChange>(`/pur/supplier-bank-changes/${v.id}/${v.action}`, v.action === 'reject' ? { reason: v.reason } : {}));
export const useCreateSupplier = () => usePurMutation((v: Partial<Supplier>) => http.post<Supplier>('/pur/suppliers', v));
export const useSupplierStatus = () =>
  usePurMutation((v: { id: number; action: 'block' | 'unblock'; rowVersion: string; reason?: string }) =>
    http.post<Supplier>(`/pur/suppliers/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useCreateRequest = () =>
  usePurMutation((v: { projectId: number; title: string; purpose?: string; neededBy?: string; lines: ReturnType<typeof toItems> }) =>
    http.post<PurchaseRequest>('/pur/requests', v));
export const useRequestAction = () =>
  usePurMutation((v: { id: number; action: 'submit' | 'cancel' | 'close'; rowVersion: string; reason?: string }) =>
    http.post<PurchaseRequest>(`/pur/requests/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useCreateOrder = () =>
  usePurMutation((v: { requestId: number; supplierId: number; orderDate?: string; expectedDate?: string; vatAmount: number; terms?: string; paymentTermDays?: number; lines: ReturnType<typeof toItems> }) =>
    http.post<Order>('/pur/orders', v));
export const useOrderAction = () =>
  usePurMutation((v: { id: number; action: 'issue' | 'cancel' | 'close'; rowVersion: string; reason?: string; overBudgetReason?: string }) =>
    http.post<Order>(`/pur/orders/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason, overBudgetReason: v.overBudgetReason }));
/** Supplier's answer and invoices on an order (vendor portal, ADR-075); review = documents in order / rejected. No posting, no payment. */
export type OrderVendorResponse = { response: 'CONFIRMED' | 'DECLINED'; promisedDate: string | null; note: string | null; respondedBy: number; respondedAt: string };
export type SupplierInvoice = { id: number; orderId: number; invoiceNo: string; invoiceDate: string; amountBeforeTax: number; vatAmount: number; totalAmount: number;
  documentId: number; vendorNote: string | null; status: 'SUBMITTED' | 'ACCEPTED' | 'REJECTED'; submittedAt: string; reviewedAt: string | null;
  reviewReason: string | null; rowVersion: string };
export type OrderVendorActivity = { response: OrderVendorResponse | null; invoices: SupplierInvoice[]; canReview: boolean };
export function useOrderVendorActivity(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['pur', 'order-vendor', le, id], enabled: id > 0,
    queryFn: ({ signal }) => http.get<OrderVendorActivity>(`/pur/orders/${id}/vendor-activity`, undefined, signal) });
}
export const useReviewInvoice = () =>
  usePurMutation((v: { id: number; action: 'accept' | 'reject'; rowVersion: string; reason?: string }) =>
    http.post<SupplierInvoice>(`/pur/supplier-invoices/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
/** Opens the invoice file through a short-lived signed link (needs doc.document.view; the server audits it). */
export async function openInvoiceFile(documentId: number) {
  const link = await http.get<{ url: string }>(`/doc/documents/${documentId}/download-url`);
  window.open(link.url, '_blank', 'noopener');
}
/** Accept / reject only a SUBMITTED invoice and only with the review permission (the server checks both again). */
export const invoiceReviewActions = (i: Pick<SupplierInvoice, 'status'>, canReview: boolean): ('accept' | 'reject')[] =>
  canReview && i.status === 'SUBMITTED' ? ['accept', 'reject'] : [];
export const useReceive = () =>
  useIdempotentMutation((v: { id: number; receivedDate?: string; note?: string; lines: { orderLineId: number; quantity: number }[] }, idempotencyKey) =>
    http.post<Order>(`/pur/orders/${v.id}/receipts`, v, { idempotencyKey }), [['pur'], ['bud']]);

const num = (s: string) => Number(s.replace(/\s/g, '').replace(/\./g, '').replace(',', '.')) || 0;

/** Item rows as sent to the server (empty rows dropped); amounts are rounded to the đồng like the server. */
export function toItems(rows: ItemInput[]) {
  return rows.filter((r) => r.description.trim() && num(r.quantity) > 0)
    .map((r) => ({ description: r.description.trim(), unit: r.unit.trim() || '-', quantity: num(r.quantity), unitPrice: Math.round(num(r.unitPrice)),
      ...(r.costCode?.trim() ? { costCode: r.costCode.trim().toUpperCase() } : {}) }));
}
export const itemsTotal = (rows: ItemInput[]) => toItems(rows).reduce((s, x) => s + Math.round(x.quantity * x.unitPrice), 0);

export function requestActions(status: string, canCreate: boolean): ('submit' | 'cancel' | 'close')[] {
  if (!canCreate) return [];
  return ({ DRAFT: ['submit', 'cancel'], PENDING_APPROVAL: ['cancel'], APPROVED: ['close', 'cancel'] } as Record<string, ('submit' | 'cancel' | 'close')[]>)[status] ?? [];
}
/** Issue is offered to someone other than the preparer (the server checks it again). */
export function orderActions(o: Pick<Order, 'status' | 'createdBy' | 'lines'>, me: number | undefined, canCreate: boolean, canIssue: boolean): ('issue' | 'cancel' | 'close')[] {
  const a: ('issue' | 'cancel' | 'close')[] = [];
  const received = o.lines.some((l) => l.receivedQuantity > 0);
  if (o.status === 'DRAFT' && canIssue && o.createdBy !== me) a.push('issue');
  if (canCreate && (o.status === 'DRAFT' || (o.status === 'ISSUED' && !received))) a.push('cancel');
  if (canCreate && (o.status === 'ISSUED' || o.status === 'PARTIALLY_RECEIVED') && received) a.push('close');
  return a;
}
