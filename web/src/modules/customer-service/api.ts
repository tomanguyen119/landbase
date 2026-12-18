import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import type { AiDraftReply } from '../../domain-ui/AiDraft';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type TicketActivity = {
  id: number; actionType: string; fromStatus: string | null; toStatus: string | null; isInternal: boolean; content: string | null;
  assignedUserId: number | null; createdBy: number | null; createdAt: string;
};
export type Ticket = {
  id: number; ticketNo: string; legalEntityId: number; customerId: number; customerName: string | null; projectId: number | null; propertyId: number | null;
  propertyCode: string | null; category: string; subCategoryCode?: string | null; priority: string; channel: string; subject: string; description: string; assignedUserId: number | null;
  assignedAt: string | null; firstResponseDueAt: string | null; firstRespondedAt: string | null; resolutionDueAt: string | null; resolvedAt: string | null;
  resolvedBy: number | null; resolution: string | null; confirmationChannel: string | null; closedAt: string | null; customerRating: number | null;
  customerFeedback: string | null; reopenCount: number; status: string; statusReason: string | null; responseOverdue: boolean; resolutionOverdue: boolean;
  createdBy: number | null; createdAt: string; rowVersion: string; activities: TicketActivity[];
};
export type CustomerOption = { id: number; customerCode: string; fullName: string; phoneMasked: string | null };

export const TICKET_STATUSES = ['NEW', 'ASSIGNED', 'IN_PROGRESS', 'WAITING_CUSTOMER', 'RESOLVED', 'CLOSED', 'CANCELLED'] as const;
/** Fixed categories (COMPLAINT drives the property's open-complaint count); tenants add sub-categories in catalogue CS_TICKET_CATEGORY (ADR-082). */
export const CATEGORIES = ['INQUIRY', 'PAYMENT', 'CONTRACT', 'DOCUMENT', 'HANDOVER', 'WARRANTY', 'COMPLAINT', 'MAINTENANCE', 'OTHER'] as const;
export const PRIORITIES = ['LOW', 'NORMAL', 'HIGH', 'URGENT'] as const;
export const CHANNELS = ['HOTLINE', 'EMAIL', 'ZALO', 'WALK_IN', 'PORTAL', 'STAFF', 'OTHER'] as const;
export type StepAction = 'start' | 'wait-customer' | 'resolve' | 'reopen' | 'cancel';

const useLe = () => useLegalEntityStore((s) => s.current);

export function useTickets(params: { status?: string; category?: string; overdue?: boolean; q?: string; assignedUserId?: number; page?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['cs', 'tickets', le, params], queryFn: ({ signal }) => http.get<Paged<Ticket>>('/cs/tickets', params, signal) });
}
export function useTicket(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['cs', 'ticket', le, id], queryFn: ({ signal }) => http.get<Ticket>(`/cs/tickets/${id}`, undefined, signal) });
}
export function useCustomerSearch(search: string) {
  const le = useLe();
  return useQuery({ queryKey: ['cs', 'customers', le, search], enabled: search.trim().length >= 2,
    queryFn: ({ signal }) => http.get<Paged<CustomerOption>>('/crm/customers', { search, pageSize: 20 }, signal).then((r) => r.items) });
}

function useCsMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => { for (const k of ['cs', 'prop']) void qc.invalidateQueries({ queryKey: [k] }); } });
}
export type TicketInput = { customerId: number; propertyId?: number; category: string; subCategory?: string; priority: string; channel: string; subject: string; description: string;
  assignedUserId?: number };
export const useCreateTicket = () => useCsMutation((v: TicketInput) => http.post<Ticket>('/cs/tickets', v));
export const useAssignTicket = () =>
  useCsMutation((v: { id: number; assignedUserId: number; rowVersion: string }) => http.post<Ticket>(`/cs/tickets/${v.id}/assign`, v));
export const useTicketStep = () =>
  useCsMutation((v: { id: number; action: StepAction; rowVersion: string; content?: string }) =>
    http.post<Ticket>(`/cs/tickets/${v.id}/${v.action}`, { rowVersion: v.rowVersion, content: v.content }));
export const useCloseTicket = () =>
  useCsMutation((v: { id: number; rowVersion: string; confirmationChannel: string; customerRating?: number; customerFeedback?: string }) =>
    http.post<Ticket>(`/cs/tickets/${v.id}/close`, v));
export const useComment = () =>
  useCsMutation((v: { id: number; content: string; isInternal: boolean }) => http.post<Ticket>(`/cs/tickets/${v.id}/comments`, v));
/** "Soạn trả lời" (ADR-072): AI drafts a reply; nothing on the ticket changes, nothing is sent (no cache invalidation needed). */
export const useAiDraftReply = () =>
  useMutation({ mutationFn: (id: number) => http.post<AiDraftReply & { ticketId: number; ticketNo: string }>(`/cs/tickets/${id}/ai-draft-reply`) });

/** Steps a ticket offers on screen (assign and close have their own forms). Text is required for wait-customer, resolve, reopen, cancel. */
export function ticketSteps(status: string): StepAction[] {
  return ({
    NEW: ['cancel'], ASSIGNED: ['start', 'cancel'], IN_PROGRESS: ['wait-customer', 'resolve'], WAITING_CUSTOMER: ['start', 'resolve'], RESOLVED: ['reopen'],
  } as Record<string, StepAction[]>)[status] ?? [];
}
export const stepNeedsText = (a: StepAction) => a !== 'start';
export const isOpen = (status: string) => !['CLOSED', 'CANCELLED'].includes(status);
