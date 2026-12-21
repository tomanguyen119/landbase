import { ExternalLink } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { AddInDialog, Avatar, Button, Drawer, EmptyState, ErrorState, Loading, OverflowMenu, Timeline, cx, type OverflowItem } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { LEAD_NEXT, useAssignLead, useCampaignOptions, useLead, useProjectOptions } from '../api';
import { lostReasonLabel } from './closeAndTags';
import { ActivityForm, ConvertDialog, LeadLostDialog, LeadReopenDialog, StatusDialog } from './leadDialogs';
import { ReassignLeadDialog } from './ReassignLeadDialog';
import { CrmStatus } from './shared';

/**
 * One lead detail panel shared by the list, the Kanban board and the report (lead workspace 2026-12). It reads GET /crm/leads/{id} and acts only
 * through the existing endpoints and dialogs, so every rule the server checks (transitions, reasons, permissions, row version) still applies; a
 * mutation refreshes every ['crm'] query, so the three views stay in step. "Mở trang chi tiết" keeps the full page (custom fields, AI actions).
 */
export function LeadDrawer({ id, onClose }: { id: number | null; onClose: () => void }) {
  const { t } = useTranslation();
  return (
    <Drawer open={id !== null} onClose={onClose} size="lg" title={t('crm.leadWs.drawer.title')}>
      {id !== null && <LeadDrawerBody key={id} id={id} />}
    </Drawer>
  );
}

function Row({ label, children, tone }: { label: string; children: React.ReactNode; tone?: 'danger' }) {
  return (
    <>
      <dt className="text-ink-muted">{label}</dt>
      <dd className={cx('min-w-0 break-words', tone === 'danger' && 'font-medium text-danger-fg')}>{children}</dd>
    </>
  );
}

function LeadDrawerBody({ id }: { id: number }) {
  const { t } = useTranslation();
  const q = useLead(id);
  const me = useAuthStore((s) => s.me);
  const canUpdate = useCan('crm.lead.update');
  const canAssign = useCan('crm.lead.assign');
  const canConvert = useCan('crm.lead.convert');
  const canReopen = useCan('crm.lead.reopen');
  const canActivity = useCan('crm.activity.manage');
  const canCampaigns = useCan('mkt.campaign.view');
  const assign = useAssignLead(id);
  const sources = useCatalogue(CATALOGUES.leadSource);
  const activityTypes = useCatalogue(CATALOGUES.activityType);
  const lostReasons = useCatalogue(CATALOGUES.lostReason);
  const unqualifiedReasons = useCatalogue(CATALOGUES.unqualifiedReason);
  const projects = useProjectOptions();
  const campaigns = useCampaignOptions(canCampaigns);
  const names = useUserNames([q.data?.assignedUserId, ...(q.data?.activities ?? []).map((a) => a.ownerUserId)]);
  const [to, setTo] = useState<string | null>(null);
  const [losing, setLosing] = useState(false);
  const [reopening, setReopening] = useState(false);
  const [converting, setConverting] = useState(false);
  const [reassigning, setReassigning] = useState(false);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const l = q.data;
  const open = !['CONVERTED', 'DUPLICATE'].includes(l.status);
  const assignedName = l.assignedUserId ? names.data?.[l.assignedUserId] ?? `#${l.assignedUserId}` : null;
  const next = canUpdate && open && l.status !== 'LOST' ? LEAD_NEXT[l.status] ?? [] : [];
  const project = l.projectId ? projects.data?.find((p) => p.id === l.projectId) : undefined;
  const campaign = l.campaignId ? campaigns.data?.find((c) => c.id === l.campaignId) : undefined;
  const assignToMe = open && canAssign && !!me && l.assignedUserId !== me.userId;
  const more: OverflowItem[] = [
    ...(open && canAssign ? [{ key: 'reassign', label: t('bizGaps.lead.reassign'), onSelect: () => setReassigning(true) }] : []),
    ...(canUpdate && canReopen && (l.status === 'LOST' || l.status === 'UNQUALIFIED') ? [{ key: 'reopen', label: t('crm.lost.reopen'), onSelect: () => setReopening(true) }] : []),
    ...next.filter((s) => s !== 'QUALIFIED').map((s) => ({ key: s, label: t(`crm.lead.to.${s}`), danger: s === 'LOST', separated: s === 'LOST',
      onSelect: () => (s === 'LOST' ? setLosing(true) : setTo(s)) })),
  ];
  const activities = [...l.activities].sort((a, b) => (b.doneAt ?? b.dueAt ?? b.createdAt).localeCompare(a.doneAt ?? a.dueAt ?? a.createdAt));
  const lastContact = l.activities.filter((a) => a.doneAt).map((a) => a.doneAt!).sort().at(-1) ?? null;
  const nextTask = l.activities.filter((a) => !a.doneAt && a.dueAt).map((a) => a.dueAt!).sort()[0] ?? null;
  const pendingFirst = !l.firstContactedAt && !!l.firstContactDueAt;
  return (
    <div className="flex flex-col gap-5" data-testid="lead-drawer">
      <div className="flex items-start gap-3">
        <Avatar name={l.fullName} size="lg" />
        <div className="min-w-0 flex-1">
          <div className="text-title font-semibold text-ink">{l.fullName}</div>
          <div className="mt-0.5 flex flex-wrap items-center gap-2 text-caption text-ink-muted">
            <span className="num">{l.leadCode}</span><CrmStatus status={l.status} t={t} />
            {l.score != null && <span className="num rounded-full bg-primary-soft px-2 py-0.5 font-medium text-primary">{t('crm.leadWs.scoreN', { n: l.score })}</span>}
          </div>
        </div>
        <Link to={`/app/leads/${l.id}`} className="inline-flex shrink-0 items-center gap-1 text-caption font-medium text-link hover:underline">
          {t('crm.leadWs.drawer.openPage')}<ExternalLink className="h-3.5 w-3.5" aria-hidden />
        </Link>
      </div>

      {open && (assignToMe || next.includes('QUALIFIED') || (canConvert && l.status === 'QUALIFIED') || more.length > 0) && (
        <div className="flex flex-wrap gap-2">
          {assignToMe && (
            <Button size="sm" loading={assign.isPending} onClick={() => assign.mutate({ assignedUserId: me.userId, rowVersion: l.rowVersion })}>{t('crm.lead.assignToMe')}</Button>
          )}
          {next.includes('QUALIFIED') && <Button size="sm" variant="primary" onClick={() => setTo('QUALIFIED')}>{t('crm.lead.to.QUALIFIED')}</Button>}
          {canConvert && l.status === 'QUALIFIED' && <Button size="sm" variant="primary" onClick={() => setConverting(true)}>{t('crm.lead.convert')}</Button>}
          {more.length > 0 && <OverflowMenu items={more} label={t('crm.lead.actions')} />}
        </div>
      )}
      {(l.status === 'LOST' || l.status === 'UNQUALIFIED') && !(canUpdate && canReopen) && (
        <p className="text-caption text-ink-muted">{t('crm.lost.reopenNoPermission')}</p>
      )}
      {assign.isError && <ErrorState error={assign.error} />}

      <section>
        <h3 className="mb-2 text-caption font-semibold uppercase tracking-wide text-ink-subtle">{t('crm.leadWs.drawer.contact')}</h3>
        <dl className="grid grid-cols-[minmax(0,9rem)_minmax(0,1fr)] gap-x-4 gap-y-2 text-sm">
          <Row label={t('crm.customer.phone')}><span className="num">{l.phoneMasked ?? '—'}</span></Row>
          <Row label={t('crm.customer.email')}><span className="num">{l.emailMasked ?? '—'}</span></Row>
          {l.note && <Row label={t('crm.lead.note')}><span className="whitespace-pre-wrap">{l.note}</span></Row>}
        </dl>
      </section>

      <section>
        <h3 className="mb-2 text-caption font-semibold uppercase tracking-wide text-ink-subtle">{t('crm.leadWs.drawer.business')}</h3>
        <dl className="grid grid-cols-[minmax(0,9rem)_minmax(0,1fr)] gap-x-4 gap-y-2 text-sm">
          <Row label={t('crm.lead.source')}>{catalogueLabel(sources.data, l.sourceChannel)}{l.externalSource ? ` · ${l.externalSource}` : ''}</Row>
          <Row label={t('crm.leadWs.col.campaign')}>
            {l.campaignId ? (campaign ? `${campaign.campaignCode} · ${campaign.campaignName}` : `#${l.campaignId}`) : t('crm.lead.noCampaign')}
          </Row>
          <Row label={t('crm.lead.project')}>{l.projectId ? (project ? `${project.projectCode} · ${project.projectName}` : `#${l.projectId}`) : t('crm.lead.noProject')}</Row>
          <Row label={t('crm.lead.assigned')}>{assignedName ?? t('crm.lead.kpiUnassigned')}</Row>
          {l.priority && <Row label={t('crm.lead.priority')}>{t(`crm.lead.priorities.${l.priority}`)}</Row>}
          <Row label={t('crm.leadWs.col.created')}><span className="num">{formatDateTime(l.createdAt)}</span></Row>
          <Row label={t('crm.lead.firstContactDue')} tone={l.isOverdue ? 'danger' : undefined}>
            <span className="num">{l.firstContactDueAt ? formatDateTime(l.firstContactDueAt) : t('crm.lead.noSla')}</span>
            {l.isOverdue && <span> · {t('crm.lead.overdue')}</span>}
            {!pendingFirst && l.firstContactedAt && <span className="text-ink-muted"> · {t('crm.leadWs.drawer.contactedAt', { date: formatDateTime(l.firstContactedAt) })}</span>}
          </Row>
          <Row label={t('crm.leadWs.col.lastContact')}><span className="num">{lastContact ? formatDateTime(lastContact) : '—'}</span></Row>
          <Row label={t('crm.leadWs.col.nextTask')}><span className="num">{nextTask ? formatDateTime(nextTask) : '—'}</span></Row>
          {l.lostReasonCode && <Row label={t('crm.lost.reason')}>{lostReasonLabel(lostReasons.data, l.lostReasonCode)}</Row>}
          {l.unqualifiedReasonCode && <Row label={t('crm.lead.unqualifiedReason')}>{catalogueLabel(unqualifiedReasons.data, l.unqualifiedReasonCode)}</Row>}
          {l.statusReason && <Row label={t('crm.lead.reason')}>{l.statusReason}</Row>}
          {!!l.reopenCount && <Row label={t('crm.lead.reopenCount')}><span className="num">{l.reopenCount}</span></Row>}
          {l.customerId && <Row label={t('crm.lead.customer')}><Link className="num text-link underline" to={`/app/customers/${l.customerId}`}>#{l.customerId}</Link></Row>}
          {l.duplicateOfLeadId && <Row label={t('crm.lead.duplicateOf')}><Link className="num text-link underline" to={`/app/leads/${l.duplicateOfLeadId}`}>#{l.duplicateOfLeadId}</Link></Row>}
        </dl>
      </section>

      <section>
        <div className="mb-2 flex items-center justify-between gap-2">
          <h3 className="text-caption font-semibold uppercase tracking-wide text-ink-subtle">{t('crm.leadWs.drawer.history')} · {l.activities.length}</h3>
          {canActivity && open && <AddInDialog label={t('crm.activity.add')}>{(done) => <ActivityForm leadId={l.id} onDone={done} />}</AddInDialog>}
        </div>
        {activities.length === 0 ? <EmptyState size="sm">{t('crm.activity.empty')}</EmptyState> : (
          <Timeline label={t('crm.leadWs.drawer.history')} items={activities.map((a) => ({
            key: a.id, title: a.subject, note: a.content ?? undefined,
            meta: [catalogueLabel(activityTypes.data, a.activityType),
              a.doneAt ? formatDateTime(a.doneAt) : a.dueAt ? t('crm.c360.dueOn', { date: formatDateTime(a.dueAt) }) : t('crm.activity.pending'),
              names.data?.[a.ownerUserId]].filter(Boolean).join(' · '),
            tone: a.doneAt ? 'success' as const : 'warning' as const,
          }))} />
        )}
      </section>

      {to && <StatusDialog lead={l} to={to} onClose={() => setTo(null)} />}
      {losing && <LeadLostDialog lead={l} onClose={() => setLosing(false)} />}
      {reopening && <LeadReopenDialog lead={l} onClose={() => setReopening(false)} />}
      {reassigning && <ReassignLeadDialog lead={l} currentName={assignedName} onClose={() => setReassigning(false)} />}
      {converting && <ConvertDialog lead={l} onClose={() => setConverting(false)} />}
    </div>
  );
}
