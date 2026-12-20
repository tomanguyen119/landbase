import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { delegationInForce, useCancelDelegation, useColleagues, useCreateDelegation, useDelegations, useWfDocumentTypes, type Colleague } from '../api';
import { DateField } from '../../../design-system/DateInput';

const today = () => new Date().toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' });
const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/**
 * Delegating my approvals while I am away (ADR-011): from the start date new approval tasks go to the colleague – only if they hold the
 * approve permission themselves (checked by the server for each task). Tasks already assigned stay with me.
 */
export function DelegationsPage() {
  const { t } = useTranslation();
  const myId = useAuthStore((s) => s.me?.userId);
  const canAll = useCan('wf.delegation.manage');
  const [all, setAll] = useState(false);
  const list = useDelegations(all && canAll);
  const types = useWfDocumentTypes();
  const create = useCreateDelegation();
  const cancel = useCancelDelegation();
  const [search, setSearch] = useState('');
  const people = useColleagues(search);
  const [to, setTo] = useState<Colleague | null>(null);
  const empty = { documentType: '', startDate: today(), endDate: today(), reason: '' };
  const [f, setF] = useState(empty);
  const now = today();

  return (
    <>
      <PageHeader title={t('wf.delegations')} />
      <div className="grid gap-4">
        <Card title={t('wf.newDelegation')}>
          <form className="grid max-w-xl gap-2" onSubmit={(e) => {
            e.preventDefault();
            if (!to) return;
            create.mutate({ toUserId: to.id, documentType: f.documentType || null, startDate: f.startDate, endDate: f.endDate, reason: f.reason.trim() },
              { onSuccess: () => { setF(empty); setTo(null); setSearch(''); } });
          }}>
            <p className="text-sm text-ink-muted">{t('wf.delegationHint')}</p>
            {to ? (
              <div className="flex items-center gap-2 text-sm">{t('wf.delegateTo')}: <strong>{to.fullName}</strong> ({to.userName})
                <Button type="button" onClick={() => setTo(null)}>{t('wf.change')}</Button></div>
            ) : (
              <>
                <Field label={t('wf.delegateTo')} placeholder={t('wf.searchColleague')} value={search} onChange={(e) => setSearch(e.target.value)} />
                {people.data && people.data.length > 0 && (
                  <ul className="rounded border border-line text-sm">
                    {people.data.filter((p) => p.id !== myId).map((p) => (
                      <li key={p.id}><button type="button" className="w-full px-2 py-1 text-left hover:bg-surface-2" onClick={() => setTo(p)}>{p.fullName} · {p.userName}</button></li>
                    ))}
                  </ul>
                )}
              </>
            )}
            <label className="grid gap-1 text-sm font-medium">{t('wf.documentType')}
              <select className={select} value={f.documentType} onChange={(e) => setF({ ...f, documentType: e.target.value })}>
                <option value="">{t('wf.allDocumentTypes')}</option>
                {types.data?.map((d) => <option key={d.code} value={d.code}>{d.name}</option>)}
              </select>
            </label>
            <div className="grid grid-cols-2 gap-2">
              <DateField label={t('wf.startDate')} required value={f.startDate} onChange={(e) => setF({ ...f, startDate: e.target.value })} />
              <DateField label={t('wf.endDate')} required value={f.endDate} onChange={(e) => setF({ ...f, endDate: e.target.value })} />
            </div>
            <Field label={t('wf.reason')} maxLength={500} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} />
            {create.isError && <ErrorState error={create.error} />}
            <Button variant="primary" type="submit" disabled={!to} loading={create.isPending}>{t('wf.delegate')}</Button>
          </form>
        </Card>
        <Card title={t('wf.delegationList')}>
          {canAll && (
            <label className="mb-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />{t('wf.allPeople')}</label>
          )}
          {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.length === 0
            ? <EmptyState>{t('wf.noDelegations')}</EmptyState> : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('wf.from')}</th><th>{t('wf.delegateTo')}</th><th>{t('wf.documentType')}</th>
                  <th>{t('wf.period')}</th><th>{t('col.statusLabel')}</th><th /></tr></thead>
                <tbody>
                  {list.data.map((d) => (
                    <tr key={d.id} className="border-t border-line">
                      <td>{d.fromName ?? `#${d.fromUserId}`}</td><td>{d.toName ?? `#${d.toUserId}`}</td>
                      <td>{d.documentType ? types.data?.find((x) => x.code === d.documentType)?.name ?? d.documentType : t('wf.allDocumentTypes')}</td>
                      <td>{formatDate(d.startDate)} – {formatDate(d.endDate)}</td>
                      <td>{d.status === 'ACTIVE' ? (delegationInForce(d, now) ? t('wf.inForce') : d.endDate < now ? t('wf.expired') : t('wf.upcoming')) : t('wf.cancelled')}</td>
                      <td>{d.status === 'ACTIVE' && d.endDate >= now && (d.fromUserId === myId || canAll) && (
                        <Button loading={cancel.isPending} onClick={() => cancel.mutate(d.id)}>{t('wf.cancelDelegation')}</Button>
                      )}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          {cancel.isError && <ErrorState error={cancel.error} />}
        </Card>
      </div>
    </>
  );
}
