import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatNumber } from '../../../platform/format';
import { RECEIPT_STATUSES, useReceipts } from '../api';
import { ReceiptTable, inputCls } from './shared';

/** Receipts of the working legal entity; by default those waiting for a second person to confirm. */
export function ReceiptsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState<string>('PENDING_CONFIRMATION');
  const [unallocatedOnly, setUnallocatedOnly] = useState(false);
  const [page, setPage] = useState(1);
  const q = useReceipts({ status: status || undefined, unallocatedOnly: unallocatedOnly || undefined, page, pageSize: 50 });
  return (
    <>
      <PageHeader title={t('col.receipt.list')} />
      <p className="mb-3 text-sm text-ink-muted">{t('col.receipt.pageHint')}</p>
      <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
        <select aria-label={t('col.statusLabel')} className={inputCls} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          <option value="">{t('col.all')}</option>
          {RECEIPT_STATUSES.map((s) => <option key={s} value={s}>{t(`col.status.${s}`)}</option>)}
        </select>
        <label className="flex items-center gap-1">
          <input type="checkbox" checked={unallocatedOnly} onChange={(e) => { setUnallocatedOnly(e.target.checked); if (e.target.checked) setStatus(''); setPage(1); }} />
          {t('col.receipt.unallocatedOnly')}
        </label>
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState>{t('col.receipt.empty')}</EmptyState>
      ) : (
        <>
          <div className="rounded-lg border border-line bg-surface"><ReceiptTable items={q.data.items} showTransaction /></div>
          <div className="mt-3 flex items-center justify-between text-sm text-ink-muted">
            <span>{t('col.total', { value: formatNumber(q.data.total) })}</span>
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
