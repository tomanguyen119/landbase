import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Checkbox, ErrorState, FilterBar, Loading, PageHeader, Pagination, Select } from '../../../design-system';
import { RECEIPT_STATUSES, useReceipts } from '../api';
import { ReceiptTable } from './shared';

/** Receipts of the working legal entity; by default those waiting for a second person to confirm. */
export function ReceiptsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState<string>('PENDING_CONFIRMATION');
  const [unallocatedOnly, setUnallocatedOnly] = useState(false);
  const [page, setPage] = useState(1);
  const q = useReceipts({ status: status || undefined, unallocatedOnly: unallocatedOnly || undefined, page, pageSize: 50 });
  return (
    <>
      <PageHeader title={t('col.receipt.list')} description={t('col.receipt.pageHint')} />
      <FilterBar className="mb-3" resultCount={q.data?.total ?? null}>
        <Select label={t('col.statusLabel')} hideLabel className="w-52" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}
          placeholder={t('col.all')} options={RECEIPT_STATUSES.map((s) => ({ value: s, label: t(`col.status.${s}`) }))} />
        <Checkbox label={t('col.receipt.unallocatedOnly')} checked={unallocatedOnly}
          onChange={(e) => { setUnallocatedOnly(e.target.checked); if (e.target.checked) setStatus(''); setPage(1); }} />
      </FilterBar>
      <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
        {q.isPending ? <Loading /> : q.isError ? <div className="p-3"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div> : (
          <>
            <ReceiptTable items={q.data.items} showTransaction />
            {q.data.total > 0 && (
              <Pagination className="border-t border-line px-3 py-2" page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
            )}
          </>
        )}
      </div>
    </>
  );
}
