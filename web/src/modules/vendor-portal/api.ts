import { useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** Vendor portal API (ADR-046): the purchase orders issued to the signed-in supplier; the server filters by the supplier, drafts are never returned. */
export type VendorOrder = { id: number; orderNo: string; projectId: number; orderDate: string; expectedDate: string | null; subTotal: number; vatAmount: number;
  totalAmount: number; terms: string | null; status: string; issuedAt: string | null };
export type VendorOrderLine = { seq: number; description: string; unit: string; quantity: number; unitPrice: number; receivedQuantity: number };
export type VendorReceipt = { receiptNo: string; receivedDate: string };
export type VendorOrderDetail = { order: VendorOrder; lines: VendorOrderLine[]; receipts: VendorReceipt[] };

export const useVendorOrders = () => useQuery({ queryKey: ['vendor-portal', 'orders'],
  queryFn: ({ signal }) => http.get<VendorOrder[]>('/vendor/me/orders', undefined, signal) });
export const useVendorOrder = (id: number) => useQuery({ queryKey: ['vendor-portal', 'orders', id], enabled: id > 0,
  queryFn: ({ signal }) => http.get<VendorOrderDetail>(`/vendor/me/orders/${id}`, undefined, signal) });

/** Quantity still to deliver on a line (never negative). */
export const remaining = (l: VendorOrderLine): number => Math.max(0, l.quantity - l.receivedQuantity);
