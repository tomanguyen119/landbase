import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDateTime, codeLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useDismissDuplicate, useDuplicates, useMarkLeadDuplicate, useMergeCustomers } from '../api';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/**
 * Suspected duplicates (ADR-016): open both records, then either dismiss the pair or – for leads – mark the newer one as a duplicate of the
 * other (only while it is NEW). Customers are never merged automatically: a person with crm.customer.merge keeps one record and retires the
 * other, which the server allows only when the retired one has no documents, identity papers or portal account (ADR-061); nothing is moved.
 */
export function DuplicatesPage() {
  const { t } = useTranslation();
  const [type, setType] = useState('');
  const [status, setStatus] = useState('OPEN');
  const q = useDuplicates(type, status);
  const dismiss = useDismissDuplicate();
  const mark = useMarkLeadDuplicate();
  const merge = useMergeCustomers();
  const canMerge = useCan('crm.customer.merge');
  const [pending, setPending] = useState<{ id: number; survivorId: number; retiredId: number } | null>(null);
  const [reason, setReason] = useState('');
  const link = (entityType: string, id: number) => <Link className="text-link hover:underline" to={`/app/${entityType === 'LEAD' ? 'leads' : 'customers'}/${id}`}>#{id}</Link>;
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
                    <td>{d.matchKeys.split(',').map((k) => codeLabel(t, 'crm.channel', k.trim())).join(', ')}</td><td className="text-right tabular-nums">{d.score}</td><td>{formatDateTime(d.createdAt)}</td>
                    <td className="flex gap-1 py-1">{d.status === 'OPEN' && (
                      <>
                        {d.entityType === 'LEAD' && (
                          <Button loading={mark.isPending} onClick={() => mark.mutate({ duplicateId: Math.max(d.leftId, d.rightId), originalId: Math.min(d.leftId, d.rightId) })}>
                            {t('crmDup.markNewer')}</Button>
                        )}
                        {d.entityType === 'CUSTOMER' && canMerge && [d.leftId, d.rightId].map((keep) => (
                          <Button key={keep} onClick={() => { setPending({ id: d.id, survivorId: keep, retiredId: keep === d.leftId ? d.rightId : d.leftId }); setReason(''); }}>
                            {t('crmDup.keep', { id: keep })}</Button>
                        ))}
                        <Button loading={dismiss.isPending} onClick={() => dismiss.mutate(d.id)}>{t('crmDup.dismiss')}</Button>
                      </>
                    )}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        {pending && (
          <div className="mt-3 rounded border border-line p-3 text-sm">
            <p className="mb-2">{t('crmDup.mergeConfirm', { keep: pending.survivorId, retire: pending.retiredId })}</p>
            <label className="mb-2 block">{t('crmDup.mergeReason')}
              <input className="mt-1 w-full rounded border border-line bg-surface px-2 py-1.5" value={reason} maxLength={1000} onChange={(e) => setReason(e.target.value)} />
            </label>
            <div className="flex gap-2">
              <Button variant="primary" disabled={!reason.trim()} loading={merge.isPending}
                onClick={() => merge.mutate({ ...pending, reason: reason.trim() }, { onSuccess: () => setPending(null) })}>{t('crmDup.merge')}</Button>
              <Button onClick={() => setPending(null)}>{t('app.cancel')}</Button>
            </div>
          </div>
        )}
        {merge.isError && <ErrorState error={merge.error} />}
        {mark.isError && <ErrorState error={mark.error} />}
        {dismiss.isError && <ErrorState error={dismiss.error} />}
      </Card>
    </>
  );
}
