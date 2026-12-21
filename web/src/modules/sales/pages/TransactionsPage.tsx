import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Checkbox, DataTable, FilterBar, PageHeader, Pagination, Select, type DataColumn } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type TransactionListItem, useTransactions } from '../api';
import { SalStatus } from './shared';

const STATUSES = ['HOLD', 'BOOKED', 'RELEASED', 'EXPIRED'] as const;
const PAGE_SIZE = 50;

export function TransactionsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canFunnel = useCan('sal.report.view');
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const [mine, setMine] = useState(false);
  const [page, setPage] = useState(1);
  const q = useTransactions({ search: search.trim() || undefined, status: status || undefined, mine, page, pageSize: PAGE_SIZE });
  const columns: DataColumn<TransactionListItem>[] = [
    { key: 'no', header: t('sal.transaction.no'), cell: (x) => (
      <Link className="num font-medium text-primary underline-offset-2 hover:underline" to={`/app/transactions/${x.id}`}>{x.transactionNo}</Link>
    ) },
    { key: 'property', header: t('sal.property'), cell: (x) => x.propertyCode ?? `#${x.propertyId}` },
    { key: 'customer', header: t('sal.customer'), cell: (x) => x.customerName ?? `#${x.primaryCustomerId}` },
    { key: 'status', header: t('sal.statusLabel'), cell: (x) => <SalStatus status={x.status} t={t} /> },
    { key: 'changedAt', header: t('sal.transaction.changedAt'), numeric: true, cell: (x) => formatDateTime(x.statusChangedAt) },
  ];
  return (
    <>
      <PageHeader title={t('sal.transaction.list')} description={t('sal.transaction.description')}
        actions={canFunnel ? <Link className="text-sm text-accent underline" to="/app/sales-funnel">{t('audit05.funnel.title')}</Link> : undefined} />
      <FilterBar className="mb-3" search={search} searchLabel={t('sal.transaction.search')} onSearch={(v) => { setSearch(v); setPage(1); }}
        resultCount={q.data?.total ?? null}>
        <Select label={t('sal.statusLabel')} hideLabel className="w-44" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}
          placeholder={t('sal.all')} options={STATUSES.map((s) => ({ value: s, label: t(`sal.status.${s}`) }))} />
        <Checkbox label={t('sal.mine')} checked={mine} onChange={(e) => setMine(e.target.checked)} />
      </FilterBar>
      <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
        <DataTable caption={t('sal.transaction.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(x) => x.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('sal.transaction.empty')}
          onRowClick={(x) => navigate(`/app/transactions/${x.id}`)} rowLabel={(x) => x.transactionNo} />
        {q.data && q.data.total > 0 && (
          <Pagination className="border-t border-line px-3 py-2" page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
        )}
      </div>
    </>
  );
}
