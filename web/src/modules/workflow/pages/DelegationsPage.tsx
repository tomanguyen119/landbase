import { UserCheck, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Avatar, Badge, Button, Card, DataTable, DatePicker, ErrorState, Input, PageHeader, Select, Switch, cx, focusRing, useToast, type DataColumn, type Tone,
} from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { delegationInForce, useCancelDelegation, useColleagues, useCreateDelegation, useDelegations, useWfDocumentTypes, type Colleague, type Delegation } from '../api';

const today = () => new Date().toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' });

/** Status of a delegation on a day: the label key and the badge tone. */
export function delegationState(d: Delegation, now: string): { key: string; tone: Tone } {
  if (d.status !== 'ACTIVE') return { key: 'wf.cancelled', tone: 'neutral' };
  if (delegationInForce(d, now)) return { key: 'wf.inForce', tone: 'success' };
  return d.endDate < now ? { key: 'wf.expired', tone: 'neutral' } : { key: 'wf.upcoming', tone: 'info' };
}

/**
 * Delegating my approvals while I am away (ADR-011): from the start date new approval tasks go to the colleague – only if they hold the
 * approve permission themselves (checked by the server for each task). Tasks already assigned stay with me.
 */
export function DelegationsPage() {
  const { t } = useTranslation();
  const toast = useToast();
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
  const typeName = (code: string | null) => (code ? types.data?.find((x) => x.code === code)?.name ?? code : t('wf.allDocumentTypes'));
  const candidates = (people.data ?? []).filter((p) => p.id !== myId);

  const columns: DataColumn<Delegation>[] = [
    { key: 'from', header: t('wf.from'), value: (d) => d.fromName ?? `#${d.fromUserId}` },
    { key: 'to', header: t('wf.delegateTo'), value: (d) => d.toName ?? `#${d.toUserId}` },
    { key: 'type', header: t('wf.documentType'), value: (d) => typeName(d.documentType) },
    { key: 'period', header: t('wf.period'), value: (d) => d.startDate, cell: (d) => <span className="num whitespace-nowrap">{formatDate(d.startDate)} – {formatDate(d.endDate)}</span> },
    { key: 'status', header: t('col.statusLabel'), cell: (d) => { const s = delegationState(d, now); return <Badge tone={s.tone} dot>{t(s.key)}</Badge>; } },
    { key: 'actions', header: <span className="sr-only">{t('wf.cancelDelegation')}</span>, align: 'right', cell: (d) =>
      d.status === 'ACTIVE' && d.endDate >= now && (d.fromUserId === myId || canAll) ? (
        <Button size="sm" variant="ghost" loading={cancel.isPending && cancel.variables === d.id}
          onClick={() => cancel.mutate(d.id, { onSuccess: () => toast.show({ title: t('wf.cancelledToast') }) })}>{t('wf.cancelDelegation')}</Button>
      ) : null },
  ];

  return (
    <div className="flex flex-col gap-4">
      <PageHeader title={t('wf.delegations')} description={t('wf.delegationHint')} />
      <div className="grid gap-4 lg:grid-cols-[minmax(0,26rem)_1fr] lg:items-start">
        <Card title={t('wf.newDelegation')}>
          <form className="grid gap-3" onSubmit={(e) => {
            e.preventDefault();
            if (!to) return;
            create.mutate({ toUserId: to.id, documentType: f.documentType || null, startDate: f.startDate, endDate: f.endDate, reason: f.reason.trim() },
              { onSuccess: () => { toast.show({ title: t('wf.createdToast', { name: to.fullName }), tone: 'success' }); setF(empty); setTo(null); setSearch(''); } });
          }}>
            {to ? (
              <div className="flex flex-col gap-1">
                <span className="text-sm font-medium text-ink">{t('wf.delegateTo')}</span>
                <div className="flex items-center gap-2 rounded-md border border-line bg-surface-2 px-3 py-2 text-sm">
                  <Avatar name={to.fullName} size="sm" />
                  <span className="min-w-0 flex-1"><strong>{to.fullName}</strong> <span className="text-ink-muted">({to.userName})</span></span>
                  <Button type="button" size="sm" variant="ghost" icon={<X className="h-3.5 w-3.5" aria-hidden />} onClick={() => setTo(null)}>{t('wf.change')}</Button>
                </div>
              </div>
            ) : (
              <div className="flex flex-col gap-1">
                <Input label={t('wf.delegateTo')} placeholder={t('wf.searchColleague')} value={search} onChange={(e) => setSearch(e.target.value)} />
                {candidates.length > 0 && (
                  <ul aria-label={t('wf.delegateTo')} className="max-h-56 overflow-y-auto rounded-md border border-line bg-surface-elevated p-1 shadow-card">
                    {candidates.map((p) => (
                      <li key={p.id}>
                        <button type="button" onClick={() => setTo(p)}
                          className={cx('flex w-full items-center gap-2 rounded-sm px-2 py-1.5 text-left text-sm hover:bg-surface-2', focusRing)}>
                          <Avatar name={p.fullName} size="xs" />{p.fullName} <span className="text-ink-muted">· {p.userName}</span>
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            )}
            <Select label={t('wf.documentType')} value={f.documentType} onChange={(e) => setF({ ...f, documentType: e.target.value })}
              options={[{ value: '', label: t('wf.allDocumentTypes') }, ...(types.data ?? []).map((d) => ({ value: d.code, label: d.name }))]} />
            <div className="grid grid-cols-2 gap-3">
              <DatePicker label={t('wf.startDate')} required value={f.startDate} onChange={(v) => setF({ ...f, startDate: v })} />
              <DatePicker label={t('wf.endDate')} required value={f.endDate} onChange={(v) => setF({ ...f, endDate: v })} />
            </div>
            <Input label={t('wf.reason')} maxLength={500} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} />
            {create.isError && <ErrorState error={create.error} />}
            <Button variant="primary" type="submit" icon={<UserCheck className="h-4 w-4" aria-hidden />} disabled={!to} loading={create.isPending}>{t('wf.delegate')}</Button>
          </form>
        </Card>
        <Card title={t('wf.delegationList')} padding="none"
          actions={canAll && <Switch size="sm" checked={all} onChange={setAll} label={t('wf.allPeople')} />}>
          <DataTable caption={t('wf.delegationList')} columns={columns} rows={list.data ?? []} rowKey={(d) => d.id}
            loading={list.isPending} error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('wf.noDelegations')} />
          {cancel.isError && <div className="p-3"><ErrorState error={cancel.error} /></div>}
        </Card>
      </div>
    </div>
  );
}
