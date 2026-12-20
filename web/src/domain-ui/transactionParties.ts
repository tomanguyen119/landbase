import { useQuery } from '@tanstack/react-query';
import { http } from '../platform/http/client';
import { useLegalEntityStore } from '../platform/legal-entity/legalEntityStore';
import { useCan } from '../platform/permissions/useCan';

/**
 * Who bought what, keyed by sales transaction id: the sales transaction list carries the buyer and the unit code that contract and installment rows
 * lack. Read through the API (modules never import each other) and only for users who may see sales transactions; anyone else, or a transaction
 * beyond the first 200, simply shows no name.
 */
export type TransactionParty = { customerName: string | null; propertyCode: string | null };
export function useTransactionParties() {
  const le = useLegalEntityStore((s) => s.current);
  const enabled = useCan('sal.transaction.view');
  return useQuery({
    queryKey: ['sal', 'parties', le], enabled, retry: false, staleTime: 60_000,
    queryFn: ({ signal }) => http.get<{ items: { id: number; customerName: string | null; propertyCode: string | null }[] }>('/sal/transactions', { pageSize: 200 }, signal),
    select: (p) => Object.fromEntries(p.items.map((x) => [x.id, { customerName: x.customerName, propertyCode: x.propertyCode }])) as Record<number, TransactionParty>,
  });
}
