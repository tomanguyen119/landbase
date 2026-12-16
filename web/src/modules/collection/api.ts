import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type Installment = {
  id: number; seqNo: number; installmentName: string; component: string; triggerType: string; sourceDepositId: number | null; dueDate: string | null;
  graceDays: number; amountDue: number; amountPaid: number; amountWaived: number; outstanding: number; status: string; paidAt: string | null;
};
export type Schedule = {
  id: number; scheduleNo: string; transactionId: number; projectId: number; scheduleKind: string; versionNo: number; isCurrent: boolean;
  totalAmount: number; totalPaid: number; status: string; closeReason: string | null; createdAt: string; installments: Installment[];
};
export type ReceiptAllocation = { id: number; installmentId: number; installmentName: string; amount: number; allocatedAt: string };
export type DepositCollection = { depositId: number; depositStatus: string; paidAmount: number; amount: number; transactionStatus: string; note: string | null };
export type Receipt = {
  id: number; receiptNo: string; legalEntityId: number; transactionId: number | null; transactionNo: string | null; projectId: number | null;
  payerCustomerId: number | null; payerName: string | null; receiptChannel: string; receivedDate: string; amount: number; allocatedAmount: number;
  unallocated: number; currencyCode: string; bankReference: string | null; description: string | null; status: string; createdBy: number | null;
  createdAt: string; confirmedBy: number | null; confirmedAt: string | null; cancelReason: string | null; allocations: ReceiptAllocation[];
  deposits: DepositCollection[];
};
export type ReceiptInput = {
  transactionId: number; receiptChannel: string; receivedDate: string; amount: number; bankReference?: string; description?: string; payerCustomerId?: number;
};

/** Channels recorded by hand in slice 1 (virtual accounts, loan disbursement and offsets come with bank integration). */
export const RECEIPT_CHANNELS = ['BANK_TRANSFER', 'CASH', 'POS'] as const;
export const RECEIPT_STATUSES = ['PENDING_CONFIRMATION', 'CONFIRMED', 'CANCELLED'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);

export function useReceipts(params: { transactionId?: number; status?: string; page?: number; pageSize?: number }, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['col', 'receipts', le, params], queryFn: ({ signal }) => http.get<Paged<Receipt>>('/pay/receipts', params, signal), enabled });
}
export function useSchedules(transactionId: number, enabled = true) {
  const le = useLe();
  return useQuery({
    queryKey: ['col', 'schedules', le, transactionId],
    queryFn: ({ signal }) => http.get<Schedule[]>('/col/schedules', { transactionId }, signal),
    enabled,
  });
}

/** A confirmed receipt changes the deposit and maybe the transaction: refresh collections and sales. */
function useColMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: fn,
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['col'] }); void qc.invalidateQueries({ queryKey: ['sal'] }); },
  });
}
export const useCreateReceipt = () => useColMutation((v: ReceiptInput) => http.post<Receipt>('/pay/receipts', v));
export const useReceiptAction = () =>
  useColMutation((v: { id: number; action: 'confirm' | 'cancel'; reason?: string }) =>
    http.post<Receipt>(`/pay/receipts/${v.id}/${v.action}`, v.action === 'cancel' ? { reason: v.reason } : {}));
