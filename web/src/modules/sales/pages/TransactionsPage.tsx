import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, EmptyState, ErrorState, Loading, PageHeader, MobileCardList } from '../../../design-system';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useTransactions } from '../api';
import { SalStatus, inputCls } from './shared';

const STATUSES = ['HOLD', 'BOOKED', 'DEPOSITED', 'CONTRACT_DRAFTING', 'CONTRACT_SIGNED', 'EXPIRED', 'RELEASED', 'CANCELLED'] as const;
/** The filter opens on live deals: expired and cancelled holds are history and would otherwise crowd the top of the list. */
const ACTIVE = 'active';

export function TransactionsPage() {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState(ACTIVE);
  const [mine, setMine] = useState(false);
  const [page, setPage] = useState(1);
  const q = useTransactions({ search: search.trim() || undefined, status: status && status !== ACTIVE ? status : undefined, isActive: status === ACTIVE ? true : undefined, mine, page, pageSize: 50 });
  return (
    <>
      <PageHeader title={t('sal.transaction.list')} />
      <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
        <input type="search" aria-label={t('sal.transaction.search')} placeholder={t('sal.transaction.search')} className={`${inputCls} w-full sm:w-64`} value={search}
          onChange={(e) => { setSearch(e.target.value); setPage(1); }} />
        <select aria-label={t('sal.statusLabel')} className={inputCls} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          <option value={ACTIVE}>{t('sal.activeOnly')}</option>
          <option value="">{t('sal.all')}</option>
          {STATUSES.map((s) => <option key={s} value={s}>{t(`sal.status.${s}`)}</option>)}
        </select>
        <label className="flex items-center gap-2"><input type="checkbox" checked={mine} onChange={(e) => setMine(e.target.checked)} />{t('sal.mine')}</label>
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState>{t('sal.transaction.empty')}</EmptyState>
      ) : (
        <div className="lb-table-wrap">
          <MobileCardList items={q.data.items.map((x) => ({
            key: x.id, to: `/app/transactions/${x.id}`,
            title: x.customerName ?? `#${x.primaryCustomerId}`,
            subtitle: `${x.transactionNo} · ${x.propertyCode ?? `#${x.propertyId}`}`,
            trailing: <SalStatus status={x.status} t={t} />,
            detail: formatDateTime(x.statusChangedAt),
          }))} />
          <table className="hidden w-full text-sm md:table">
            <thead className="bg-surface-2 text-left text-ink-muted">
              <tr>
                {['transaction.no', 'property', 'customer', 'statusLabel', 'transaction.changedAt'].map((h) => <th key={h} className="px-3 py-2 font-medium">{t(`sal.${h}`)}</th>)}
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((x) => (
                <tr key={x.id} className={`border-t border-line ${x.isActive ? '' : 'text-ink-muted'}`}>
                  <td className="px-3 py-2 font-mono">
                    <Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${x.id}`}>{x.transactionNo}</Link>
                  </td>
                  <td className="px-3 py-2">{x.propertyCode ?? `#${x.propertyId}`}</td>
                  <td className="px-3 py-2">{x.customerName ?? `#${x.primaryCustomerId}`}</td>
                  <td className="px-3 py-2"><SalStatus status={x.status} t={t} /></td>
                  <td className="px-3 py-2 tabular-nums text-ink-muted">{formatDateTime(x.statusChangedAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="flex items-center justify-between border-t border-line px-3 py-2 text-xs text-ink-muted">
            <span>{t('sal.total', { value: formatNumber(q.data.total) })}</span>
            <span className="flex gap-2">
              <Button disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>‹</Button>
              <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage((p) => p + 1)}>›</Button>
            </span>
          </div>
        </div>
      )}
    </>
  );
}
