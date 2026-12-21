import { Ban, Eye, EyeOff } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { AddInDialog, Avatar, Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { PortalAccountButton } from '../../../domain-ui/PortalAccountButton';
import { useCan } from '../../../platform/permissions/useCan';
import { CustomerActivitiesCard, CustomerContractsCard, CustomerDealsCard, CustomerDocumentsCard, CustomerKeyFigures, useCustomer360 } from './Customer360';
import {
  CONSENT_CHANNELS, useAddContact, useAddIdentity, useOpportunities, useConsents, useConsentPurposes, useCustomer, useDeactivateContact, useGrantConsent, useReveal, useWithdrawConsent,
  OPEN_STAGES, useCloseOpportunity, useReopenOpportunity, type ContactPoint, type Opportunity, type RevealKind,
} from '../api';
import { CrmStatus, Select, duplicateCandidates, inputCls } from './shared';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { CATALOGUES, useCatalogue } from '../../../platform/catalogue/catalogue';
import { CustomerTagEditor, LostDialog, ReopenDialog, lostReasonLabel } from './closeAndTags';
import { AiAskButtons, AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateInput } from '../../../design-system/DateInput';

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
        <p className="text-sm">{target.label}</p>
        <p className="text-xs text-ink-muted">{t('crm.reveal.notice')}</p>
        <Field label={t('crm.reveal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} required minLength={5} maxLength={1000} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('crm.reveal.show')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function AddContactForm({ customerId, onDone }: { customerId: number; onDone: () => void }) {
  const { t } = useTranslation();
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
          onSuccess: () => { setValue(''); setConfirm(false); onDone(); },
        });
      }}
    >
      <Select label={t('crm.contact.channel')} value={channel} onChange={setChannel} options={['PHONE', 'EMAIL', 'ZALO', 'ADDRESS']} t={t} prefix="crm.channel" />
      <label className="flex flex-col gap-1 text-sm font-medium">
        {t('crm.contact.value')}
        <input className={`${inputCls} w-full`} value={value} onChange={(e) => setValue(e.target.value)} required autoFocus />
      </label>
      {m.isError && (
        <div className="w-full">
          <ErrorState error={m.error} />
          {candidates && candidates.length > 0 && (
            <label className="mt-1 flex items-center gap-2 text-sm">
              <input type="checkbox" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} />
              {t('crm.duplicate.confirmDifferent')} ({candidates.map((c) => `#${c}`).join(', ')})
            </label>
          )}
        </div>
      )}
      <div className="flex justify-end gap-2">
        <Button type="button" onClick={onDone}>{t('app.cancel')}</Button>
        <Button type="submit" variant="primary" loading={m.isPending} disabled={!value.trim()}>{t('crm.contact.add')}</Button>
      </div>
    </form>
  );
}

function AddIdentityForm({ customerId, onDone }: { customerId: number; onDone: () => void }) {
  const { t } = useTranslation();
  const m = useAddIdentity(customerId);
  const [f, setF] = useState({ idType: 'CCCD', idNumber: '', issuedDate: '', issuedPlace: '' });
  return (
    <form className="grid grid-cols-1 gap-3 sm:grid-cols-2" autoComplete="off" onSubmit={(e) => {
      e.preventDefault();
      m.mutate({ idType: f.idType, idNumber: f.idNumber.trim(), issuedDate: f.issuedDate || null, issuedPlace: f.issuedPlace.trim() || null, isPrimary: false },
        { onSuccess: () => { setF({ idType: 'CCCD', idNumber: '', issuedDate: '', issuedPlace: '' }); onDone(); } });
    }}>
      <Select label={t('crm.customer.idType')} value={f.idType} onChange={(v) => setF({ ...f, idType: v })} options={['CCCD', 'PASSPORT', 'CMND', 'BUSINESS_REG', 'OTHER']} t={t} prefix="crm.idType" />
      <label className="flex flex-col gap-1 text-sm font-medium">{t('crm.customer.idNumber')}
        <input className={`${inputCls} w-full`} value={f.idNumber} onChange={(e) => setF({ ...f, idNumber: e.target.value })} required autoFocus /></label>
      <label className="flex flex-col gap-1 text-sm font-medium">{t('crm.customer.issued')}
        <DateInput className={`${inputCls} w-full`} value={f.issuedDate} onChange={(e) => setF({ ...f, issuedDate: e.target.value })} /></label>
      <label className="flex flex-col gap-1 text-sm font-medium">{t('crm.identity.place')}
        <input className={`${inputCls} w-full`} value={f.issuedPlace} onChange={(e) => setF({ ...f, issuedPlace: e.target.value })} /></label>
      {m.isError && <div className="sm:col-span-2"><ErrorState error={m.error} /></div>}
      <div className="flex justify-end gap-2 sm:col-span-2">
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
        <Button loading={close.isPending} onClick={() => close.mutate({ id: o.id, outcome: 'WON', rowVersion: o.rowVersion })}>{t('crm.opportunity.closeWon')}</Button>
        <Button variant="ghost" className="!text-danger-fg" onClick={onLost}>{t('crm.opportunity.closeLost')}</Button>
        {close.isError && <ErrorState error={close.error} />}
      </span>
    );
  }
  return canReopen ? <Button onClick={onReopen}>{t('crm.lost.reopen')}</Button> : null;
}

function OpportunitiesCard({ customerId }: { customerId: number }) {
  const { t } = useTranslation();
  const q = useOpportunities(customerId, true);
  const reasons = useCatalogue(CATALOGUES.lostReason);
  const close = useCloseOpportunity();
  const reopen = useReopenOpportunity();
  const [losing, setLosing] = useState<Opportunity | null>(null);
  const [reopening, setReopening] = useState<Opportunity | null>(null);
  return (<>
    <Card title={t('crm.opportunity.title')}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? <EmptyState compact>{t('app.none')}</EmptyState> : (
        <>
        <MobileCardList className="-mx-5 -my-3" items={q.data.map((o) => ({
          key: o.id, title: o.opportunityCode,
          subtitle: [t(`crm.opportunity.stages.${o.stage}`, { defaultValue: o.stage }), o.lostReasonCode && lostReasonLabel(reasons.data, o.lostReasonCode),
            o.closedAt ? formatDate(o.closedAt) : o.expectedCloseDate ? formatDate(o.expectedCloseDate) : null].filter(Boolean).join(' · '),
          trailing: <span className="text-sm font-medium tabular-nums">{o.expectedValue === null ? '—' : formatVnd(o.expectedValue)}</span>,
          detail: <span className="flex flex-wrap items-center gap-2"><OpportunityActions o={o} onLost={() => setLosing(o)} onReopen={() => setReopening(o)} />
            <AiAskButtons compact entity={{ type: 'crm.Opportunity', id: o.id, label: o.opportunityCode }} /></span>,
        }))} />
        <table className="hidden w-full text-sm md:table">
          <thead><tr className="text-left text-ink-muted"><th>{t('crm.opportunity.code')}</th><th>{t('crm.opportunity.stage')}</th>
            <th className="text-right">{t('crm.opportunity.value')}</th><th>{t('crm.opportunity.close')}</th><th>{t('crm.createdAt')}</th><th /></tr></thead>
          <tbody>{q.data.map((o) => (
            <tr key={o.id} className="border-t border-line align-top"><td>{o.opportunityCode}</td>
              <td>
                {t(`crm.opportunity.stages.${o.stage}`, { defaultValue: o.stage })}
                {o.lostReasonCode && <div className="text-xs text-ink-muted">{lostReasonLabel(reasons.data, o.lostReasonCode)}</div>}
                {o.closeNote && <div className="text-xs text-ink-muted">{o.closeNote}</div>}
              </td>
              <td className="text-right">{o.expectedValue === null ? '—' : new Intl.NumberFormat('vi-VN').format(o.expectedValue)}</td>
              <td>{o.closedAt ? formatDate(o.closedAt) : o.expectedCloseDate ? formatDate(o.expectedCloseDate) : '—'}</td><td>{formatDate(o.createdAt)}</td>
              <td className="text-right"><OpportunityActions o={o} onLost={() => setLosing(o)} onReopen={() => setReopening(o)} />
                <AiAskButtons compact entity={{ type: 'crm.Opportunity', id: o.id, label: o.opportunityCode }} /></td></tr>
          ))}</tbody>
        </table>
        </>
      )}
    </Card>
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
  return (
    <Card title={t('crm.consent.title')} actions={canManage && purposes.data?.configured && (
      <AddInDialog label={t('crm.consent.grant')}>{(done) => (
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (!chosen || !purposes.data.policyVersion) return;
            grant.mutate({ purposeCode: chosen.code, policyVersion: purposes.data.policyVersion, granted: true, channel: f.channel }, {
              onSuccess: () => { setF((s) => ({ ...s, purposeCode: '' })); done(); },
            });
          }}
        >
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('crm.consent.purpose')}
            <select className={`${inputCls} w-full`} value={f.purposeCode} required onChange={(e) => setF({ ...f, purposeCode: e.target.value })}>
              <option value="">{t('crm.consent.choosePurpose')}</option>
              {options.map((p) => <option key={p.code} value={p.code}>{p.name} ({p.code})</option>)}
            </select>
          </label>
          <Field label={t('crm.consent.policyVersion')} value={purposes.data.policyVersion ?? ''} readOnly />
          <Select label={t('crm.consent.channel')} value={f.channel} onChange={(v) => setF({ ...f, channel: v })} options={CONSENT_CHANNELS} t={t} prefix="crm.consentChannel" />
          {chosen && chosen.requiredFor.length > 0 && (
            <p className="text-xs text-ink-muted">
              {t('crm.consent.requiredFor', { actions: chosen.requiredFor.map((a) => t(`crm.consentAction.${a}`, { defaultValue: a })).join(', ') })}
            </p>
          )}
          {grant.isError && <ErrorState error={grant.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={done}>{t('app.cancel')}</Button>
            <Button type="submit" variant="primary" loading={grant.isPending} disabled={!chosen}>{t('crm.consent.grant')}</Button>
          </div>
        </form>
      )}</AddInDialog>
    )}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.length === 0 ? <EmptyState compact>{t('crm.consent.empty')}</EmptyState> : (
        <>
        {/* phones: purpose first, then version, when and how it was given or withdrawn */}
        <ul className="-my-1 divide-y divide-line text-sm md:hidden">
          {q.data.map((c) => (
            <li key={c.id} className="flex items-start justify-between gap-3 py-2.5">
              <span className="min-w-0">
                <span className={c.withdrawnAt || !c.granted ? 'text-ink-muted' : 'text-ink'}>{c.purposeName ?? c.purposeCode}</span>
                {!c.granted && ` (${t('crm.consent.refused')})`}
                <span className="mt-0.5 block text-xs text-ink-muted tabular-nums">
                  {t('crm.consent.policyVersion')} {c.policyVersion} · {formatDateTime(c.grantedAt)} · {t(`crm.consentChannel.${c.channel}`, { defaultValue: c.channel })}
                </span>
                {c.withdrawnAt && <span className="block text-xs text-ink-muted tabular-nums">{t('crm.consent.withdrawnAt')} {formatDateTime(c.withdrawnAt)} · {c.withdrawnChannel}</span>}
              </span>
              {canManage && !c.withdrawnAt && (
                <Button variant="ghost" className="shrink-0 text-xs" onClick={() => setWithdrawing(c.id)}>{t('crm.consent.withdraw')}</Button>
              )}
            </li>
          ))}
        </ul>
        <table className="hidden w-full text-sm md:table">
          <thead className="text-left text-ink-muted">
            <tr>
              <th className="py-1 font-medium">{t('crm.consent.purpose')}</th>
              <th className="py-1 font-medium">{t('crm.consent.policyVersion')}</th>
              <th className="py-1 font-medium">{t('crm.consent.grantedAt')}</th>
              <th className="py-1 font-medium">{t('crm.consent.withdrawnAt')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {q.data.map((c) => (
              <tr key={c.id} className="border-t border-line">
                <td className="py-1">
                  {c.purposeName ?? <span className="font-mono">{c.purposeCode}</span>}
                  {c.purposeName && <span className="ml-1 font-mono text-xs text-ink-muted">{c.purposeCode}</span>}
                  {!c.granted && ` (${t('crm.consent.refused')})`}
                </td>
                <td className="py-1">{c.policyVersion}</td>
                <td className="py-1">{formatDateTime(c.grantedAt)} · {t(`crm.consentChannel.${c.channel}`, { defaultValue: c.channel })}</td>
                <td className="py-1">{c.withdrawnAt ? `${formatDateTime(c.withdrawnAt)} · ${c.withdrawnChannel}` : '—'}</td>
                <td className="py-1 text-right">
                  {canManage && !c.withdrawnAt && (
                    <Button variant="ghost" className="!min-h-8 !px-2 text-xs hover:!text-danger-fg" onClick={() => setWithdrawing(c.id)}>{t('crm.consent.withdraw')}</Button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        </>
      )}
      {withdrawing !== null && (
        <Dialog open title={t('crm.consent.withdraw')} onClose={() => setWithdrawing(null)}>
          <div className="flex flex-col gap-3">
            <p className="text-sm text-ink-muted">{t('crm.consent.withdrawHint')}</p>
            <Select label={t('crm.consent.withdrawChannel')} value={withdrawChannel} onChange={setWithdrawChannel} options={WITHDRAW_CHANNELS} t={t} prefix="crm.withdrawChannel" />
            {withdraw.isError && <ErrorState error={withdraw.error} />}
            <div className="flex justify-end gap-2">
              <Button onClick={() => setWithdrawing(null)}>{t('app.cancel')}</Button>
              <Button variant="danger" loading={withdraw.isPending}
                onClick={() => withdraw.mutate({ id: withdrawing, channel: withdrawChannel }, { onSuccess: () => setWithdrawing(null) })}>
                {t('crm.consent.withdraw')}
              </Button>
            </div>
          </div>
        </Dialog>
      )}
      {canManage && (purposes.isPending ? <Loading /> : purposes.isError ? <ErrorState error={purposes.error} /> : !purposes.data.configured && (
        <p className="mt-3 text-sm text-ink-muted">{t('crm.consent.notConfigured')}</p>
      ))}
    </Card>
  );
}

export function CustomerDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useCustomer(id);
  const canUpdate = useCan('crm.customer.update');
  const canContact = useCan('crm.customer.contact.view');
  const canPii = useCan('crm.customer.pii.view');
  const canConsents = useCan('crm.consent.view');
  const canOpp = useCan('crm.opportunity.view');
  const c360 = useCustomer360(id);
  const deactivate = useDeactivateContact(id);
  const [target, setTarget] = useState<RevealTarget | null>(null);
  const [revealed, setRevealed] = useState<Record<string, string>>({});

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
      <span className="inline-flex items-center gap-2">
        <span className="font-mono">{full ?? masked}</span>
        {full ? (
          <button type="button" aria-label={t('crm.reveal.hide')} className="text-ink-muted" onClick={() => setRevealed({})}>
            <EyeOff className="h-4 w-4" />
          </button>
        ) : allowed && (
          <button type="button" aria-label={t('crm.reveal.show')} className="text-primary" onClick={() => setTarget({ kind, id: rid, label })}>
            <Eye className="h-4 w-4" />
          </button>
        )}
      </span>
    );
  };

  return (
    <>
      <PageHeader title={`${c.customerCode} · ${c.fullName}`} back={{ to: '/app/customers', label: t('crm.customer.list') }}
        leading={<Avatar name={c.fullName} size="lg" />} actions={(
        <span className="flex items-center gap-2">
          {c.status === 'ACTIVE' && <PortalAccountButton owner={{ userType: 'CUSTOMER', customerId: c.id }} legalEntityIds={c.legalEntityIds} defaultName={c.fullName} />}
          <CrmStatus status={c.status} t={t} />
        </span>
      )} />
      <AiContextActions entity={{ type: 'crm.Customer', id, label: `${c.customerCode} – ${c.fullName}` }} />
      {/* customer 360: money and deals first, the care timeline beside them; profile and identity details below */}
      <CustomerKeyFigures c={c360} />
      <div className="mb-4 grid grid-cols-1 items-start gap-4 lg:grid-cols-3">
        {(c360.can.deals) && (
          <div className="grid min-w-0 gap-4 lg:col-span-2">
            <CustomerContractsCard c={c360} />
            <CustomerDealsCard c={c360} />
          </div>
        )}
        <CustomerActivitiesCard c={c360} className={c360.can.deals ? undefined : 'lg:col-span-3'} />
      </div>
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
        <Card title={t('crm.customer.profile')}>
          <dl className="grid grid-cols-2 gap-x-4 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('crm.customer.type')}</dt><dd>{t(`crm.customerType.${c.customerType}`)}</dd>
            <dt className="text-ink-muted">{t('crm.customer.dateOfBirth')}</dt>
            <dd>{c.dateOfBirthMasked ? value('DATE_OF_BIRTH', null, c.dateOfBirthMasked, canPii, t('crm.customer.dateOfBirth')) : '—'}</dd>
            <dt className="text-ink-muted">{t('crm.customer.gender')}</dt><dd>{c.gender ? t(`crm.gender.${c.gender}`) : '—'}</dd>
            <dt className="text-ink-muted">{t('crm.customer.nationality')}</dt><dd>{c.nationalityCode ?? '—'}{c.isForeigner && ` · ${t('crm.customer.foreigner')}`}</dd>
            <dt className="text-ink-muted">{t('crm.createdAt')}</dt><dd>{formatDate(c.createdAt)}</dd>
          </dl>
          <div className="mt-3 border-t border-line pt-3">
            <div className="mb-1 text-sm font-medium">{t('crm.tags.title')}</div>
            <CustomerTagEditor customerId={c.id} codes={c.tags} />
          </div>
        </Card>
        <Card title={t('crm.customer.identities')} actions={canUpdate && (
          <AddInDialog label={t('crm.identity.add')}>{(done) => <AddIdentityForm customerId={id} onDone={done} />}</AddInDialog>
        )}>
          {c.identities.length === 0 ? <EmptyState compact>{t('app.none')}</EmptyState> : (
            <ul className="-my-2 divide-y divide-line text-sm">
              {c.identities.map((i) => (
                <li key={i.id} className="flex flex-wrap items-center gap-3 py-2.5">
                  <span className="w-24 text-ink-muted">{t(`crm.idType.${i.idType}`, { defaultValue: i.idType })}</span>
                  {value('IDENTITY', i.id, i.idNumberMasked, canPii, t(`crm.idType.${i.idType}`, { defaultValue: i.idType }))}
                  {i.issuedDate && <span className="text-xs text-ink-muted">{t('crm.customer.issued')} {formatDate(i.issuedDate)}</span>}
                </li>
              ))}
            </ul>
          )}
        </Card>
        <Card title={t('crm.customer.contacts')} className="lg:col-span-2" actions={canUpdate && (
          <AddInDialog label={t('crm.contact.add')}>{(done) => <AddContactForm customerId={id} onDone={done} />}</AddInDialog>
        )}>
          {c.contactPoints.length === 0 ? <EmptyState compact>{t('app.none')}</EmptyState> : (
            <ul className="-my-2 divide-y divide-line text-sm">
              {c.contactPoints.map((cp) => (
                <li key={cp.id} className={`flex min-h-12 items-center gap-3 py-2 ${cp.isActive ? '' : 'opacity-50'}`}>
                  <span className="w-20 shrink-0 text-ink-muted sm:w-24">{t(`crm.channel.${cp.channel}`)}</span>
                  <span className="flex min-w-0 flex-1 flex-wrap items-center gap-x-3 gap-y-1">
                    {value('CONTACT_POINT', cp.id, cp.valueMasked, canReveal(cp) && cp.isActive, t(`crm.channel.${cp.channel}`))}
                    {cp.isPrimary && <span className="lb-pill bg-primary-soft text-primary dark:text-teal">{t('crm.contact.primary')}</span>}
                    {!cp.isActive && <span className="text-xs">{t('crm.contact.inactive')}</span>}
                  </span>
                  {canUpdate && cp.isActive && (
                    <Button variant="ghost" className="shrink-0 !min-h-8 !px-2 text-xs hover:!text-danger-fg" loading={deactivate.isPending && deactivate.variables === cp.id}
                      title={t('crm.contact.deactivate')} onClick={() => deactivate.mutate(cp.id)}>
                      <Ban className="h-3.5 w-3.5" aria-hidden />
                      <span className="sr-only sm:not-sr-only">{t('crm.contact.deactivate')}</span>
                    </Button>
                  )}
                </li>
              ))}
            </ul>
          )}
          {deactivate.isError && <ErrorState error={deactivate.error} />}
        </Card>
        {canOpp && <div className="lg:col-span-2"><OpportunitiesCard customerId={id} /></div>}
        <CustomerDocumentsCard c={c360} className="lg:col-span-2" />
        {canConsents && <div className="lg:col-span-2"><ConsentsCard customerId={id} /></div>}
        <CustomFieldsSection entityType="CUSTOMER" entityId={id} className="lg:col-span-2" />
      </div>
      {target && (
        <RevealDialog customerId={id} target={target} onClose={() => setTarget(null)} onRevealed={(v) => setRevealed((s) => ({ ...s, ...v }))} />
      )}
    </>
  );
}
