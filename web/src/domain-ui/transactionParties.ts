import { useQuery } from '@tanstack/react-query';
import { http } from '../platform/http/client';
import { useLegalEntityStore } from '../platform/legal-entity/legalEntityStore';
import { useCan } from '../platform/permissions/useCan';

/**
 * Sales transactions as other screens need them for context (who bought what, how many deals a customer has). Read through the API – modules
 * never import each other – only for users who may see sales transactions, first 200 of the legal entity; anyone else simply sees no extra column.
 */
type TxRow = { id: number; customerName: string | null; propertyCode: string | null; primaryCustomerId: number; status: string; isActive: boolean };
type Paged<T> = { items: T[] };

function useSalesTransactionsRaw<T>(select: (rows: TxRow[]) => T) {
  const le = useLegalEntityStore((s) => s.current);
  const enabled = useCan('sal.transaction.view');
  return useQuery({
    queryKey: ['sal', 'parties', le], enabled, retry: false, staleTime: 60_000,
    queryFn: ({ signal }) => http.get<Paged<TxRow>>('/sal/transactions', { pageSize: 200 }, signal),
    select: (p) => select(p.items),
  });
}

export type TransactionParty = { customerName: string | null; propertyCode: string | null };
/** Buyer and unit code keyed by sales transaction id (contract and installment lists lack them). */
export function useTransactionParties() {
  return useSalesTransactionsRaw((rows) =>
    Object.fromEntries(rows.map((x) => [x.id, { customerName: x.customerName, propertyCode: x.propertyCode }])) as Record<number, TransactionParty>);
}

export type CustomerDeals = { open: number; signedValue: number; signedCount: number };
/**
 * Per customer: live deals (active transactions) and the value of signed contracts (gồm VAT). The value needs contract access too; without it
 * only the deal count is known.
 */
export function useCustomerDeals() {
  const le = useLegalEntityStore((s) => s.current);
  const tx = useSalesTransactionsRaw((rows) => rows);
  const canContracts = useCan('ctr.contract.view');
  const contracts = useQuery({
    queryKey: ['ctr', 'contracts-signed', le], enabled: canContracts, retry: false, staleTime: 60_000,
    queryFn: ({ signal }) => http.get<Paged<{ transactionId: number; status: string; contractValueIncVat: number }>>('/ctr/contracts',
      { status: 'SIGNED', pageSize: 200 }, signal),
  });
  if (!tx.data) return undefined;
  const byTx = new Map(tx.data.map((t) => [t.id, t.primaryCustomerId]));
  const out = new Map<number, CustomerDeals>();
  const get = (id: number) => out.get(id) ?? (out.set(id, { open: 0, signedValue: 0, signedCount: 0 }), out.get(id)!);
  for (const t of tx.data) if (t.isActive) get(t.primaryCustomerId).open += 1;
  for (const c of contracts.data?.items ?? []) {
    if (c.status !== 'SIGNED') continue;
    const cust = byTx.get(c.transactionId);
    if (cust === undefined) continue;
    const d = get(cust); d.signedValue += c.contractValueIncVat; d.signedCount += 1;
  }
  return out;
}
