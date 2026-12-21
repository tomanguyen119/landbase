import { useState } from 'react';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { DataTable, EmptyState, ErrorState, FilterBar, Loading, MobileCardList, PageHeader, Pagination, Select, type DataColumn } from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { useTransactionParties } from '../../../domain-ui/transactionParties';
import { formatDate, formatVnd } from '../../../platform/format';
import { CONTRACT_STATUSES, type Contract, useContracts } from '../api';
import { CtrStatus } from './shared';

/** Sale contracts of the working legal entity; by default those still in progress. */
export function ContractsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const q = useContracts({ status: status || undefined, page, ...filterParams(cf) });
  const parties = useTransactionParties();
  const party = (txId: number) => parties.data?.[txId];
  const narrow = useMediaQuery('(max-width: 767px)');
  const columns: DataColumn<Contract>[] = [
    { key: 'no', header: t('ctr.contract.no'), cell: (c) => (
      <Link className="num font-medium text-link underline-offset-2 hover:underline" to={`/app/contracts/${c.id}`}>{c.contractNo}</Link>
    ) },
    { key: 'buyer', header: t('ctr.contract.buyer'), cell: (c) => (party(c.transactionId)?.customerName ? (
      <>
        <div className="font-medium text-ink">{party(c.transactionId)?.customerName}</div>
        <div className="num text-caption text-ink-muted">{party(c.transactionId)?.propertyCode}</div>
      </>
    ) : <span className="text-ink-subtle">—</span>) },
    { key: 'transaction', header: t('ctr.contract.transaction'), cell: (c) => (
      <Link className="num text-link underline-offset-2 hover:underline" to={`/app/transactions/${c.transactionId}`}>{c.transactionNo}</Link>
    ) },
    { key: 'value', header: t('ctr.contract.valueIncVat'), numeric: true, cell: (c) => formatVnd(c.contractValueIncVat) },
    { key: 'date', header: t('ctr.contract.signedOrExpected'), numeric: true, cell: (c) => formatDate(c.signedDate ?? c.expectedSignDate) },
    { key: 'status', header: t('ctr.statusLabel'), cell: (c) => <CtrStatus status={c.status} t={t} /> },
  ];
  return (
    <>
      <PageHeader title={t('ctr.contract.list')} description={t('ctr.contract.pageHint')} />
      <FilterBar className="mb-3" resultCount={q.data?.total ?? null}>
        <Select label={t('ctr.statusLabel')} hideLabel className="w-52" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}
          placeholder={t('ctr.all')} options={CONTRACT_STATUSES.map((s) => ({ value: s, label: t(`ctr.status.${s}`) }))} />
      </FilterBar>
      <CustomFieldFilterBar entityType="CONTRACT" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
        {narrow ? (
          q.isPending ? <Loading /> : q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
            : q.data.items.length === 0 ? <EmptyState>{t('ctr.contract.empty')}</EmptyState> : (
              // phones (ui-polish): a card per contract – buyer, unit and date under the number, value and status on the right
              <MobileCardList items={q.data.items.map((c) => ({
                key: c.id, to: `/app/contracts/${c.id}`,
                title: <span className="num">{c.contractNo}</span>,
                subtitle: [party(c.transactionId)?.customerName, party(c.transactionId)?.propertyCode, formatDate(c.signedDate ?? c.expectedSignDate)]
                  .filter(Boolean).join(' · '),
                trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{formatVnd(c.contractValueIncVat)}</span><CtrStatus status={c.status} t={t} /></span>,
              }))} />
            )
        ) : <DataTable caption={t('ctr.contract.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(c) => c.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('ctr.contract.empty')}
          onRowClick={(c) => navigate(`/app/contracts/${c.id}`)} rowLabel={(c) => c.contractNo} />}
        {q.data && q.data.total > 0 && (
          <Pagination className="border-t border-line px-3 py-2" page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
        )}
      </div>
    </>
  );
}
