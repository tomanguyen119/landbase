import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { Button, Checkbox, Dialog, ErrorState, Input, SegmentedControl, useToast } from '../../../design-system';
import { CustomerPicker } from '../../../platform/pickers';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES } from '../../../platform/catalogue/catalogue';
import { CONSENT_CHANNELS, useCloseLeadLost, useConvertLead, useCreateActivity, useLeadStatus, useReopenLead, type Lead } from '../api';
import { LostDialog, ReopenDialog } from './closeAndTags';
import { Select, duplicateCandidates, splitCodes } from './shared';

/** Lead commands as dialogs (moved out of LeadDetailPage, lead workspace 2026-12): shared by the detail page, the drawer and the Kanban board. */
export function StatusDialog({ lead, to, onClose }: { lead: Lead; to: string; onClose: () => void }) {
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
export function LeadLostDialog({ lead, onClose }: { lead: Lead; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useCloseLeadLost(lead.id);
  return (
    <LostDialog title={t('crm.lead.to.LOST')} pending={m.isPending} error={m.isError ? m.error : null} onClose={onClose}
      onSubmit={(v) => m.mutate({ ...v, rowVersion: lead.rowVersion }, { onSuccess: onClose })} />
  );
}

export function LeadReopenDialog({ lead, onClose }: { lead: Lead; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useReopenLead(lead.id);
  return (
    <ReopenDialog title={t('crm.lost.reopenLead')} hint={t('crm.lost.reopenLeadHint')} reasonRequired pending={m.isPending}
      error={m.isError ? m.error : null} onClose={onClose} onSubmit={(reason) => m.mutate({ reason, rowVersion: lead.rowVersion }, { onSuccess: onClose })} />
  );
}

/** QUALIFIED → CONVERTED: an existing customer (by id) or a new one from the lead's name and contacts, with the required consents. */
export function ConvertDialog({ lead, onClose }: { lead: Lead; onClose: () => void }) {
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

/** New activity, in a dialog opened from the care timeline (ui-polish 2026-12); `onDone` closes it after a save or cancel. */
export function ActivityForm({ leadId, onDone }: { leadId: number; onDone: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useCreateActivity();
  const [type, setType] = useState('CALL');
  const [subject, setSubject] = useState('');
  const [done, setDone] = useState(true);
  const [outcome, setOutcome] = useState('');
  return (
    <form className="flex flex-col gap-3" onSubmit={(e) => {
      e.preventDefault();
      m.mutate({ leadId, activityType: type, subject: subject.trim(), done, outcomeCode: done && outcome ? outcome : undefined },
        { onSuccess: () => { setSubject(''); setOutcome(''); toast.show({ tone: 'success', title: t('crm.activity.added') }); onDone(); } });
    }}>
      <CatalogueSelect typeCode={CATALOGUES.activityType} label={t('crm.activity.type')} value={type} onChange={setType} required />
      <Input label={t('crm.activity.subject')} value={subject} onChange={(e) => setSubject(e.target.value)} required maxLength={255} />
      <Checkbox label={t('crm.activity.done')} checked={done} onChange={(e) => setDone(e.target.checked)} />
      {done && <CatalogueSelect typeCode={CATALOGUES.activityOutcome} label={t('catalogues.outcome')} value={outcome} onChange={setOutcome} allowEmpty="—" />}
      {m.isError && <ErrorState error={m.error} />}
      <div className="flex flex-wrap justify-end gap-2">
        <Button type="button" onClick={onDone}>{t('app.cancel')}</Button>
        <Button type="submit" variant="primary" loading={m.isPending} disabled={!subject.trim()}>{t('crm.activity.add')}</Button>
      </div>
    </form>
  );
}

