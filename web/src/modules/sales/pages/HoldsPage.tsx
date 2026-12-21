import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Dialog, EmptyState, ErrorState, Field, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type Hold, useAgencyPartnerOptions, useAvailableProperties, useCustomerOptions, useExtendHold, useHolds, usePlaceHold, useReleaseHold } from '../api';
import { SalStatus, formatRemaining, inputCls } from './shared';

/** Placing a hold (06 §3.10): direct, or for an agency partner (unit allocated to its active distribution contract – ADR-024); no money; the server decides availability, quota and duration (SAL_HOLD_POLICY). */
function PlaceHoldDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const m = usePlaceHold();
  const [propertySearch, setPropertySearch] = useState('');
  const [customerSearch, setCustomerSearch] = useState('');
  const [propertyId, setPropertyId] = useState<number | null>(null);
  const [customerId, setCustomerId] = useState<number | null>(null);
  const [note, setNote] = useState('');
  const [partnerId, setPartnerId] = useState('');
  const canPickAgency = useCan('agy.partner.view');
  const partners = useAgencyPartnerOptions(canPickAgency);
  const properties = useAvailableProperties(propertySearch);
  const customers = useCustomerOptions(customerSearch);
  return (
    <Dialog open title={t('sal.hold.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (propertyId && customerId) m.mutate({ propertyId, customerId, note: note.trim() || undefined, agencyPartnerId: partnerId ? Number(partnerId) : undefined }, { onSuccess: onClose });
      }}>
        <Field label={t('sal.hold.propertySearch')} value={propertySearch} onChange={(e) => { setPropertySearch(e.target.value); setPropertyId(null); }} />
        <select aria-label={t('sal.hold.property')} className={inputCls} value={propertyId ?? ''} onChange={(e) => setPropertyId(Number(e.target.value) || null)}>
          <option value="">{t('sal.hold.pickProperty')}</option>
          {(properties.data ?? []).map((p) => <option key={p.id} value={p.id}>{p.propertyCode}</option>)}
        </select>
        <Field label={t('sal.hold.customerSearch')} value={customerSearch} onChange={(e) => { setCustomerSearch(e.target.value); setCustomerId(null); }} />
        <select aria-label={t('sal.hold.customer')} className={inputCls} value={customerId ?? ''} onChange={(e) => setCustomerId(Number(e.target.value) || null)}>
          <option value="">{t('sal.hold.pickCustomer')}</option>
          {(customers.data ?? []).map((c) => <option key={c.id} value={c.id}>{c.customerCode} – {c.fullName}</option>)}
        </select>
        {canPickAgency && (
          <select aria-label={t('sal.hold.channel')} className={inputCls} value={partnerId} onChange={(e) => setPartnerId(e.target.value)}>
            <option value="">{t('sal.hold.direct')}</option>
            {(partners.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{t('sal.hold.viaAgency', { name: `${p.partnerCode} – ${p.partnerName}` })}</option>)}
          </select>
        )}
        <Field label={t('sal.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
        <p className="text-xs text-ink-muted">{t('sal.hold.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!propertyId || !customerId}>{t('sal.hold.submit')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function HoldActionDialog({ hold, action, onClose }: { hold: Hold; action: 'release' | 'extend'; onClose: () => void }) {
  const { t } = useTranslation();
  const release = useReleaseHold();
  const extend = useExtendHold();
  const m = action === 'release' ? release : extend;
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t(`sal.hold.${action}`)} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: hold.id, rowVersion: hold.rowVersion, reason: reason.trim() }, { onSuccess: onClose });
      }}>
        <p className="text-sm">{hold.holdNo} · {hold.propertyCode} · {hold.customerName}</p>
        <Field label={t('sal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} required minLength={5} maxLength={500} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('app.confirm')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

export function HoldsPage() {
  const { t } = useTranslation();
  const canHold = useCan('sal.transaction.hold');
  const canExtend = useCan('sal.hold.extend');
  const [creating, setCreating] = useState(false);
  const [acting, setActing] = useState<{ hold: Hold; action: 'release' | 'extend' } | null>(null);
  const [mine, setMine] = useState(true);
  const [status, setStatus] = useState('ACTIVE');
  const q = useHolds({ mine, status: status || undefined, pageSize: 100 });
  return (
    <>
      <PageHeader title={t('sal.hold.list')} actions={canHold && (
        <Button variant="primary" onClick={() => setCreating(true)}><Plus className="h-4 w-4" aria-hidden />{t('sal.hold.create')}</Button>
      )} />
      <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
        <label className="flex items-center gap-2"><input type="checkbox" checked={mine} onChange={(e) => setMine(e.target.checked)} />{t('sal.mine')}</label>
        <select aria-label={t('sal.statusLabel')} className={inputCls} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('sal.all')}</option>
          {['ACTIVE', 'CONVERTED', 'RELEASED', 'EXPIRED'].map((s) => <option key={s} value={s}>{t(`sal.status.${s}`)}</option>)}
        </select>
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState>{t('sal.hold.empty')}</EmptyState>
      ) : (
        <>
        {/* phones: one card per hold – unit (links to the deal) and customer, time left or the status, and for a live hold its two actions */}
        <MobileCardList className="lb-card overflow-hidden rounded-xl border border-line bg-surface" items={q.data.items.map((h) => ({
          key: h.id,
          title: <Link className="text-ink hover:underline" to={`/app/transactions/${h.transactionId}`}>{h.propertyCode ?? `#${h.propertyId}`}</Link>,
          subtitle: `${h.customerName ?? `#${h.customerId}`} · ${h.holdNo}`,
          trailing: h.status === 'ACTIVE'
            ? <span className="flex flex-col items-end gap-0.5"><span className="whitespace-nowrap text-sm font-semibold tabular-nums text-ink">{formatRemaining(h.remainingSeconds)}</span>
              <span className="text-xs text-ink-subtle">{formatDateTime(h.expiresAt)}</span></span>
            : <SalStatus status={h.status} t={t} />,
          detail: h.status === 'ACTIVE' ? (
            <span className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => setActing({ hold: h, action: 'release' })}>{t('sal.hold.release')}</Button>
              {canExtend && <Button onClick={() => setActing({ hold: h, action: 'extend' })}>{t('sal.hold.extend')}</Button>}
            </span>
          ) : undefined,
        }))} />
        <div className="lb-table-wrap hidden md:block">
          <table className="w-full text-sm">
            <thead className="bg-surface-2 text-left text-ink-muted">
              <tr>
                {['hold.no', 'property', 'customer', 'hold.expiresAt', 'hold.remaining', 'statusLabel', ''].map((h) => (
                  <th key={h} className="px-3 py-2 font-medium">{h && t(`sal.${h}`)}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((h) => (
                <tr key={h.id} className="border-t border-line">
                  <td className="px-3 py-2 font-mono">
                    <Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${h.transactionId}`}>{h.holdNo}</Link>
                  </td>
                  <td className="px-3 py-2">{h.propertyCode ?? `#${h.propertyId}`}</td>
                  <td className="px-3 py-2">{h.customerName ?? `#${h.customerId}`}</td>
                  <td className="px-3 py-2">{formatDateTime(h.expiresAt)}</td>
                  <td className="whitespace-nowrap px-3 py-2 tabular-nums">{h.status === 'ACTIVE' ? formatRemaining(h.remainingSeconds) : '—'}</td>
                  <td className="px-3 py-2"><SalStatus status={h.status} t={t} /></td>
                  <td className="px-3 py-2 text-right">
                    {h.status === 'ACTIVE' && (
                      <span className="flex justify-end gap-2">
                        {canExtend && <Button onClick={() => setActing({ hold: h, action: 'extend' })}>{t('sal.hold.extend')}</Button>}
                        <Button onClick={() => setActing({ hold: h, action: 'release' })}>{t('sal.hold.release')}</Button>
                      </span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        </>
      )}
      {creating && <PlaceHoldDialog onClose={() => setCreating(false)} />}
      {acting && <HoldActionDialog hold={acting.hold} action={acting.action} onClose={() => setActing(null)} />}
    </>
  );
}
