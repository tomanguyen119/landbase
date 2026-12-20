import { useState } from 'react';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, EmptyState, ErrorState, Loading, PageHeader, MobileCardList } from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { CONTRACT_STATUSES, useContractParties, useContracts } from '../api';
import { useCan } from '../../../platform/permissions/useCan';
import { CtrStatus, inputCls } from './shared';

/** Sale contracts of the working legal entity; by default those still in progress. */
export function ContractsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const q = useContracts({ status: status || undefined, page, ...filterParams(cf) });
  const parties = useContractParties(useCan('sal.transaction.view'));
  const party = (txId: number) => parties.data?.[txId];
  return (
    <>
      <PageHeader title={t('ctr.contract.list')} />
      <p className="mb-3 text-sm text-ink-muted">{t('ctr.contract.pageHint')}</p>
      <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
        <select aria-label={t('ctr.statusLabel')} className={inputCls} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          <option value="">{t('ctr.all')}</option>
          {CONTRACT_STATUSES.map((s) => <option key={s} value={s}>{t(`ctr.status.${s}`)}</option>)}
        </select>
      </div>
      <CustomFieldFilterBar entityType="CONTRACT" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState>{t('ctr.contract.empty')}</EmptyState>
      ) : (
        <>
          <div className="lb-table-wrap">
            <MobileCardList items={q.data.items.map((c) => ({
              key: c.id, to: `/app/contracts/${c.id}`,
              title: c.contractNo,
              subtitle: [party(c.transactionId)?.customerName, party(c.transactionId)?.propertyCode, formatDate(c.signedDate ?? c.expectedSignDate)]
                .filter(Boolean).join(' · '),
              trailing: <span className="flex flex-col items-end gap-1"><span className="font-medium text-ink tabular-nums">{formatVnd(c.contractValueIncVat)}</span><CtrStatus status={c.status} t={t} /></span>,
            }))} />
            <table className="hidden w-full text-sm md:table">
              <thead className="bg-surface-2 text-left text-ink-muted">
                <tr>
                  <th className="px-3 py-2 font-medium">{t('ctr.contract.no')}</th>
                  <th className="px-3 py-2 font-medium">{t('ctr.contract.buyer')}</th>
                  <th className="px-3 py-2 font-medium">{t('ctr.contract.transaction')}</th>
                  <th className="px-3 py-2 text-right font-medium">{t('ctr.contract.valueIncVat')}</th>
                  <th className="px-3 py-2 font-medium">{t('ctr.contract.signedOrExpected')}</th>
                  <th className="px-3 py-2 font-medium">{t('ctr.statusLabel')}</th>
                </tr>
              </thead>
              <tbody>
                {q.data.items.map((c) => (
                  <tr key={c.id} className="border-t border-line">
                    <td className="px-3 py-2"><Link className="font-mono text-link underline-offset-2 hover:underline" to={`/app/contracts/${c.id}`}>{c.contractNo}</Link></td>
                    <td className="px-3 py-2">
                      {party(c.transactionId)?.customerName ? (
                        <><div className="font-medium text-ink">{party(c.transactionId)?.customerName}</div>
                          <div className="text-xs text-ink-muted tabular-nums">{party(c.transactionId)?.propertyCode}</div></>
                      ) : <span className="text-ink-subtle">—</span>}
                    </td>
                    <td className="px-3 py-2"><Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${c.transactionId}`}>{c.transactionNo}</Link></td>
                    <td className="whitespace-nowrap px-3 py-2 text-right font-medium tabular-nums">{formatVnd(c.contractValueIncVat)}</td>
                    <td className="px-3 py-2 tabular-nums">{formatDate(c.signedDate ?? c.expectedSignDate)}</td>
                    <td className="px-3 py-2"><CtrStatus status={c.status} t={t} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="mt-3 flex items-center justify-between text-sm text-ink-muted">
            <span>{t('ctr.total', { value: formatNumber(q.data.total) })}</span>
            <span className="flex gap-2">
              <Button disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>‹</Button>
              <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage((p) => p + 1)}>›</Button>
            </span>
          </div>
        </>
      )}
    </>
  );
}
