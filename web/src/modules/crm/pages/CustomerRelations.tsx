import { FileSignature, Handshake, Headset, Lock } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Badge, Card, EmptyState, ErrorState, Skeleton } from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { RELATION_PAGE, useCustomerContracts, useCustomerTickets, useCustomerTransactions } from '../api';

type Row = { key: string | number; to: string; code: string; title?: ReactNode; meta?: ReactNode; status: ReactNode };

/** One relation group: a card with the count the API reports, rows linking to the record, honest states (no permission / none / error). */
function Group({ icon, title, allowed, total, loading, error, onRetry, rows, more }: {
  icon: ReactNode; title: string; allowed: boolean; total?: number; loading: boolean; error: unknown; onRetry?: () => void; rows: Row[]; more?: ReactNode;
}) {
  const { t } = useTranslation();
  return (
    <Card title={<span className="inline-flex items-center gap-2"><span aria-hidden className="text-ink-subtle [&>svg]:h-4 [&>svg]:w-4">{icon}</span>{title}</span>}
      actions={allowed && total !== undefined ? <Badge>{formatNumber(total)}</Badge> : undefined} padding="sm">
      {!allowed ? (
        <EmptyState size="sm" icon={<Lock />}>{t('crm.relations.noPermission')}</EmptyState>
      ) : error ? (
        <ErrorState error={error} onRetry={onRetry} />
      ) : loading ? (
        <Skeleton lines={3} />
      ) : rows.length === 0 ? (
        <EmptyState size="sm">{t('crm.relations.none')}</EmptyState>
      ) : (
        <ul className="flex flex-col divide-y divide-line">
          {rows.map((r) => (
            <li key={r.key} className="flex flex-wrap items-center justify-between gap-2 py-2">
              <span className="min-w-0">
                <Link to={r.to} className="num font-medium text-primary underline-offset-2 hover:underline">{r.code}</Link>
                {r.title && <span className="ml-2 text-sm text-ink">{r.title}</span>}
                {r.meta && <span className="block text-caption text-ink-muted">{r.meta}</span>}
              </span>
              {r.status}
            </li>
          ))}
        </ul>
      )}
      {allowed && more}
    </Card>
  );
}

/**
 * "Quan hệ" of a customer (wave 2): transactions, contracts and customer-service tickets exactly as the existing list APIs return them for this
 * customer. Nothing is inferred; a group the user may not see says so instead of showing a count.
 */
export function CustomerRelations({ customerId }: { customerId: number }) {
  const { t } = useTranslation();
  const canTx = useCan('sal.transaction.view');
  const canCtr = useCan('ctr.contract.view');
  const canTicket = useCan('cs.ticket.view');
  const tx = useCustomerTransactions(customerId, canTx);
  const txIds = (tx.data?.items ?? []).map((x) => x.id);
  const contracts = useCustomerContracts(txIds, canCtr && canTx && txIds.length > 0);
  const tickets = useCustomerTickets(customerId, canTicket);
  const firstOnly = (total: number | undefined) =>
    total !== undefined && total > RELATION_PAGE ? <p className="mt-2 text-caption text-ink-muted">{t('crm.relations.firstOnly', { count: RELATION_PAGE })}</p> : null;
  const status = (ns: string, code: string) => <Badge size="sm">{t(`${ns}.status.${code}`, { defaultValue: code })}</Badge>;
  return (
    <section aria-label={t('crm.relations.title')} className="flex flex-col gap-3">
      <p className="text-caption text-ink-muted">{t('crm.relations.hint')}</p>
      <div className="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <Group icon={<Handshake />} title={t('crm.relations.transactions')} allowed={canTx} total={tx.data?.total} loading={tx.isPending} error={tx.error}
          onRetry={() => void tx.refetch()} more={firstOnly(tx.data?.total)}
          rows={(tx.data?.items ?? []).map((x) => ({ key: x.id, to: `/app/transactions/${x.id}`, code: x.transactionNo, title: x.propertyCode ?? undefined,
            meta: formatDate(x.createdAt), status: status('sal', x.status) }))} />
        <Group icon={<FileSignature />} title={t('crm.relations.contracts')} allowed={canCtr && canTx} total={tx.isPending || contracts.isPending ? undefined : contracts.items.length}
          loading={tx.isPending || contracts.isPending} error={tx.error ?? contracts.error} onRetry={contracts.refetch}
          more={canCtr && !canTx ? null : firstOnly(tx.data?.total)}
          rows={contracts.items.map((c) => ({ key: c.id, to: `/app/contracts/${c.id}`, code: c.contractNo, title: c.transactionNo ?? undefined,
            meta: <span className="num">{formatVnd(c.contractValueIncVat)}{c.signedDate ? ` · ${formatDate(c.signedDate)}` : ''}</span>,
            status: status('ctr', c.status) }))} />
        <Group icon={<Headset />} title={t('crm.relations.tickets')} allowed={canTicket} total={tickets.data?.total} loading={tickets.isPending} error={tickets.error}
          onRetry={() => void tickets.refetch()} more={firstOnly(tickets.data?.total)}
          rows={(tickets.data?.items ?? []).map((x) => ({ key: x.id, to: `/app/tickets/${x.id}`, code: x.ticketNo, title: x.subject,
            meta: formatDate(x.createdAt),
            status: (
              <span className="flex flex-wrap items-center gap-1">
                {(x.responseOverdue || x.resolutionOverdue) && <Badge size="sm" tone="danger">{t('crm.relations.overdue')}</Badge>}
                {status('cs', x.status)}
              </span>
            ) }))} />
      </div>
      {canCtr && !canTx && <p className="text-caption text-ink-muted">{t('crm.relations.contractsNeedTx')}</p>}
    </section>
  );
}
