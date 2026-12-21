import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  Badge, Button, Card, DataTable, Dialog, ErrorState, FilterBar, PageHeader, Select, Textarea, useToast, type DataColumn,
} from '../../../design-system';
import { codeLabel, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useDismissDuplicate, useDuplicates, useMarkLeadDuplicate, useMergeCustomers, type DuplicateCandidate } from '../api';

/**
 * Suspected duplicates (ADR-016): open both records, then either dismiss the pair or – for leads – mark the newer one as a duplicate of the
 * other (only while it is NEW). Customers are never merged automatically: a person with crm.customer.merge keeps one record and retires the
 * other, which the server allows only when the retired one has no documents, identity papers or portal account (ADR-061); nothing is moved.
 */
export function DuplicatesPage() {
  const { t } = useTranslation();
  const toast = useToast();
  const [type, setType] = useState('');
  const [status, setStatus] = useState('OPEN');
  const q = useDuplicates(type, status);
  const dismiss = useDismissDuplicate();
  const mark = useMarkLeadDuplicate();
  const merge = useMergeCustomers();
  const canMerge = useCan('crm.customer.merge');
  const [pending, setPending] = useState<{ id: number; survivorId: number; retiredId: number } | null>(null);
  const [reason, setReason] = useState('');
  const link = (entityType: string, id: number) => (
    <Link className="num text-link hover:underline" to={`/app/${entityType === 'LEAD' ? 'leads' : 'customers'}/${id}`}>#{id}</Link>
  );
  const done = (title: string) => () => toast.show({ tone: 'success', title });
  const columns: DataColumn<DuplicateCandidate>[] = [
    { key: 'type', header: t('crmDup.type'), cell: (d) => <Badge tone={d.entityType === 'LEAD' ? 'info' : 'primary'}>{t(`crmDup.${d.entityType}`)}</Badge> },
    { key: 'first', header: t('crmDup.first'), cell: (d) => link(d.entityType, d.leftId) },
    { key: 'second', header: t('crmDup.second'), cell: (d) => link(d.entityType, d.rightId) },
    { key: 'keys', header: t('crmDup.matchKeys'), cell: (d) => <span className="text-caption">{d.matchKeys.split(',').map((k) => codeLabel(t, 'crm.channel', k.trim())).join(', ')}</span> },
    { key: 'score', header: t('crmDup.score'), numeric: true, value: (d) => d.score },
    { key: 'found', header: t('crmDup.found'), numeric: true, cell: (d) => formatDateTime(d.createdAt) },
    { key: 'actions', header: <span className="sr-only">{t('crm.lead.actions')}</span>, align: 'right', cell: (d) => d.status === 'OPEN' && (
      <span className="flex flex-wrap justify-end gap-1">
        {d.entityType === 'LEAD' && (
          <Button size="sm" loading={mark.isPending} onClick={() => mark.mutate({ duplicateId: Math.max(d.leftId, d.rightId), originalId: Math.min(d.leftId, d.rightId) },
            { onSuccess: done(t('crmDup.marked')) })}>
            {t('crmDup.markNewer')}</Button>
        )}
        {d.entityType === 'CUSTOMER' && canMerge && [d.leftId, d.rightId].map((keep) => (
          <Button key={keep} size="sm" onClick={() => { setPending({ id: d.id, survivorId: keep, retiredId: keep === d.leftId ? d.rightId : d.leftId }); setReason(''); }}>
            {t('crmDup.keep', { id: keep })}</Button>
        ))}
        <Button size="sm" variant="ghost" loading={dismiss.isPending} onClick={() => dismiss.mutate(d.id, { onSuccess: done(t('crmDup.dismissed')) })}>{t('crmDup.dismiss')}</Button>
      </span>
    ) },
  ];
  return (
    <>
      <PageHeader title={t('crmDup.title')} description={t('crmDup.hint')} />
      <FilterBar className="mb-3" resultCount={q.data?.length ?? null}>
        <Select label={t('crmDup.type')} hideLabel className="w-full sm:w-44" value={type} onChange={(e) => setType(e.target.value)} placeholder={t('crmDup.allTypes')}
          options={[{ value: 'LEAD', label: t('crmDup.LEAD') }, { value: 'CUSTOMER', label: t('crmDup.CUSTOMER') }]} />
        <Select label={t('col.statusLabel')} hideLabel className="w-full sm:w-44" value={status} onChange={(e) => setStatus(e.target.value)}
          options={['OPEN', 'MERGED', 'DISMISSED'].map((s) => ({ value: s, label: t(`crmDup.status.${s}`) }))} />
      </FilterBar>
      {(mark.isError || dismiss.isError) && (
        <div className="mb-3 flex flex-col gap-2">
          {mark.isError && <ErrorState error={mark.error} />}
          {dismiss.isError && <ErrorState error={dismiss.error} />}
        </div>
      )}
      <Card padding="none">
        {q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div> : (
          <DataTable caption={t('crmDup.title')} columns={columns} rows={q.data ?? []} rowKey={(d) => d.id} loading={q.isPending} empty={t('crmDup.none')} />
        )}
      </Card>
      {pending && (
        <Dialog open title={t('crmDup.mergeTitle')} onClose={() => { merge.reset(); setPending(null); }}>
          <form className="flex flex-col gap-3" onSubmit={(e) => {
            e.preventDefault();
            if (!reason.trim()) return;
            merge.mutate({ ...pending, reason: reason.trim() }, { onSuccess: () => { setPending(null); toast.show({ tone: 'success', title: t('crmDup.merged') }); } });
          }}>
            <p className="rounded-md bg-warning-soft px-3 py-2 text-sm text-warning-fg">{t('crmDup.mergeConfirm', { keep: pending.survivorId, retire: pending.retiredId })}</p>
            <Textarea label={t('crmDup.mergeReason')} value={reason} maxLength={1000} onChange={(e) => setReason(e.target.value)} />
            {merge.isError && <ErrorState error={merge.error} />}
            <div className="flex flex-wrap justify-end gap-2">
              <Button type="button" onClick={() => { merge.reset(); setPending(null); }}>{t('app.cancel')}</Button>
              <Button type="submit" variant="primary" disabled={!reason.trim()} loading={merge.isPending}>{t('crmDup.merge')}</Button>
            </div>
          </form>
        </Dialog>
      )}
    </>
  );
}
