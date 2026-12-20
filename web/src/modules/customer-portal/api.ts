import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { PenaltyTermsView } from '../../domain-ui/PaymentMethodSummary';
import { http } from '../../platform/http/client';

/** Customer portal API (ADR-043): everything is the signed-in customer's own data; the server filters by the customer on the account. */
export type PortalDeal = {
  id: number; transactionNo: string; projectId: number; propertyId: number; propertyCode: string | null; status: string; isActive: boolean;
  partyRole: string; ownershipPct: number | null; statusChangedAt: string;
};
export type PortalInstallment = {
  id: number; transactionId: number; transactionNo: string | null; scheduleKind: string; seqNo: number; installmentName: string; component: string;
  dueDate: string | null; amountDue: number; amountPaid: number; amountWaived: number; outstanding: number; status: string;
  /** ADR-089: when the installment falls due, in the contract's words ("Khi nhận bàn giao căn hộ"), shown while there is no date. */
  dueTermText?: string | null;
};
/** ADR-089: the payment method and late-payment penalty terms of each signed contract, read-only. */
export type PortalPaymentTerms = { transactionId: number; transactionNo: string | null; paymentMethodName: string | null; penalty: PenaltyTermsView | null };
export type PortalReceipt = { id: number; receiptNo: string; transactionId: number | null; transactionNo: string | null; receiptChannel: string;
  receivedDate: string; amount: number };
export type PortalHandover = {
  id: number; transactionId: number; propertyId: number; propertyCode: string | null; attemptNo: number; status: string; appointmentAt: string | null;
  appointmentLocation: string | null; noticeSentAt: string | null; actualHandoverAt: string | null; openDefects: number;
};
export type PortalTicketActivity = { actionType: string; toStatus: string | null; content: string | null; byCustomer: boolean; createdAt: string };
export type PortalTicket = {
  id: number; ticketNo: string; category: string; subject: string; description: string; status: string; resolution: string | null; createdAt: string;
  resolvedAt: string | null; closedAt: string | null; activities: PortalTicketActivity[];
};
export const PORTAL_CATEGORIES = ['INQUIRY', 'PAYMENT', 'CONTRACT', 'DOCUMENT', 'HANDOVER', 'WARRANTY', 'COMPLAINT', 'MAINTENANCE', 'OTHER'] as const;

const get = <T,>(path: string) => ({ signal }: { signal: AbortSignal }) => http.get<T>(`/customer/me${path}`, undefined, signal);
export const useMyDeals = () => useQuery({ queryKey: ['portal', 'deals'], queryFn: get<PortalDeal[]>('/transactions') });
export const useMyInstallments = () => useQuery({ queryKey: ['portal', 'installments'], queryFn: get<PortalInstallment[]>('/installments') });
export const useMyPaymentTerms = () => useQuery({ queryKey: ['portal', 'payment-terms'], queryFn: get<PortalPaymentTerms[]>('/payment-terms') });
export const useMyReceipts = () => useQuery({ queryKey: ['portal', 'receipts'], queryFn: get<PortalReceipt[]>('/receipts') });
/** Issued late-payment penalty notices (ADR-082): information only; nothing is charged through the portal. */
export type PortalPenaltyNotice = { id: number; noticeNo: string; transactionId: number; transactionNo: string | null; periodTo: string;
  totalAmount: number; status: string; issuedAt: string | null };
export const useMyPenaltyNotices = () => useQuery({ queryKey: ['portal', 'penalties'], queryFn: get<PortalPenaltyNotice[]>('/penalty-notices') });
export const useMyHandovers = () => useQuery({ queryKey: ['portal', 'handovers'], queryFn: get<PortalHandover[]>('/handovers') });
export const useMyTickets = () => useQuery({ queryKey: ['portal', 'tickets'], queryFn: get<PortalTicket[]>('/tickets') });
export const useMyTicket = (id: number) => useQuery({ queryKey: ['portal', 'ticket', id], queryFn: get<PortalTicket>(`/tickets/${id}`) });

function usePortalMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['portal'] }) });
}
export type PortalTicketInput = { category: string; subject: string; description: string };
export const useOpenTicket = () => usePortalMutation((v: PortalTicketInput) => http.post<PortalTicket>('/customer/me/tickets', v));
export const useReply = () => usePortalMutation((v: { id: number; content: string }) =>
  http.post<PortalTicket>(`/customer/me/tickets/${v.id}/comments`, { content: v.content }));

/** Amounts still to pay per deal (current schedules), for the summary on the portal home. */
export function outstandingByDeal(items: PortalInstallment[]): Map<number, number> {
  const m = new Map<number, number>();
  for (const i of items) m.set(i.transactionId, (m.get(i.transactionId) ?? 0) + i.outstanding);
  return m;
}

/** The earliest installment still owing that has a date, with the days left until it falls due (negative: overdue). */
export function nextDue(items: PortalInstallment[], today: string): { item: PortalInstallment & { dueDate: string }; days: number } | null {
  const open = items.filter((i): i is PortalInstallment & { dueDate: string } => i.outstanding > 0 && !!i.dueDate)
    .sort((a, b) => a.dueDate.localeCompare(b.dueDate));
  const first = open[0];
  if (!first) return null;
  return { item: first, days: Math.round((Date.parse(first.dueDate.slice(0, 10)) - Date.parse(today)) / 86_400_000) };
}

/** The ticket can still take a message from the customer. */
export const canReply = (status: string) => status !== 'CLOSED' && status !== 'CANCELLED';
