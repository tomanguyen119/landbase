import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { CircleCheck, Clock } from 'lucide-react';
import {
  Badge, Button, Card, Checkbox, Dialog, EmptyState, ErrorState, Input, Loading, PageHeader, SegmentedControl, cx, useToast,
} from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CustomerPicker } from '../../../platform/pickers';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { CONSENT_CHANNELS, LEAD_NEXT, useAssignLead, useCloseLeadLost, useConvertLead, useCreateActivity, useLead, useLeadStatus, useReopenLead, type Lead } from '../api';
import { LostDialog, ReopenDialog, lostReasonLabel } from './closeAndTags';
import { CrmStatus, Select, duplicateCandidates, splitCodes } from './shared';
import { ContactCard } from '../components/ContactCard';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { ReassignLeadDialog } from './ReassignLeadDialog';

function StatusDialog({ lead, to, onClose }: { lead: Lead; to: string; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useLeadStatus(lead.id);
  const [reason, setReason] = useState('');
  const [code, setCode] = useState('');
  // ADR-096 (BQ-180): unqualified needs a reason from the tenant list; the free text is an optional note.
  const needsCode = to === 'UNQUALIFIED';
  return (
    <Dialog open title={t(`crm.lead.to.${to}`)} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ status: to, reason: reason.trim() || null, unqualifiedReasonCode: needsCode ? code : null, rowVersion: lead.rowVersion }, { onSuccess: onClose });
      }}>
        {needsCode && <CatalogueSelect typeCode={CATALOGUES.unqualifiedReason} label={t('crm.lead.unqualifiedReason')} value={code} onChange={setCode}
          allowEmpty={t('crm.lead.unqualifiedReasonPick')} required />}
        <Input label={needsCode ? t('crm.lost.note') : t('crm.lead.reason')} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={needsCode && !code}>{t('app.confirm')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** ADR-088: lost needs a reason from the tenant list CRM_LOST_REASON (+ optional note). */
function LeadLostDialog({ lead, onClose }: { lead: Lead; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useCloseLeadLost(lead.id);
  return (
    <LostDialog title={t('crm.lead.to.LOST')} pending={m.isPending} error={m.isError ? m.error : null} onClose={onClose}
      onSubmit={(v) => m.mutate({ ...v, rowVersion: lead.rowVersion }, { onSuccess: onClose })} />
  );
}

function LeadReopenDialog({ lead, onClose }: { lead: Lead; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useReopenLead(lead.id);
  return (
    <ReopenDialog title={t('crm.lost.reopenLead')} hint={t('crm.lost.reopenLeadHint')} reasonRequired pending={m.isPending}
      error={m.isError ? m.error : null} onClose={onClose} onSubmit={(reason) => m.mutate({ reason, rowVersion: lead.rowVersion }, { onSuccess: onClose })} />
  );
}

/** QUALIFIED → CONVERTED: an existing customer (by id) or a new one from the lead's name and contacts, with the required consents. */
function ConvertDialog({ lead, onClose }: { lead: Lead; onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const m = useConvertLead(lead.id);
  const [mode, setMode] = useState<'new' | 'existing'>('new');
  const [f, setF] = useState({ customerId: '', fullName: lead.fullName, purposes: '', policyVersion: '', channel: 'PAPER', expectedValue: '' });
  const [confirm, setConfirm] = useState(false);
  const candidates = duplicateCandidates(m.error);
  return (
    <Dialog open title={t('crm.lead.convert')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        const expectedValue = f.expectedValue ? Number(f.expectedValue) : null;
        m.mutate(mode === 'existing'
          ? { customerId: Number(f.customerId), expectedValue, rowVersion: lead.rowVersion }
          : {
              customer: {
                customerType: 'INDIVIDUAL', fullName: f.fullName.trim(), confirmNotDuplicate: confirm,
                consents: splitCodes(f.purposes).map((p) => ({ purposeCode: p, policyVersion: f.policyVersion.trim(), granted: true, channel: f.channel })),
              },
              expectedValue, rowVersion: lead.rowVersion,
            },
          { onSuccess: (r) => navigate(`/app/customers/${r.customerId}`) });
      }}>
        <SegmentedControl label={t('crm.lead.convert')} value={mode} onChange={setMode} fullWidth
          options={[{ value: 'new', label: t('crm.lead.newCustomer') }, { value: 'existing', label: t('crm.lead.existingCustomer') }]} />
        {mode === 'existing' ? (
          <CustomerPicker label={t('pickers.label.customer')} value={f.customerId ? Number(f.customerId) : null}
            onChange={(v) => setF({ ...f, customerId: v === null ? '' : String(v) })} required />
        ) : (
          <>
            <Input label={t('crm.customer.fullName')} value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} required />
            <p className="text-caption text-ink-muted">{t('crm.lead.contactsFromLead')}</p>
            <Input label={t('crm.consent.purposes')} value={f.purposes} onChange={(e) => setF({ ...f, purposes: e.target.value })} placeholder="CONTRACT" />
            <Input label={t('crm.consent.policyVersion')} value={f.policyVersion} onChange={(e) => setF({ ...f, policyVersion: e.target.value })} />
            <Select label={t('crm.consent.channel')} value={f.channel} onChange={(v) => setF({ ...f, channel: v })} options={CONSENT_CHANNELS} t={t} prefix="crm.consentChannel" />
          </>
        )}
        {lead.projectId && (
          <Input label={t('crm.lead.expectedValue')} numeric value={f.expectedValue} onChange={(e) => setF({ ...f, expectedValue: e.target.value })} inputMode="numeric" />
        )}
        {m.isError && <ErrorState error={m.error} />}
        {candidates && candidates.length > 0 && mode === 'new' && (
          <Checkbox checked={confirm} onChange={(e) => setConfirm(e.target.checked)}
            label={`${t('crm.duplicate.confirmDifferent')} (${candidates.map((c) => `#${c}`).join(', ')})`} />
        )}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('crm.lead.convert')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function ActivityForm({ leadId }: { leadId: number }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useCreateActivity();
  const [type, setType] = useState('CALL');
  const [subject, setSubject] = useState('');
  const [done, setDone] = useState(true);
  const [outcome, setOutcome] = useState('');
  return (
    <form className="mt-4 flex flex-wrap items-end gap-2 border-t border-line pt-4" onSubmit={(e) => {
      e.preventDefault();
      m.mutate({ leadId, activityType: type, subject: subject.trim(), done, outcomeCode: done && outcome ? outcome : undefined },
        { onSuccess: () => { setSubject(''); setOutcome(''); toast.show({ tone: 'success', title: t('crm.activity.added') }); } });
    }}>
      <CatalogueSelect typeCode={CATALOGUES.activityType} label={t('crm.activity.type')} value={type} onChange={setType} required />
      <Input label={t('crm.activity.subject')} className="w-full sm:w-72" value={subject} onChange={(e) => setSubject(e.target.value)} required maxLength={255} />
      <Checkbox className="pb-2" label={t('crm.activity.done')} checked={done} onChange={(e) => setDone(e.target.checked)} />
      {done && <CatalogueSelect typeCode={CATALOGUES.activityOutcome} label={t('catalogues.outcome')} value={outcome} onChange={setOutcome} allowEmpty="—" />}
      <Button type="submit" loading={m.isPending} disabled={!subject.trim()}>{t('crm.activity.add')}</Button>
      {m.isError && <div className="w-full"><ErrorState error={m.error} /></div>}
    </form>
  );
}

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
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const l = q.data;
  const open = !['CONVERTED', 'DUPLICATE'].includes(l.status);
  return (
    <>
      <PageHeader title={`${l.leadCode} · ${l.fullName}`} description={t('crm.lead.detailHint')} />
      <AiContextActions entity={{ type: 'crm.Lead', id, label: `${l.leadCode} – ${l.fullName}` }} />
      <ContactCard className="mb-4" name={l.fullName} subtitle={<span className="num">{l.leadCode}</span>}
        badges={<><CrmStatus status={l.status} t={t} />{l.isOverdue && <Badge tone="danger">{t('crm.lead.overdue')}</Badge>}</>}
        lines={[
          { key: 'phone', label: t('crm.customer.phone'), value: <span className="num">{l.phoneMasked ?? '—'}</span> },
          { key: 'email', label: t('crm.customer.email'), value: <span className="num">{l.emailMasked ?? '—'}</span> },
          { key: 'source', label: t('crm.lead.source'), value: catalogueLabel(sources.data, l.sourceChannel) },
          { key: 'assigned', label: t('crm.lead.assigned'), value: l.assignedUserId ? names.data?.[l.assignedUserId] ?? `#${l.assignedUserId}` : '—' },
        ]} />
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('crm.lead.info')}>
          <dl className="grid grid-cols-[minmax(0,10rem)_minmax(0,1fr)] gap-x-4 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('crm.lead.firstContactDue')}</dt>
            <dd className={cx('num', l.isOverdue && 'font-medium text-danger')}>{l.firstContactDueAt ? formatDateTime(l.firstContactDueAt) : t('crm.lead.noSla')}</dd>
            <dt className="text-ink-muted">{t('crm.lead.firstContacted')}</dt><dd className="num">{l.firstContactedAt ? formatDateTime(l.firstContactedAt) : '—'}</dd>
            {l.lostReasonCode && (<><dt className="text-ink-muted">{t('crm.lost.reason')}</dt><dd>{lostReasonLabel(lostReasons.data, l.lostReasonCode)}</dd></>)}
            {l.unqualifiedReasonCode && (<><dt className="text-ink-muted">{t('crm.lead.unqualifiedReason')}</dt><dd>{catalogueLabel(unqualifiedReasons.data, l.unqualifiedReasonCode)}</dd></>)}
            {!!l.reopenCount && (<><dt className="text-ink-muted">{t('crm.lead.reopenCount')}</dt><dd className={cx('num', l.reopenCount > 2 && 'font-medium text-danger')}>{l.reopenCount}</dd></>)}
            {l.priority && (<><dt className="text-ink-muted">{t('crm.lead.priority')}</dt><dd>{t(`crm.lead.priorities.${l.priority}`)}</dd></>)}
            {l.statusReason && (<><dt className="text-ink-muted">{l.lostReasonCode || l.unqualifiedReasonCode ? t('crm.lost.note') : t('crm.lead.reason')}</dt><dd>{l.statusReason}</dd></>)}
            {l.customerId && (<><dt className="text-ink-muted">{t('crm.lead.customer')}</dt><dd><Link className="num text-primary underline" to={`/app/customers/${l.customerId}`}>#{l.customerId}</Link></dd></>)}
            {l.duplicateOfLeadId && (<><dt className="text-ink-muted">{t('crm.lead.duplicateOf')}</dt><dd><Link className="num text-primary underline" to={`/app/leads/${l.duplicateOfLeadId}`}>#{l.duplicateOfLeadId}</Link></dd></>)}
            {l.note && (<><dt className="text-ink-muted">{t('crm.lead.note')}</dt><dd className="whitespace-pre-wrap">{l.note}</dd></>)}
          </dl>
        </Card>
        <Card title={t('crm.lead.actions')}>
          {!open ? <EmptyState size="sm">{t('crm.lead.closed')}</EmptyState> : (
            <div className="flex flex-wrap gap-2">
              {canAssign && me && l.assignedUserId !== me.userId && (
                <Button loading={assign.isPending} onClick={() => assign.mutate({ assignedUserId: me.userId, rowVersion: l.rowVersion })}>{t('crm.lead.assignToMe')}</Button>
              )}
              {canAssign && <Button onClick={() => setReassigning(true)}>{t('bizGaps.lead.reassign')}</Button>}
              {canUpdate && l.status !== 'LOST' && (LEAD_NEXT[l.status] ?? []).map((s) => (
                <Button key={s} variant={s === 'LOST' ? 'danger' : 'secondary'} onClick={() => (s === 'LOST' ? setLosing(true) : setTo(s))}>{t(`crm.lead.to.${s}`)}</Button>
              ))}
              {canUpdate && canReopen && (l.status === 'LOST' || l.status === 'UNQUALIFIED') && <Button onClick={() => setReopening(true)}>{t('crm.lost.reopen')}</Button>}
              {canConvert && l.status === 'QUALIFIED' && <Button variant="primary" onClick={() => setConverting(true)}>{t('crm.lead.convert')}</Button>}
            </div>
          )}
          {l.status === 'NEW' && <p className="mt-3 text-caption text-ink-muted">{t('crm.lead.newHint')}</p>}
          {(l.status === 'LOST' || l.status === 'UNQUALIFIED') && !(canUpdate && canReopen) && <p className="mt-3 text-caption text-ink-muted">{t('crm.lost.reopenNoPermission')}</p>}
          {assign.isError && <ErrorState error={assign.error} />}
        </Card>
        <Card title={t('crm.activity.title')} className="lg:col-span-2">
          {l.activities.length === 0 ? <EmptyState size="sm">{t('crm.activity.empty')}</EmptyState> : (
            <ol className="flex flex-col divide-y divide-line text-sm">
              {l.activities.map((a) => (
                <li key={a.id} className="flex flex-wrap items-center gap-3 py-2">
                  <span aria-hidden className={cx('flex h-7 w-7 shrink-0 items-center justify-center rounded-full', a.doneAt ? 'bg-success-soft text-success-fg' : 'bg-surface-2 text-ink-muted')}>
                    {a.doneAt ? <CircleCheck className="h-4 w-4" /> : <Clock className="h-4 w-4" />}
                  </span>
                  <span className="w-28 text-ink-muted">{catalogueLabel(activityTypes.data, a.activityType)}</span>
                  <span className="min-w-0 flex-1 text-ink">{a.subject}</span>
                  <span className="num text-caption text-ink-muted">{a.doneAt ? formatDateTime(a.doneAt) : t('crm.activity.pending')}</span>
                </li>
              ))}
            </ol>
          )}
          {canActivity && open && <ActivityForm leadId={l.id} />}
        </Card>
        <CustomFieldsSection entityType="LEAD" entityId={l.id} className="lg:col-span-2" />
      </div>
      {to && <StatusDialog lead={l} to={to} onClose={() => setTo(null)} />}
      {losing && <LeadLostDialog lead={l} onClose={() => setLosing(false)} />}
      {reopening && <LeadReopenDialog lead={l} onClose={() => setReopening(false)} />}
      {reassigning && <ReassignLeadDialog lead={l} currentName={l.assignedUserId ? names.data?.[l.assignedUserId] ?? `#${l.assignedUserId}` : null}
        onClose={() => setReassigning(false)} />}
      {converting && <ConvertDialog lead={l} onClose={() => setConverting(false)} />}
    </>
  );
}
