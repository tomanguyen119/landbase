import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** Vendor portal API (ADR-046): the purchase orders issued to the signed-in supplier; the server filters by the supplier, drafts are never returned. */
export type VendorOrder = { id: number; orderNo: string; projectId: number; orderDate: string; expectedDate: string | null; subTotal: number; vatAmount: number;
  totalAmount: number; terms: string | null; status: string; issuedAt: string | null; vendorResponse?: VendorResponseCode | null };
export type VendorOrderLine = { seq: number; description: string; unit: string; quantity: number; unitPrice: number; receivedQuantity: number };
export type VendorReceipt = { receiptNo: string; receivedDate: string };
export type VendorResponseCode = 'CONFIRMED' | 'DECLINED';
/** The supplier's answer to an order (ADR-075): given once, not editable afterwards. */
export type VendorResponse = { response: VendorResponseCode; promisedDate: string | null; note: string | null; respondedAt: string };
export type VendorInvoice = { id: number; orderId: number; orderNo: string; invoiceNo: string; invoiceDate: string; amountBeforeTax: number; vatAmount: number;
  totalAmount: number; vendorNote: string | null; status: 'SUBMITTED' | 'ACCEPTED' | 'REJECTED'; submittedAt: string; reviewedAt: string | null; reviewReason: string | null };
export type VendorOrderDetail = { order: VendorOrder; lines: VendorOrderLine[]; receipts: VendorReceipt[]; response?: VendorResponse | null;
  invoices?: VendorInvoice[] | null; canRespond?: boolean; canInvoice?: boolean };

export const useVendorOrders = () => useQuery({ queryKey: ['vendor-portal', 'orders'],
  queryFn: ({ signal }) => http.get<VendorOrder[]>('/vendor/me/orders', undefined, signal) });
export const useVendorOrder = (id: number) => useQuery({ queryKey: ['vendor-portal', 'orders', id], enabled: id > 0,
  queryFn: ({ signal }) => http.get<VendorOrderDetail>(`/vendor/me/orders/${id}`, undefined, signal) });

export const useVendorInvoices = () => useQuery({ queryKey: ['vendor-portal', 'invoices'],
  queryFn: ({ signal }) => http.get<VendorInvoice[]>('/vendor/me/invoices', undefined, signal) });

function useVendorMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['vendor-portal'] }) });
}
export const useConfirmOrder = () => useVendorMutation((v: { id: number; promisedDate?: string; note?: string }) =>
  http.post<VendorOrderDetail>(`/vendor/me/orders/${v.id}/confirm`, { promisedDate: v.promisedDate || undefined, note: v.note || undefined }));
export const useDeclineOrder = () => useVendorMutation((v: { id: number; reason: string }) =>
  http.post<VendorOrderDetail>(`/vendor/me/orders/${v.id}/decline`, { reason: v.reason }));

export type InvoiceForm = { orderId: number; invoiceNo: string; invoiceDate: string; amountBeforeTax: string; vatAmount: string; note: string };
/** Whole đồng typed with or without thousand separators ("1.500.000", "1 500 000"); NaN when not a whole number (e.g. "10,5"). */
export const parseDong = (s: string): number => {
  const t = s.replace(/[\s.]/g, '');
  return /^\d+$/.test(t) ? Number(t) : NaN;
};
/** Total as declared = before tax + VAT (the server checks the same). */
export const invoiceTotal = (f: Pick<InvoiceForm, 'amountBeforeTax' | 'vatAmount'>): number => parseDong(f.amountBeforeTax) + parseDong(f.vatAmount);
export const INVOICE_FILE_ACCEPT = '.pdf,.xml,application/pdf,application/xml,text/xml';
export const useSubmitInvoice = () => useVendorMutation((v: { form: InvoiceForm; file: File }) => {
  const data = new FormData();
  data.set('orderId', String(v.form.orderId));
  data.set('invoiceNo', v.form.invoiceNo.trim());
  data.set('invoiceDate', v.form.invoiceDate);
  data.set('amountBeforeTax', String(parseDong(v.form.amountBeforeTax)));
  data.set('vatAmount', String(parseDong(v.form.vatAmount)));
  data.set('totalAmount', String(invoiceTotal(v.form)));
  if (v.form.note.trim()) data.set('note', v.form.note.trim());
  data.set('file', v.file);
  return http.upload<VendorInvoice>('/vendor/me/invoices', data);
});

/** Quantity still to deliver on a line (never negative). */
export const remaining = (l: VendorOrderLine): number => Math.max(0, l.quantity - l.receivedQuantity);
