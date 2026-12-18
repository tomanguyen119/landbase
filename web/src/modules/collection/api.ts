import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { useIdempotentMutation } from '../../platform/http/idempotency';
import type { AiDraftReply } from '../../domain-ui/AiDraft';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type Installment = {
  id: number; seqNo: number; installmentName: string; component: string; triggerType: string; sourceDepositId: number | null; dueDate: string | null;
  graceDays: number; amountDue: number; amountPaid: number; amountWaived: number; outstanding: number; status: string; paidAt: string | null;
};
export type Schedule = {
  id: number; scheduleNo: string; transactionId: number; projectId: number; scheduleKind: string; versionNo: number; isCurrent: boolean;
  totalAmount: number; totalPaid: number; status: string; closeReason: string | null; createdAt: string; installments: Installment[];
};
export type ReceiptAllocation = {
  id: number; installmentId: number; installmentName: string; seqNo: number; component: string; amount: number; allocatedAt: string; method: string;
  reversalOfId: number | null; reversed: boolean; note: string | null; createdBy: number | null;
};
export type DepositCollection = { depositId: number; depositStatus: string; paidAmount: number; amount: number; transactionStatus: string; note: string | null };
export type Receipt = {
  id: number; receiptNo: string; legalEntityId: number; transactionId: number | null; transactionNo: string | null; projectId: number | null;
  payerCustomerId: number | null; payerName: string | null; receiptChannel: string; receivedDate: string; amount: number; allocatedAmount: number;
  unallocated: number; currencyCode: string; bankReference: string | null; description: string | null; status: string; createdBy: number | null;
  createdAt: string; confirmedBy: number | null; confirmedAt: string | null; cancelReason: string | null; allocations: ReceiptAllocation[];
  deposits: DepositCollection[]; allocationNote?: string | null;
};
export type InstallmentAging = {
  id: number; transactionId: number; transactionNo: string | null; projectId: number; scheduleNo: string; scheduleKind: string; seqNo: number;
  installmentName: string; component: string; dueDate: string | null; graceDays: number; amountDue: number; amountPaid: number; outstanding: number;
  status: string; daysPastDue: number;
};
export type InstallmentAgingPage = Paged<InstallmentAging> & { totals: { count: number; outstanding: number; overdueOutstanding: number } };
export type AllocationLine = { installmentId: number; amount: number };
export type ReceiptInput = {
  transactionId: number; receiptChannel: string; receivedDate: string; amount: number; bankReference?: string; description?: string; payerCustomerId?: number;
};

/** Channels recorded by hand in slice 1 (virtual accounts, loan disbursement and offsets come with bank integration). */
export const RECEIPT_CHANNELS = ['BANK_TRANSFER', 'CASH', 'POS'] as const;
export const RECEIPT_STATUSES = ['PENDING_CONFIRMATION', 'CONFIRMED', 'CANCELLED'] as const;
export const OPEN_INSTALLMENT_STATUSES = ['NOT_DUE', 'DUE', 'PARTIALLY_PAID', 'OVERDUE'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);

export function useReceipts(params: { transactionId?: number; status?: string; unallocatedOnly?: boolean; page?: number; pageSize?: number }, enabled = true) {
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

export function useInstallments(params: { projectId?: number; status?: string; overdueOnly?: boolean; dueTo?: string; page?: number; pageSize?: number }) {
  const le = useLe();
  return useQuery({
    queryKey: ['col', 'installments', le, params],
    queryFn: ({ signal }) => http.get<InstallmentAgingPage>('/col/installments', params, signal),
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
export const useCreateReceipt = () =>
  useIdempotentMutation((v: ReceiptInput, idempotencyKey) => http.post<Receipt>('/pay/receipts', v, { idempotencyKey }), [['col'], ['sal']]);
export const useReceiptAction = () =>
  useColMutation((v: { id: number; action: 'confirm' | 'cancel'; reason?: string }) =>
    http.post<Receipt>(`/pay/receipts/${v.id}/${v.action}`, v.action === 'cancel' ? { reason: v.reason } : {}));
export const useAllocate = () =>
  useIdempotentMutation((v: { id: number; lines: AllocationLine[]; note?: string }, idempotencyKey) =>
    http.post<Receipt>(`/pay/receipts/${v.id}/allocations`, { lines: v.lines, note: v.note }, { idempotencyKey }), [['col'], ['sal']]);
export const useReverseAllocation = () =>
  useIdempotentMutation((v: { allocationId: number; reason: string }, idempotencyKey) =>
    http.post<Receipt>(`/pay/allocations/${v.allocationId}/reverse`, { reason: v.reason }, { idempotencyKey }), [['col'], ['sal']]);

/** Payment-due reminders by SMS / Zalo (ADR-065): open installments due within N days not reminded yet. */
export type ReminderCandidate = {
  installmentId: number; transactionId: number; transactionNo: string | null; customerName: string | null; installmentName: string; dueDate: string;
  amountOutstanding: number; status: string; reminderSentAt: string | null;
};
export type SendReminders = { daysAhead: number; channel: 'SMS' | 'ZALO'; smsText?: string; templateId?: string };
export type SendRemindersResult = { sent: number; failed: number; skipped: { installmentId: number; reason: string }[] };
export const useReminderCandidates = (daysAhead: number) => {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['col', 'reminders', le, daysAhead],
    queryFn: ({ signal }) => http.get<ReminderCandidate[]>('/col/reminders', { daysAhead }, signal) });
};
export const useSendReminders = () => {
  const qc = useQueryClient();
  return useMutation({ mutationFn: (v: SendReminders) => http.post<SendRemindersResult>('/col/reminders/send', v),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['col', 'reminders'] }) });
};

/** "Soạn tin nhắc nợ" (ADR-072): AI drafts a reminder text for one installment to copy into the reminder / SMS flow; nothing is sent or changed. */
export type ReminderDraft = AiDraftReply & {
  installmentId: number; contractNo: string | null; transactionNo: string | null; installmentName: string; dueDate: string; amountOutstanding: number;
};
export const useAiDraftReminder = () =>
  useMutation({ mutationFn: (installmentId: number) => http.post<ReminderDraft>(`/col/installments/${installmentId}/ai-draft-reminder`) });
