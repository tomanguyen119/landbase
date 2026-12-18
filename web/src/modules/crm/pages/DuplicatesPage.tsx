import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useDismissDuplicate, useDuplicates, useMarkLeadDuplicate } from '../api';

const select = 'rounded border border-line bg-surface px-2 py-1.5 text-sm';

/**
 * Suspected duplicates (ADR-016): open both records, then either dismiss the pair or – for leads – mark the newer one as a duplicate of the
 * other (only while it is NEW). Customers are never merged automatically; merging customers waits for BQ (legal identity, contracts).
 */
export function DuplicatesPage() {
  const { t } = useTranslation();
  const [type, setType] = useState('');
  const [status, setStatus] = useState('OPEN');
  const q = useDuplicates(type, status);
  const dismiss = useDismissDuplicate();
  const mark = useMarkLeadDuplicate();
  const link = (entityType: string, id: number) => <Link className="text-primary hover:underline" to={`/app/${entityType === 'LEAD' ? 'leads' : 'customers'}/${id}`}>#{id}</Link>;
  return (
    <>
      <PageHeader title={t('crmDup.title')} />
      <Card>
        <div className="mb-3 flex gap-2">
          <select className={select} aria-label={t('crmDup.type')} value={type} onChange={(e) => setType(e.target.value)}>
            <option value="">{t('crmDup.allTypes')}</option><option value="LEAD">{t('crmDup.LEAD')}</option><option value="CUSTOMER">{t('crmDup.CUSTOMER')}</option>
          </select>
          <select className={select} aria-label={t('col.statusLabel')} value={status} onChange={(e) => setStatus(e.target.value)}>
            {['OPEN', 'MERGED', 'DISMISSED'].map((s) => <option key={s} value={s}>{t(`crmDup.status.${s}`)}</option>)}
          </select>
        </div>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
          ? <EmptyState>{t('crmDup.none')}</EmptyState> : (
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted"><th>{t('crmDup.type')}</th><th>{t('crmDup.first')}</th><th>{t('crmDup.second')}</th>
                <th>{t('crmDup.matchKeys')}</th><th className="text-right">{t('crmDup.score')}</th><th>{t('crmDup.found')}</th><th /></tr></thead>
              <tbody>
                {q.data.map((d) => (
                  <tr key={d.id} className="border-t border-line">
                    <td>{t(`crmDup.${d.entityType}`)}</td><td>{link(d.entityType, d.leftId)}</td><td>{link(d.entityType, d.rightId)}</td>
                    <td>{d.matchKeys}</td><td className="text-right">{d.score}</td><td>{formatDateTime(d.createdAt)}</td>
                    <td className="flex gap-1 py-1">{d.status === 'OPEN' && (
                      <>
                        {d.entityType === 'LEAD' && (
                          <Button loading={mark.isPending} onClick={() => mark.mutate({ duplicateId: Math.max(d.leftId, d.rightId), originalId: Math.min(d.leftId, d.rightId) })}>
                            {t('crmDup.markNewer')}</Button>
                        )}
                        <Button loading={dismiss.isPending} onClick={() => dismiss.mutate(d.id)}>{t('crmDup.dismiss')}</Button>
                      </>
                    )}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        {mark.isError && <ErrorState error={mark.error} />}
        {dismiss.isError && <ErrorState error={dismiss.error} />}
      </Card>
    </>
  );
}
