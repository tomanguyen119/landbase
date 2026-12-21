import { useQueries, useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import type { GeneratedDocument } from '../../domain-ui/documentGeneration';
import type { Activity, Paged } from './api';

/**
 * Customer 360 reads (customer detail page). Web modules do not import each other, so the deals, contracts and payment schedules of one
 * customer are read here through the owning modules' public endpoints, each filtered by the customer (deals) or by the customer's deals.
 */
export type CustomerDeal = {
  id: number; transactionNo: string; projectId: number; propertyId: number; propertyCode: string | null; primaryCustomerId: number;
  status: string; isActive: boolean; statusChangedAt: string; createdAt: string;
};
export type CustomerContract = {
  id: number; contractNo: string; transactionId: number; transactionNo: string | null; propertyId: number; contractValueIncVat: number;
  status: string; signedDate: string | null; expectedSignDate: string; signedDocumentId: number | null;
};
export type CustomerSchedule = { id: number; transactionId: number; isCurrent: boolean; totalAmount: number; totalPaid: number; status: string;
  installments: { id: number; outstanding: number; dueDate: string | null; status: string }[] };

const useLe = () => useLegalEntityStore((s) => s.current);

/** Deals where the customer is a party (buyer or co-owner): GET /sal/transactions?customerId. */
export function useCustomerDeals(customerId: number, enabled: boolean) {
  const le = useLe();
  return useQuery({ queryKey: ['sal', 'transactions', le, { customerId, pageSize: 100 }], enabled,
    queryFn: ({ signal }) => http.get<Paged<CustomerDeal>>('/sal/transactions', { customerId, pageSize: 100 }, signal) });
}

/** Contracts of each deal (GET /ctr/contracts?transactionId), flattened. */
export function useDealContracts(dealIds: number[], enabled: boolean) {
  const le = useLe();
  return useQueries({
    queries: dealIds.map((transactionId) => ({ queryKey: ['ctr', 'contracts', le, { transactionId }], enabled,
      queryFn: ({ signal }: { signal: AbortSignal }) => http.get<Paged<CustomerContract>>('/ctr/contracts', { transactionId }, signal) })),
    combine: (rs) => ({ data: rs.every((r) => r.data) ? rs.flatMap((r) => r.data!.items) : undefined, isPending: rs.some((r) => r.isPending && enabled),
      error: rs.find((r) => r.error)?.error ?? null }),
  });
}

/** Current payment schedule of each deal (GET /col/schedules?transactionId). */
export function useDealSchedules(dealIds: number[], enabled: boolean) {
  const le = useLe();
  return useQueries({
    queries: dealIds.map((transactionId) => ({ queryKey: ['col', 'schedules', le, transactionId], enabled,
      queryFn: ({ signal }: { signal: AbortSignal }) => http.get<CustomerSchedule[]>('/col/schedules', { transactionId }, signal) })),
    combine: (rs) => ({ data: rs.every((r) => r.data) ? rs.flatMap((r) => r.data!.filter((s) => s.isCurrent)) : undefined,
      error: rs.find((r) => r.error)?.error ?? null }),
  });
}

/** Activities logged on the customer (GET /crm/activities?customerId). */
export function useCustomerActivities(customerId: number, enabled: boolean) {
  return useQuery({ queryKey: ['crm', 'activities', { customerId }], enabled,
    queryFn: ({ signal }) => http.get<Activity[]>('/crm/activities', { customerId }, signal) });
}

/** Contract money for the key-figure strip: value of contracts not cancelled, and paid / outstanding on the deals' current schedules. */
export function customerTotals(contracts: CustomerContract[] | undefined, schedules: CustomerSchedule[] | undefined) {
  const live = (contracts ?? []).filter((c) => !['CANCELLED', 'REJECTED', 'TERMINATED', 'LIQUIDATED'].includes(c.status));
  return {
    contractCount: live.length,
    signedCount: live.filter((c) => c.status === 'SIGNED').length,
    contractValue: live.reduce((a, c) => a + c.contractValueIncVat, 0),
    paid: schedules ? schedules.reduce((a, s) => a + s.totalPaid, 0) : null,
    outstanding: schedules ? schedules.reduce((a, s) => a + s.installments.reduce((b, i) => b + i.outstanding, 0), 0) : null,
    scheduled: schedules ? schedules.reduce((a, s) => a + s.totalAmount, 0) : null,
  };
}

/** Documents generated from the customer's contracts (SALE_CONTRACT) and deals (DEPOSIT_AGREEMENT): GET /ctr/documents per record, newest first. */
export function useCustomerGeneratedDocuments(contractIds: number[], dealIds: number[], enabled: boolean) {
  const le = useLe();
  const recs = [...contractIds.map((id) => ['SALE_CONTRACT', id] as const), ...dealIds.map((id) => ['DEPOSIT_AGREEMENT', id] as const)];
  return useQueries({
    queries: recs.map(([documentType, recordId]) => ({ queryKey: ['ctr', 'generated-documents', le, documentType, recordId], enabled,
      queryFn: ({ signal }: { signal: AbortSignal }) => http.get<GeneratedDocument[]>('/ctr/documents', { documentType, recordId }, signal) })),
    combine: (rs) => ({
      data: rs.every((r) => r.data) ? rs.flatMap((r) => r.data!).sort((a, b) => b.createdAt.localeCompare(a.createdAt)) : undefined,
      error: rs.find((r) => r.error)?.error ?? null,
    }),
  });
}
