import { Ban, CalendarDays, Eye, EyeOff, Flag, Mail, Phone, UserRound } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import {
  AddInDialog, Badge, Button, Card, Checkbox, ContactCard, DataTable, DatePicker, Dialog, EmptyState, ErrorState, IconButton, Input, Loading, MobileCardList,
  PageHeader, Select as DsSelect, Tabs, useToast, type ContactLine, type DataColumn,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { PortalAccountButton } from '../../../domain-ui/PortalAccountButton';
import { useCan } from '../../../platform/permissions/useCan';
import {
  CONSENT_CHANNELS, useAddContact, useAddIdentity, useOpportunities, useConsents, useConsentPurposes, useCustomer, useDeactivateContact, useGrantConsent, useReveal, useWithdrawConsent,
  OPEN_STAGES, useCloseOpportunity, useReopenOpportunity, type Consent, type ContactPoint, type Opportunity, type RevealKind,
} from '../api';
import { CrmStatus, Select, duplicateCandidates } from './shared';
import { CustomerRelations } from './CustomerRelations';
import { CustomerActivitiesCard, CustomerContractsCard, CustomerDealsCard, CustomerDocumentsCard, CustomerKeyFigures, useCustomer360 } from './Customer360';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { CATALOGUES, useCatalogue } from '../../../platform/catalogue/catalogue';
import { CustomerTagEditor, LostDialog, ReopenDialog, lostReasonLabel } from './closeAndTags';
import { AiAskButtons, AiContextActions } from '../../../domain-ui/AiContextActions';
import { CreateOpportunityDialog, CustomerOwnerCard, OpportunityShortlist, OpportunityStagePicker } from './OpportunityTools';

const HIDE_AFTER_MS = 60_000;
const WITHDRAW_CHANNELS = ['HOTLINE', 'EMAIL', 'PAPER', 'APP', 'OTHER'] as const;
type RevealTarget = { kind: RevealKind; id: number | null; label: string };
const keyOf = (kind: RevealKind, id: number | null) => `${kind}:${id ?? ''}`;

/** Asks for the reason (audited as PII_REVEAL); identity data asks for step-up through the http client. */
function RevealDialog({ customerId, target, onRevealed, onClose }: {
  customerId: number; target: RevealTarget; onRevealed: (values: Record<string, string>) => void; onClose: () => void;
}) {
  const { t } = useTranslation();
  const m = useReveal(customerId);
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('crm.reveal.title')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          m.mutate({ items: [{ kind: target.kind, id: target.id }], reason: reason.trim() }, {
            onSuccess: (r) => {
              onRevealed(Object.fromEntries(r.items.map((i) => [keyOf(i.kind, i.id), i.value])));
              onClose();
            },
          });
        }}
      >
        <p className="text-body text-ink">{target.label}</p>
        <p className="rounded-md bg-warning-soft px-3 py-2 text-caption text-warning-fg">{t('crm.reveal.notice')}</p>
        <Input label={t('crm.reveal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} required minLength={5} maxLength={1000} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('crm.reveal.show')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Add forms open in a dialog from the card header (ui-polish 2026-12), so the read view stays a read view; `onDone` closes it. */
function AddContactForm({ customerId, onDone }: { customerId: number; onDone: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useAddContact(customerId);
  const [channel, setChannel] = useState('PHONE');
  const [value, setValue] = useState('');
  const [confirm, setConfirm] = useState(false);
  const candidates = duplicateCandidates(m.error);
  return (
    <form
      className="flex flex-col gap-3"
      autoComplete="off"
      onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ channel, value: value.trim(), addressType: channel === 'ADDRESS' ? 'CONTACT' : null, confirmNotDuplicate: confirm }, {
          onSuccess: () => { setValue(''); setConfirm(false); toast.show({ tone: 'success', title: t('crm.contact.added') }); onDone(); },
        });
      }}
    >
      <Select label={t('crm.contact.channel')} value={channel} onChange={setChannel} options={['PHONE', 'EMAIL', 'ZALO', 'ADDRESS']} t={t} prefix="crm.channel" />
      <Input label={t('crm.contact.value')} value={value} onChange={(e) => setValue(e.target.value)} required autoFocus />
      {m.isError && (
        <div>
          <ErrorState error={m.error} />
          {candidates && candidates.length > 0 && (
            <Checkbox className="mt-2" checked={confirm} onChange={(e) => setConfirm(e.target.checked)}
              label={`${t('crm.duplicate.confirmDifferent')} (${candidates.map((c) => `#${c}`).join(', ')})`} />
          )}
        </div>
      )}
      <div className="flex flex-wrap justify-end gap-2">
        <Button type="button" onClick={onDone}>{t('app.cancel')}</Button>
        <Button type="submit" variant="primary" loading={m.isPending} disabled={!value.trim()}>{t('crm.contact.add')}</Button>
      </div>
    </form>
  );
}

function AddIdentityForm({ customerId, onDone }: { customerId: number; onDone: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useAddIdentity(customerId);
  const [f, setF] = useState({ idType: 'CCCD', idNumber: '', issuedDate: '', issuedPlace: '' });
  return (
    <form className="grid grid-cols-1 gap-3 sm:grid-cols-2" autoComplete="off" onSubmit={(e) => {
      e.preventDefault();
      m.mutate({ idType: f.idType, idNumber: f.idNumber.trim(), issuedDate: f.issuedDate || null, issuedPlace: f.issuedPlace.trim() || null, isPrimary: false },
        { onSuccess: () => { setF({ idType: 'CCCD', idNumber: '', issuedDate: '', issuedPlace: '' }); toast.show({ tone: 'success', title: t('crm.identity.added') }); onDone(); } });
    }}>
      <Select label={t('crm.customer.idType')} value={f.idType} onChange={(v) => setF({ ...f, idType: v })} options={['CCCD', 'PASSPORT', 'CMND', 'BUSINESS_REG', 'OTHER']} t={t} prefix="crm.idType" />
      <Input label={t('crm.customer.idNumber')} value={f.idNumber} onChange={(e) => setF({ ...f, idNumber: e.target.value })} required autoFocus />
      <DatePicker label={t('crm.customer.issued')} value={f.issuedDate} onChange={(v) => setF({ ...f, issuedDate: v })} hint="" />
      <Input label={t('crm.identity.place')} value={f.issuedPlace} onChange={(e) => setF({ ...f, issuedPlace: e.target.value })} />
      {m.isError && <div className="sm:col-span-2"><ErrorState error={m.error} /></div>}
      <div className="flex flex-wrap justify-end gap-2 sm:col-span-2">
        <Button type="button" onClick={onDone}>{t('app.cancel')}</Button>
        <Button type="submit" variant="primary" loading={m.isPending} disabled={!f.idNumber.trim()}>{t('crm.identity.add')}</Button>
      </div>
    </form>
  );
}

/** ADR-088: close an open opportunity as won / lost (lost needs a catalogue reason), reopen a closed one (own permission, reason required). */
function OpportunityActions({ o, onLost, onReopen }: { o: Opportunity; onLost: () => void; onReopen: () => void }) {
  const { t } = useTranslation();
  const canManage = useCan('crm.opportunity.manage');
  const canReopen = useCan('crm.opportunity.reopen');
  const close = useCloseOpportunity();
  if (OPEN_STAGES.includes(o.stage)) {
    if (!canManage) return null;
    return (
      <span className="flex flex-wrap justify-end gap-1">
        <Button size="sm" loading={close.isPending} onClick={() => close.mutate({ id: o.id, outcome: 'WON', rowVersion: o.rowVersion })}>{t('crm.opportunity.closeWon')}</Button>
        <Button variant="danger" size="sm" onClick={onLost}>{t('crm.opportunity.closeLost')}</Button>
        {close.isError && <ErrorState error={close.error} />}
      </span>
    );
  }
  return canReopen ? <Button size="sm" onClick={onReopen}>{t('crm.lost.reopen')}</Button> : null;
}

function OpportunitiesCard({ customerId }: { customerId: number }) {
  const { t } = useTranslation();
  const q = useOpportunities(customerId, true);
  const reasons = useCatalogue(CATALOGUES.lostReason);
  const close = useCloseOpportunity();
  const reopen = useReopenOpportunity();
  const [losing, setLosing] = useState<Opportunity | null>(null);
  const [reopening, setReopening] = useState<Opportunity | null>(null);
  // phones: one card per opportunity (code, stage · reason · date, value, its actions) instead of a cut-off table (ui-polish 2026-12)
  const narrow = useMediaQuery('(max-width: 767px)');
  const [creating, setCreating] = useState(false);
  const [shortlist, setShortlist] = useState<Opportunity | null>(null);
  const canManage = useCan('crm.opportunity.manage');
  const columns: DataColumn<Opportunity>[] = [
    { key: 'code', header: t('crm.opportunity.code'), cell: (o) => <span className="num">{o.opportunityCode}</span> },
    { key: 'stage', header: t('crm.opportunity.stage'), cell: (o) => (
      <span className="block min-w-0">
        <Badge tone={o.stage === 'WON' ? 'success' : o.stage === 'LOST' ? 'neutral' : 'info'}>{t(`crm.opportunity.stages.${o.stage}`, { defaultValue: o.stage })}</Badge>
        {o.lostReasonCode && <span className="mt-0.5 block text-caption text-ink-muted">{lostReasonLabel(reasons.data, o.lostReasonCode)}</span>}
        {o.closeNote && <span className="block text-caption text-ink-muted">{o.closeNote}</span>}
      </span>
    ) },
    { key: 'value', header: t('crm.opportunity.value'), numeric: true, cell: (o) => (o.expectedValue === null ? '—' : formatVnd(o.expectedValue)) },
    { key: 'close', header: t('crm.opportunity.close'), numeric: true,
      cell: (o) => (o.closedAt ? formatDate(o.closedAt) : o.expectedCloseDate ? formatDate(o.expectedCloseDate) : '—') },
    { key: 'createdAt', header: t('crm.createdAt'), numeric: true, cell: (o) => formatDate(o.createdAt) },
    { key: 'actions', header: <span className="sr-only">{t('crm.lead.actions')}</span>, align: 'right', cell: (o) => (
      <span className="flex flex-wrap items-center justify-end gap-1">
        <OpportunityStagePicker o={o} />
        <Button size="sm" onClick={() => setShortlist(o)}>{t('audit05.interest.title')}</Button>
        <OpportunityActions o={o} onLost={() => setLosing(o)} onReopen={() => setReopening(o)} />
        <AiAskButtons compact entity={{ type: 'crm.Opportunity', id: o.id, label: o.opportunityCode }} />
      </span>
    ) },
  ];
  return (<>
    <Card title={t('crm.opportunity.title')} padding="none"
      actions={canManage ? <Button size="sm" onClick={() => setCreating(true)}>{t('audit05.opportunity.create')}</Button> : undefined}>
      {q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div> : narrow ? (
        q.isPending ? <Loading /> : q.data.length === 0 ? <EmptyState size="sm">{t('app.none')}</EmptyState> : (
          <MobileCardList items={q.data.map((o) => ({
            key: o.id, title: o.opportunityCode,
            subtitle: [t(`crm.opportunity.stages.${o.stage}`, { defaultValue: o.stage }), o.lostReasonCode && lostReasonLabel(reasons.data, o.lostReasonCode),
              o.closedAt ? formatDate(o.closedAt) : o.expectedCloseDate ? formatDate(o.expectedCloseDate) : null].filter(Boolean).join(' · '),
            trailing: <span className="num text-sm font-medium">{o.expectedValue === null ? '—' : formatVnd(o.expectedValue)}</span>,
            detail: (
              <span className="flex flex-wrap items-center gap-2 [&>span]:justify-start">
                <OpportunityStagePicker o={o} />
                <Button size="sm" onClick={() => setShortlist(o)}>{t('audit05.interest.title')}</Button>
                <OpportunityActions o={o} onLost={() => setLosing(o)} onReopen={() => setReopening(o)} />
                <AiAskButtons compact entity={{ type: 'crm.Opportunity', id: o.id, label: o.opportunityCode }} />
              </span>
            ),
          }))} />
        )
      ) : (
        <DataTable caption={t('crm.opportunity.title')} columns={columns} rows={q.data ?? []} rowKey={(o) => o.id} loading={q.isPending} empty={t('app.none')} />
      )}
    </Card>
    {creating && <CreateOpportunityDialog customerId={customerId} onClose={() => setCreating(false)} />}
    {shortlist && (
      <Dialog open title={`${t('audit05.interest.title')} · ${shortlist.opportunityCode}`} onClose={() => setShortlist(null)}>
        <OpportunityShortlist o={shortlist} />
      </Dialog>
    )}
    {losing && (
      <LostDialog title={`${t('crm.opportunity.closeLost')} · ${losing.opportunityCode}`} pending={close.isPending} error={close.isError ? close.error : null}
        onClose={() => { close.reset(); setLosing(null); }}
        onSubmit={(v) => close.mutate({ id: losing.id, outcome: 'LOST', ...v, rowVersion: losing.rowVersion }, { onSuccess: () => setLosing(null) })} />
    )}
    {reopening && (
      <ReopenDialog title={`${t('crm.lost.reopen')} · ${reopening.opportunityCode}`} hint={t('crm.opportunity.reopenHint')} reasonRequired
        pending={reopen.isPending} error={reopen.isError ? reopen.error : null} onClose={() => { reopen.reset(); setReopening(null); }}
        onSubmit={(reason) => reopen.mutate({ id: reopening.id, reason: reason ?? '', rowVersion: reopening.rowVersion }, { onSuccess: () => setReopening(null) })} />
    )}
  </>);
}

function ConsentsCard({ customerId }: { customerId: number }) {
  const { t } = useTranslation();
  const toast = useToast();
  const canManage = useCan('crm.consent.manage');
  const q = useConsents(customerId, true);
  const purposes = useConsentPurposes(customerId, canManage);
  const grant = useGrantConsent(customerId);
  const withdraw = useWithdrawConsent();
  const [f, setF] = useState({ purposeCode: '', channel: 'PAPER' });
  const options = purposes.data?.purposes ?? [];
  const chosen = options.find((p) => p.code === f.purposeCode);
  const [withdrawing, setWithdrawing] = useState<number | null>(null);
  const [withdrawChannel, setWithdrawChannel] = useState('HOTLINE');
  const narrow = useMediaQuery('(max-width: 767px)');
  const columns: DataColumn<Consent>[] = [
    { key: 'purpose', header: t('crm.consent.purpose'), cell: (c) => (
      <span className="flex flex-wrap items-center gap-1.5">
        {c.purposeName ?? <span className="num">{c.purposeCode}</span>}
        {c.purposeName && <span className="num text-caption text-ink-muted">{c.purposeCode}</span>}
        {!c.granted && <Badge size="sm" tone="warning">{t('crm.consent.refused')}</Badge>}
        {c.withdrawnAt && <Badge size="sm">{t('crm.consent.withdrawnBadge')}</Badge>}
      </span>
    ) },
    { key: 'policy', header: t('crm.consent.policyVersion'), cell: (c) => <span className="num">{c.policyVersion}</span> },
    { key: 'granted', header: t('crm.consent.grantedAt'), cell: (c) => (
      <span><span className="num">{formatDateTime(c.grantedAt)}</span> · {t(`crm.consentChannel.${c.channel}`, { defaultValue: c.channel })}</span>
    ) },
    { key: 'withdrawn', header: t('crm.consent.withdrawnAt'), cell: (c) => (c.withdrawnAt ? <span><span className="num">{formatDateTime(c.withdrawnAt)}</span> · {c.withdrawnChannel}</span> : '—') },
    { key: 'actions', header: <span className="sr-only">{t('crm.lead.actions')}</span>, align: 'right', cell: (c) => (
      canManage && !c.withdrawnAt ? <Button size="sm" onClick={() => setWithdrawing(c.id)}>{t('crm.consent.withdraw')}</Button> : null
    ) },
  ];
  return (
    <Card title={t('crm.consent.title')} padding="none" actions={canManage && purposes.data?.configured && (
      // granting opens in a dialog from the card header (ui-polish 2026-12)
      <AddInDialog label={t('crm.consent.grant')}>{(done) => (
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (!chosen || !purposes.data.policyVersion) return;
            grant.mutate({ purposeCode: chosen.code, policyVersion: purposes.data.policyVersion, granted: true, channel: f.channel }, {
              onSuccess: () => { setF((s) => ({ ...s, purposeCode: '' })); toast.show({ tone: 'success', title: t('crm.consent.granted') }); done(); },
            });
          }}
        >
          <DsSelect label={t('crm.consent.purpose')} value={f.purposeCode} required onChange={(e) => setF({ ...f, purposeCode: e.target.value })}
            placeholder={t('crm.consent.choosePurpose')} options={options.map((p) => ({ value: p.code, label: `${p.name} (${p.code})` }))} />
          <Input label={t('crm.consent.policyVersion')} value={purposes.data.policyVersion ?? ''} readOnly />
          <Select label={t('crm.consent.channel')} value={f.channel} onChange={(v) => setF({ ...f, channel: v })} options={CONSENT_CHANNELS} t={t}
            prefix="crm.consentChannel" />
          {chosen && chosen.requiredFor.length > 0 && (
            <p className="text-caption text-ink-muted">
              {t('crm.consent.requiredFor', { actions: chosen.requiredFor.map((a) => t(`crm.consentAction.${a}`, { defaultValue: a })).join(', ') })}
            </p>
          )}
          {grant.isError && <ErrorState error={grant.error} />}
          <div className="flex flex-wrap justify-end gap-2">
            <Button type="button" onClick={done}>{t('app.cancel')}</Button>
            <Button type="submit" variant="primary" loading={grant.isPending} disabled={!chosen}>{t('crm.consent.grant')}</Button>
          </div>
        </form>
      )}</AddInDialog>
    )}>
      {q.isError ? <div className="p-4"><ErrorState error={q.error} /></div> : narrow ? (
        q.isPending ? <Loading /> : q.data.length === 0 ? <EmptyState size="sm">{t('crm.consent.empty')}</EmptyState> : (
          // phones: purpose first, then version, when and how it was given or withdrawn
          <ul className="divide-y divide-line text-sm">
            {q.data.map((c) => (
              <li key={c.id} className="flex items-start justify-between gap-3 px-4 py-3">
                <span className="min-w-0">
                  <span className={c.withdrawnAt || !c.granted ? 'text-ink-muted' : 'text-ink'}>{c.purposeName ?? c.purposeCode}</span>
                  {!c.granted && <Badge size="sm" tone="warning" className="ml-1.5">{t('crm.consent.refused')}</Badge>}
                  {c.withdrawnAt && <Badge size="sm" className="ml-1.5">{t('crm.consent.withdrawnBadge')}</Badge>}
                  <span className="num mt-0.5 block text-caption text-ink-muted">
                    {t('crm.consent.policyVersion')} {c.policyVersion} · {formatDateTime(c.grantedAt)} · {t(`crm.consentChannel.${c.channel}`, { defaultValue: c.channel })}
                  </span>
                  {c.withdrawnAt && <span className="num block text-caption text-ink-muted">{t('crm.consent.withdrawnAt')} {formatDateTime(c.withdrawnAt)} · {c.withdrawnChannel}</span>}
                </span>
                {canManage && !c.withdrawnAt && <Button size="sm" variant="ghost" className="shrink-0" onClick={() => setWithdrawing(c.id)}>{t('crm.consent.withdraw')}</Button>}
              </li>
            ))}
          </ul>
        )
      ) : (
        <DataTable caption={t('crm.consent.title')} columns={columns} rows={q.data ?? []} rowKey={(c) => c.id} loading={q.isPending} empty={t('crm.consent.empty')} />
      )}
      {withdrawing !== null && (
        <Dialog open title={t('crm.consent.withdraw')} onClose={() => setWithdrawing(null)}>
          <div className="flex flex-col gap-3">
            <p className="text-sm text-ink-muted">{t('crm.consent.withdrawHint')}</p>
            <Select label={t('crm.consent.withdrawChannel')} value={withdrawChannel} onChange={setWithdrawChannel} options={WITHDRAW_CHANNELS} t={t} prefix="crm.withdrawChannel" />
            {withdraw.isError && <ErrorState error={withdraw.error} />}
            <div className="flex flex-wrap justify-end gap-2">
              <Button onClick={() => setWithdrawing(null)}>{t('app.cancel')}</Button>
              <Button variant="danger" loading={withdraw.isPending}
                onClick={() => withdraw.mutate({ id: withdrawing, channel: withdrawChannel }, {
                  onSuccess: () => { setWithdrawing(null); toast.show({ tone: 'success', title: t('crm.consent.withdrawn') }); },
                })}>
                {t('crm.consent.withdraw')}
              </Button>
            </div>
          </div>
        </Dialog>
      )}
      {canManage && (purposes.isPending || purposes.isError || !purposes.data.configured) && (
        <div className="border-t border-line p-4">
          {purposes.isPending ? <Loading /> : purposes.isError ? <ErrorState error={purposes.error} />
            : <p className="text-sm text-ink-muted">{t('crm.consent.notConfigured')}</p>}
        </div>
      )}
    </Card>
  );
}

type DetailTab = 'overview' | 'profile' | 'relations' | 'consents';

export function CustomerDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useCustomer(id);
  const toast = useToast();
  const canUpdate = useCan('crm.customer.update');
  const canContact = useCan('crm.customer.contact.view');
  const canPii = useCan('crm.customer.pii.view');
  const canConsents = useCan('crm.consent.view');
  const canOpp = useCan('crm.opportunity.view');
  // customer 360 (ui-polish 2026-12): money, contracts with paid progress, deals, care timeline, documents – each behind its own view permission
  const c360 = useCustomer360(id);
  const deactivate = useDeactivateContact(id);
  const [target, setTarget] = useState<RevealTarget | null>(null);
  const [revealed, setRevealed] = useState<Record<string, string>>({});
  const has360 = c360.can.deals || c360.can.activities;
  const [picked, setTab] = useState<DetailTab | null>(null);
  // the customer 360 overview opens first when the user may see any of it; otherwise the profile, as before
  const tab: DetailTab = picked ?? (has360 ? 'overview' : 'profile');

  // Revealed values disappear after 60 s and when leaving the page (06 §3.9.1).
  useEffect(() => {
    if (Object.keys(revealed).length === 0) return;
    const h = window.setTimeout(() => setRevealed({}), HIDE_AFTER_MS);
    return () => window.clearTimeout(h);
  }, [revealed]);

  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const canReveal = (cp: ContactPoint) => (cp.channel === 'ADDRESS' ? canPii : canContact);
  const value = (kind: RevealKind, rid: number | null, masked: string, allowed: boolean, label: string) => {
    const full = revealed[keyOf(kind, rid)];
    return (
      <span className="inline-flex items-center gap-1.5">
        <span className={full ? 'num font-medium text-ink' : 'num'}>{full ?? masked}</span>
        {full ? (
          <IconButton size="sm" variant="ghost" label={t('crm.reveal.hide')} icon={<EyeOff className="h-4 w-4" />} onClick={() => setRevealed({})} />
        ) : allowed && (
          <IconButton size="sm" variant="ghost" label={t('crm.reveal.show')} icon={<Eye className="h-4 w-4 text-primary" />}
            onClick={() => setTarget({ kind, id: rid, label })} />
        )}
      </span>
    );
  };
  const primary = (channel: string) => c.contactPoints.find((cp) => cp.isActive && cp.channel === channel && cp.isPrimary)
    ?? c.contactPoints.find((cp) => cp.isActive && cp.channel === channel);
  const phone = primary('PHONE');
  const email = primary('EMAIL');
  const lines: ContactLine[] = [
    { key: 'type', icon: <UserRound />, label: t('crm.customer.type'), value: t(`crm.customerType.${c.customerType}`) },
    { key: 'phone', icon: <Phone />, label: t('crm.customer.phone'),
      value: phone ? value('CONTACT_POINT', phone.id, phone.valueMasked, canReveal(phone), t(`crm.channel.${phone.channel}`)) : '—' },
    { key: 'email', icon: <Mail />, label: t('crm.customer.email'),
      value: email ? value('CONTACT_POINT', email.id, email.valueMasked, canReveal(email), t(`crm.channel.${email.channel}`)) : '—' },
    { key: 'dob', icon: <CalendarDays />, label: t('crm.customer.dateOfBirth'),
      value: c.dateOfBirthMasked ? value('DATE_OF_BIRTH', null, c.dateOfBirthMasked, canPii, t('crm.customer.dateOfBirth')) : '—' },
    { key: 'gender', label: t('crm.customer.gender'), value: c.gender ? t(`crm.gender.${c.gender}`) : '—' },
    { key: 'nationality', icon: <Flag />, label: t('crm.customer.nationality'),
      value: <>{c.nationalityCode ?? '—'}{c.isForeigner && ` · ${t('crm.customer.foreigner')}`}</> },
    { key: 'createdAt', label: t('crm.createdAt'), value: <span className="num">{formatDate(c.createdAt)}</span> },
  ];
  const tabs = [
    ...(has360 ? [{ id: 'overview' as const, label: t('nav.overview') }] : []),
    { id: 'profile' as const, label: t('crm.customer.profile') },
    { id: 'relations' as const, label: t('crm.relations.title') },
    ...(canConsents ? [{ id: 'consents' as const, label: t('crm.consent.tab') }] : []),
  ];

  return (
    <>
      <PageHeader title={`${c.customerCode} · ${c.fullName}`} description={t('crm.customer.detailHint')} back={{ to: '/app/customers', label: t('crm.customer.list') }}
        actions={(
        <span className="flex flex-wrap items-center gap-2">
          {c.status === 'ACTIVE' && <PortalAccountButton owner={{ userType: 'CUSTOMER', customerId: c.id }} legalEntityIds={c.legalEntityIds} defaultName={c.fullName} />}
        </span>
      )} />
      <AiContextActions entity={{ type: 'crm.Customer', id, label: `${c.customerCode} – ${c.fullName}` }} />
      <ContactCard className="mb-4" name={c.fullName} subtitle={<span className="num">{c.customerCode}</span>}
        badges={<><CrmStatus status={c.status} t={t} />{c.isForeigner && <Badge tone="info">{t('crm.customer.foreigner')}</Badge>}</>}
        lines={lines}
        actions={(
          <div className="w-full border-t border-line pt-3">
            <div className="mb-1 text-caption font-medium text-ink-muted">{t('crm.tags.title')}</div>
            <CustomerTagEditor customerId={c.id} codes={c.tags} />
          </div>
        )} />
      {/* customer 360: the money strip under the contact card; contracts, deals, care timeline and documents in the first tab */}
      <CustomerKeyFigures c={c360} />
      <Tabs items={tabs} value={tab} onChange={setTab} label={t('crm.customer.sections')}>
        {tab === 'overview' && has360 && (
          <div className="grid grid-cols-1 items-start gap-4 lg:grid-cols-3">
            {c360.can.deals && (
              <div className="grid min-w-0 gap-4 lg:col-span-2">
                <CustomerContractsCard c={c360} />
                <CustomerDealsCard c={c360} />
              </div>
            )}
            <CustomerActivitiesCard c={c360} className={c360.can.deals ? undefined : 'lg:col-span-3'} />
            <CustomerDocumentsCard c={c360} className="lg:col-span-3" />
          </div>
        )}
        {tab === 'profile' && (
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
            <Card title={t('crm.customer.identities')} actions={canUpdate && (
              <AddInDialog label={t('crm.identity.add')}>{(done) => <AddIdentityForm customerId={id} onDone={done} />}</AddInDialog>
            )}>
              {c.identities.length === 0 ? <EmptyState size="sm">{t('app.none')}</EmptyState> : (
                <ul className="flex flex-col divide-y divide-line text-sm">
                  {c.identities.map((i) => (
                    <li key={i.id} className="flex flex-wrap items-center gap-3 py-2">
                      <span className="w-24 text-ink-muted">{t(`crm.idType.${i.idType}`, { defaultValue: i.idType })}</span>
                      {value('IDENTITY', i.id, i.idNumberMasked, canPii, t(`crm.idType.${i.idType}`, { defaultValue: i.idType }))}
                      {i.isPrimary && <Badge size="sm" tone="primary">{t('crm.contact.primary')}</Badge>}
                      {i.issuedDate && <span className="text-caption text-ink-muted">{t('crm.customer.issued')} <span className="num">{formatDate(i.issuedDate)}</span></span>}
                    </li>
                  ))}
                </ul>
              )}
            </Card>
            <Card title={t('crm.customer.contacts')} actions={canUpdate && (
              <AddInDialog label={t('crm.contact.add')}>{(done) => <AddContactForm customerId={id} onDone={done} />}</AddInDialog>
            )}>
              {c.contactPoints.length === 0 ? <EmptyState size="sm">{t('app.none')}</EmptyState> : (
                <ul className="flex flex-col divide-y divide-line text-sm">
                  {c.contactPoints.map((cp) => (
                    <li key={cp.id} className={`flex min-h-12 items-center gap-3 py-2 ${cp.isActive ? '' : 'opacity-60'}`}>
                      <span className="w-20 shrink-0 text-ink-muted sm:w-24">{t(`crm.channel.${cp.channel}`)}</span>
                      <span className="flex min-w-0 flex-1 flex-wrap items-center gap-x-3 gap-y-1">
                        {value('CONTACT_POINT', cp.id, cp.valueMasked, canReveal(cp) && cp.isActive, t(`crm.channel.${cp.channel}`))}
                        {cp.isPrimary && <Badge size="sm" tone="primary">{t('crm.contact.primary')}</Badge>}
                        {!cp.isActive && <Badge size="sm">{t('crm.contact.inactive')}</Badge>}
                      </span>
                      {canUpdate && cp.isActive && (
                        // phones: the icon alone (named for screen readers); 44 px touch target from the design-system Button
                        <Button size="sm" variant="ghost" className="shrink-0" loading={deactivate.isPending && deactivate.variables === cp.id} title={t('crm.contact.deactivate')}
                          icon={<Ban className="h-3.5 w-3.5" aria-hidden />}
                          onClick={() => deactivate.mutate(cp.id, { onSuccess: () => toast.show({ tone: 'success', title: t('crm.contact.deactivated') }) })}>
                          <span className="sr-only sm:not-sr-only">{t('crm.contact.deactivate')}</span>
                        </Button>
                      )}
                    </li>
                  ))}
                </ul>
              )}
              {deactivate.isError && <ErrorState error={deactivate.error} />}
            </Card>
            <CustomFieldsSection entityType="CUSTOMER" entityId={id} className="lg:col-span-2" />
          </div>
        )}
        {tab === 'relations' && (
          <div className="flex flex-col gap-4">
            <CustomerRelations customerId={id} />
            {q.data && <CustomerOwnerCard customer={q.data} />}
            {canOpp && <OpportunitiesCard customerId={id} />}
          </div>
        )}
        {tab === 'consents' && canConsents && <ConsentsCard customerId={id} />}
      </Tabs>
      {target && (
        <RevealDialog customerId={id} target={target} onClose={() => setTarget(null)} onRevealed={(v) => setRevealed((s) => ({ ...s, ...v }))} />
      )}
    </>
  );
}
