import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Dialog, ErrorState, Input, Select, controlCls, useToast } from '../../../design-system';
import { UserPicker } from '../../../domain-ui/UserPicker';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  MANUAL_STAGES, useAddOpportunityInterest, useChangeOpportunityStage, useCreateOpportunity, useOpportunityInterests, useProjectOptions,
  useRemoveOpportunityInterest, useSetCustomerOwner, type Customer, type Opportunity,
} from '../api';
import { ownerChange, protectionState } from './opportunityRules';

/** ADR-116: a new opportunity for this customer (repeat purchase, another project). The customer's earlier deals are not touched. */
export function CreateOpportunityDialog({ customerId, onClose }: { customerId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const projects = useProjectOptions();
  const m = useCreateOpportunity();
  const [projectId, setProjectId] = useState('');
  const [value, setValue] = useState('');
  return (
    <Dialog open title={t('audit05.opportunity.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (!projectId) return;
        m.mutate({ customerId, projectId: Number(projectId), expectedValue: value ? Number(value) : null }, {
          onSuccess: (o) => { toast.show({ tone: 'success', title: t('audit05.opportunity.created', { code: o.opportunityCode }) }); onClose(); },
        });
      }}>
        <Select label={t('audit05.opportunity.project')} value={projectId} onChange={(e) => setProjectId(e.target.value)} placeholder={t('audit05.opportunity.pickProject')}
          options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
        <Input label={t('audit05.opportunity.expectedValue')} type="number" min={0} value={value} onChange={(e) => setValue(e.target.value)} />
        <p className="text-caption text-ink-muted">{t('audit05.opportunity.createHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!projectId}>{t('audit05.opportunity.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** ADR-116: move an open opportunity between pre-deal stages; HOLD / DEPOSIT come from the sales deal (the server refuses while it is active). */
export function OpportunityStagePicker({ o }: { o: Opportunity }) {
  const { t } = useTranslation();
  const canManage = useCan('crm.opportunity.manage');
  const m = useChangeOpportunityStage();
  if (!canManage || o.stage === 'WON' || o.stage === 'LOST') return null;
  return (
    <span className="flex flex-col items-end gap-1">
      <select aria-label={t('audit05.opportunity.moveStage')} className={controlCls} value="" disabled={m.isPending}
        onChange={(e) => { if (e.target.value) m.mutate({ id: o.id, stage: e.target.value, rowVersion: o.rowVersion }); }}>
        <option value="">{t('audit05.opportunity.moveStage')}</option>
        {MANUAL_STAGES.filter((s) => s !== o.stage).map((s) => <option key={s} value={s}>{t(`crm.opportunity.stages.${s}`, { defaultValue: s })}</option>)}
      </select>
      {m.isError && <ErrorState error={m.error} />}
    </span>
  );
}

/** ADR-116: the shortlist of units the customer considers in this opportunity – not a reservation. */
export function OpportunityShortlist({ o }: { o: Opportunity }) {
  const { t } = useTranslation();
  const canManage = useCan('crm.opportunity.manage');
  const q = useOpportunityInterests(o.id, true);
  const add = useAddOpportunityInterest(o.id);
  const remove = useRemoveOpportunityInterest(o.id);
  const [propertyId, setPropertyId] = useState('');
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap gap-1.5">
        {(q.data ?? []).map((i) => (
          <Badge key={i.id} tone={i.salesStatus === 'AVAILABLE' ? 'info' : 'neutral'}>
            <span className="num">{i.propertyCode ?? i.propertyId}</span> · {t(`audit05.interest.levels.${i.interestLevel}`, { defaultValue: i.interestLevel })}
            {canManage && o.stage !== 'WON' && o.stage !== 'LOST' && (
              <button type="button" className="ml-1 text-ink-muted" aria-label={t('audit05.interest.remove')} onClick={() => remove.mutate(i.id)}>×</button>
            )}
          </Badge>
        ))}
        {q.data?.length === 0 && <span className="text-caption text-ink-muted">{t('audit05.interest.empty')}</span>}
      </div>
      {canManage && o.stage !== 'WON' && o.stage !== 'LOST' && (
        <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => {
          e.preventDefault();
          if (propertyId) add.mutate({ propertyId: Number(propertyId) }, { onSuccess: () => setPropertyId('') });
        }}>
          <Input label={t('audit05.interest.propertyId')} type="number" min={1} value={propertyId} onChange={(e) => setPropertyId(e.target.value)} />
          <Button type="submit" size="sm" loading={add.isPending} disabled={!propertyId}>{t('audit05.interest.add')}</Button>
        </form>
      )}
      {(add.isError || remove.isError) && <ErrorState error={add.error ?? remove.error} />}
    </div>
  );
}

/** ADR-116: who owns the customer (sales person, agency, protection). Changing it needs crm.customer.reassign and a reason (audited). */
export function CustomerOwnerCard({ customer }: { customer: Customer }) {
  const { t } = useTranslation();
  const canReassign = useCan('crm.customer.reassign');
  const [open, setOpen] = useState(false);
  const state = protectionState(customer.protectedUntil ?? null, new Date());
  return (
    <Card title={t('audit05.owner.title')} actions={canReassign ? <Button size="sm" onClick={() => setOpen(true)}>{t('audit05.owner.change')}</Button> : undefined}>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt className="text-ink-muted">{t('audit05.owner.user')}</dt><dd className="num">{customer.ownerUserId ?? '—'}</dd>
        <dt className="text-ink-muted">{t('audit05.owner.agency')}</dt><dd className="num">{customer.ownerAgencyPartnerId ?? '—'}</dd>
        <dt className="text-ink-muted">{t('audit05.owner.protection')}</dt>
        <dd>{state === 'PROTECTED' ? t('audit05.owner.protectedUntil', { at: formatDateTime(customer.protectedUntil!) }) : t('audit05.owner.notProtected')}</dd>
      </dl>
      {open && <OwnerDialog customer={customer} onClose={() => setOpen(false)} />}
    </Card>
  );
}

function OwnerDialog({ customer, onClose }: { customer: Customer; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSetCustomerOwner(customer.id);
  const [userId, setUserId] = useState<number | null>(customer.ownerUserId);
  const [agency, setAgency] = useState(customer.ownerAgencyPartnerId ? String(customer.ownerAgencyPartnerId) : '');
  const [until, setUntil] = useState('');
  const [reason, setReason] = useState('');
  const body = ownerChange({ userId, agency, until, reason, rowVersion: customer.rowVersion });
  return (
    <Dialog open title={t('audit05.owner.change')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); if (body) m.mutate(body, { onSuccess: onClose }); }}>
        <div className="flex flex-col gap-1 text-sm font-medium">
          <span>{t('audit05.owner.user')}</span>
          <UserPicker value={userId} onChange={setUserId} className={controlCls} label={t('audit05.owner.user')} />
        </div>
        <Input label={t('audit05.owner.agencyId')} type="number" min={1} value={agency} onChange={(e) => setAgency(e.target.value)} />
        <Input label={t('audit05.owner.protectUntil')} type="date" value={until} onChange={(e) => setUntil(e.target.value)} />
        <Input label={t('audit05.owner.reason')} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} required />
        <p className="text-caption text-ink-muted">{t('audit05.owner.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!body}>{t('audit05.owner.confirm')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
