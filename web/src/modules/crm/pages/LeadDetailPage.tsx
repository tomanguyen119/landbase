import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import {
  AddInDialog, Avatar, Button, Card, cx, EmptyState, ErrorState, KeyFigures, Loading, OverflowMenu, PageHeader, Timeline,
  type OverflowItem,
} from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { LEAD_NEXT, useAssignLead, useLead, useProjectOptions } from '../api';
import { lostReasonLabel } from './closeAndTags';
import { CrmStatus } from './shared';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { ReassignLeadDialog } from './ReassignLeadDialog';
import { ActivityForm, ConvertDialog, LeadLostDialog, LeadReopenDialog, StatusDialog } from './leadDialogs';

export function LeadDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useLead(id);
  const me = useAuthStore((s) => s.me);
  const canUpdate = useCan('crm.lead.update');
  const canAssign = useCan('crm.lead.assign');
  const canConvert = useCan('crm.lead.convert');
  const canReopen = useCan('crm.lead.reopen');
  const lostReasons = useCatalogue(CATALOGUES.lostReason);
  const unqualifiedReasons = useCatalogue(CATALOGUES.unqualifiedReason);
  const [losing, setLosing] = useState(false);
  const [reopening, setReopening] = useState(false);
  const canActivity = useCan('crm.activity.manage');
  const assign = useAssignLead(id);
  const sources = useCatalogue(CATALOGUES.leadSource);
  const activityTypes = useCatalogue(CATALOGUES.activityType);
  const [to, setTo] = useState<string | null>(null);
  const [converting, setConverting] = useState(false);
  const [reassigning, setReassigning] = useState(false);
  const names = useUserNames([q.data?.assignedUserId]);
  const projects = useProjectOptions();
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const l = q.data;
  const open = !['CONVERTED', 'DUPLICATE'].includes(l.status);
  const assignedName = l.assignedUserId ? names.data?.[l.assignedUserId] ?? `#${l.assignedUserId}` : null;
  const next = canUpdate && l.status !== 'LOST' ? LEAD_NEXT[l.status] ?? [] : [];
  // one clear way forward in the header; reassign / unqualified / lost / reopen live in the "…" menu (ui-polish 2026-12)
  const forward = next.filter((s) => s === 'QUALIFIED');
  const more: OverflowItem[] = [
    ...(canAssign ? [{ key: 'reassign', label: t('bizGaps.lead.reassign'), onSelect: () => setReassigning(true) }] : []),
    ...(canUpdate && canReopen && (l.status === 'LOST' || l.status === 'UNQUALIFIED') ? [{ key: 'reopen', label: t('crm.lost.reopen'), onSelect: () => setReopening(true) }] : []),
    ...next.filter((s) => s !== 'QUALIFIED').map((s) => ({ key: s, label: t(`crm.lead.to.${s}`), danger: s === 'LOST', separated: s === 'LOST',
      onSelect: () => (s === 'LOST' ? setLosing(true) : setTo(s)) })),
  ];
  const assignToMe = canAssign && !!me && l.assignedUserId !== me.userId;
  const hasActions = open && (assignToMe || forward.length > 0 || (canConvert && l.status === 'QUALIFIED') || more.length > 0);
  // first response time, in the coarsest unit that is not zero
  const responded = (from: string, to: string) => {
    const min = Math.max(0, Math.round((Date.parse(to) - Date.parse(from)) / 60_000));
    return min < 60 ? t('crm.lead.kpiRespondedMin', { count: min }) : min < 48 * 60 ? t('crm.lead.kpiRespondedH', { count: Math.round(min / 60) })
      : t('crm.lead.kpiRespondedD', { count: Math.round(min / 1440) });
  };
  const project = l.projectId ? projects.data?.find((x) => x.id === l.projectId) : undefined;
  return (
    <>
      <PageHeader title={`${l.leadCode} · ${l.fullName}`} description={t('crm.lead.detailHint')}
        back={{ to: '/app/leads', label: t('crm.lead.list') }} leading={<Avatar name={l.fullName} size="lg" />}
        actions={hasActions && (
          <>
            {assignToMe && (
              <Button loading={assign.isPending} onClick={() => assign.mutate({ assignedUserId: me.userId, rowVersion: l.rowVersion })}>{t('crm.lead.assignToMe')}</Button>
            )}
            {forward.map((s) => <Button key={s} variant={canConvert && l.status === 'QUALIFIED' ? 'secondary' : 'primary'} onClick={() => setTo(s)}>{t(`crm.lead.to.${s}`)}</Button>)}
            {canConvert && l.status === 'QUALIFIED' && <Button variant="primary" onClick={() => setConverting(true)}>{t('crm.lead.convert')}</Button>}
            {more.length > 0 && <OverflowMenu items={more} label={t('crm.lead.actions')} />}
          </>
        )}>
        <span className="flex flex-wrap items-center gap-2">
          <CrmStatus status={l.status} t={t} />
          {!open && <span>{t('crm.lead.closed')}</span>}
          {l.status === 'NEW' && <span className="text-caption">{t('crm.lead.newHint')}</span>}
          {(l.status === 'LOST' || l.status === 'UNQUALIFIED') && !(canUpdate && canReopen) && <span className="text-caption">{t('crm.lost.reopenNoPermission')}</span>}
        </span>
      </PageHeader>
      {assign.isError && <div className="mb-4"><ErrorState error={assign.error} /></div>}
      <AiContextActions entity={{ type: 'crm.Lead', id, label: `${l.leadCode} – ${l.fullName}` }} />
      <KeyFigures items={[
        { label: t('crm.lead.source'), value: catalogueLabel(sources.data, l.sourceChannel),
          hint: [l.externalSource, t('crm.lead.kpiCreated', { date: formatDate(l.createdAt) })].filter(Boolean).join(' · ') },
        { label: t('crm.lead.assigned'), value: assignedName ?? t('crm.lead.kpiUnassigned'),
          hint: l.assignedAt ? t('crm.lead.kpiAssignedAt', { date: formatDateTime(l.assignedAt) }) : undefined },
        l.firstContactedAt
          ? { label: t('crm.lead.kpiFirstContact'), value: formatDateTime(l.firstContactedAt), hint: responded(l.createdAt, l.firstContactedAt) }
          : { label: t('crm.lead.kpiFirstContact'), value: t('crm.lead.kpiNotYet'),
            hint: l.firstContactDueAt
              ? <span className={cx(l.isOverdue && 'font-medium text-danger-fg')}>{l.isOverdue ? `${t('crm.lead.overdue')} · ` : ''}{t('crm.lead.kpiDue', { date: formatDateTime(l.firstContactDueAt) })}</span>
              : t('crm.lead.noSla') },
        { label: t('crm.lead.kpiActivities'), value: String(l.activities.length),
          hint: l.activities.length > 0 ? t('crm.lead.kpiActivitiesHint', { done: l.activities.filter((a) => a.doneAt).length, pending: l.activities.filter((a) => !a.doneAt).length }) : undefined },
      ]} />
      {/* facts on the left (contact, interest, custom fields); the care timeline - what is next, what was done - takes the wide column */}
      <div className="grid items-start gap-4 lg:grid-cols-5">
        <div className="flex min-w-0 flex-col gap-4 lg:col-span-2">
          <Card title={t('crm.lead.info')}>
            <dl className="grid grid-cols-[minmax(0,8.5rem)_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-sm">
              <dt className="text-ink-muted">{t('crm.customer.phone')}</dt><dd className="num">{l.phoneMasked ?? '—'}</dd>
              <dt className="text-ink-muted">{t('crm.customer.email')}</dt><dd className="num truncate">{l.emailMasked ?? '—'}</dd>
              <dt className="text-ink-muted">{t('crm.lead.project')}</dt>
              <dd>{l.projectId ? (project ? `${project.projectCode} · ${project.projectName}` : `#${l.projectId}`) : t('crm.lead.noProject')}</dd>
              <dt className="text-ink-muted">{t('crm.lead.firstContactDue')}</dt>
              <dd className={cx('num', l.isOverdue && !l.firstContactedAt && 'font-medium text-danger-fg')}>{l.firstContactDueAt ? formatDateTime(l.firstContactDueAt) : t('crm.lead.noSla')}</dd>
              <dt className="text-ink-muted">{t('crm.lead.firstContacted')}</dt><dd className="num">{l.firstContactedAt ? formatDateTime(l.firstContactedAt) : '—'}</dd>
              {l.externalRef && (<><dt className="text-ink-muted">{t('crm.lead.externalRef')}</dt><dd className="num">{l.externalRef}</dd></>)}
              {l.lostReasonCode && (<><dt className="text-ink-muted">{t('crm.lost.reason')}</dt><dd>{lostReasonLabel(lostReasons.data, l.lostReasonCode)}</dd></>)}
              {l.unqualifiedReasonCode && (<><dt className="text-ink-muted">{t('crm.lead.unqualifiedReason')}</dt><dd>{catalogueLabel(unqualifiedReasons.data, l.unqualifiedReasonCode)}</dd></>)}
              {!!l.reopenCount && (<><dt className="text-ink-muted">{t('crm.lead.reopenCount')}</dt><dd className={cx('num', l.reopenCount > 2 && 'font-medium text-danger-fg')}>{l.reopenCount}</dd></>)}
              {l.priority && (<><dt className="text-ink-muted">{t('crm.lead.priority')}</dt><dd>{t(`crm.lead.priorities.${l.priority}`)}</dd></>)}
              {l.statusReason && (<><dt className="text-ink-muted">{l.lostReasonCode || l.unqualifiedReasonCode ? t('crm.lost.note') : t('crm.lead.reason')}</dt><dd>{l.statusReason}</dd></>)}
              {l.customerId && (<><dt className="text-ink-muted">{t('crm.lead.customer')}</dt><dd><Link className="num text-link underline" to={`/app/customers/${l.customerId}`}>#{l.customerId}</Link></dd></>)}
              {l.duplicateOfLeadId && (<><dt className="text-ink-muted">{t('crm.lead.duplicateOf')}</dt><dd><Link className="num text-link underline" to={`/app/leads/${l.duplicateOfLeadId}`}>#{l.duplicateOfLeadId}</Link></dd></>)}
              {l.note && (<><dt className="text-ink-muted">{t('crm.lead.note')}</dt><dd className="whitespace-pre-wrap">{l.note}</dd></>)}
            </dl>
          </Card>
          <CustomFieldsSection entityType="LEAD" entityId={l.id} />
        </div>
        <Card className="lg:col-span-3" title={t('crm.activity.title')} actions={canActivity && open && (
          <AddInDialog label={t('crm.activity.add')}>{(done) => <ActivityForm leadId={l.id} onDone={done} />}</AddInDialog>
        )}>
          {l.activities.length === 0 ? <EmptyState size="sm">{t('crm.activity.empty')}</EmptyState> : (
            <div className="flex flex-col gap-5">
              {([['upcoming', l.activities.filter((a) => !a.doneAt).sort((a, b) => (a.dueAt ?? a.createdAt).localeCompare(b.dueAt ?? b.createdAt))],
                ['done', l.activities.filter((a) => a.doneAt).sort((a, b) => b.doneAt!.localeCompare(a.doneAt!))]] as const).map(([k, list]) => list.length > 0 && (
                <section key={k}>
                  <h3 className="mb-3 text-caption font-semibold uppercase tracking-wide text-ink-subtle">{t(`crm.c360.${k}`)} · {list.length}</h3>
                  <Timeline label={t(`crm.c360.${k}`)} items={list.map((a) => ({
                    key: a.id,
                    title: a.subject,
                    note: a.content ?? undefined,
                    meta: `${catalogueLabel(activityTypes.data, a.activityType)} · ${a.doneAt ? formatDateTime(a.doneAt) : a.dueAt ? t('crm.c360.dueOn', { date: formatDateTime(a.dueAt) }) : t('crm.activity.pending')}`,
                    tone: a.doneAt ? 'success' as const : 'warning' as const,
                  }))} />
                </section>
              ))}
            </div>
          )}
        </Card>
      </div>
      {to && <StatusDialog lead={l} to={to} onClose={() => setTo(null)} />}
      {losing && <LeadLostDialog lead={l} onClose={() => setLosing(false)} />}
      {reopening && <LeadReopenDialog lead={l} onClose={() => setReopening(false)} />}
      {reassigning && <ReassignLeadDialog lead={l} currentName={assignedName}
        onClose={() => setReassigning(false)} />}
      {converting && <ConvertDialog lead={l} onClose={() => setConverting(false)} />}
    </>
  );
}
