import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  Button, Checkbox, DataTable, Dialog, EmptyState, ErrorState, FilterBar, Input, Loading, MobileCardList, PageHeader, Select, useToast, type DataColumn,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type Hold, useAgencyPartnerOptions, useAvailableProperties, useCustomerOptions, useExtendHold, useHolds, usePlaceHold, useReleaseHold } from '../api';
import { SalStatus, formatRemaining } from './shared';

const HOLD_STATUSES = ['ACTIVE', 'CONVERTED', 'RELEASED', 'EXPIRED'] as const;

/** Placing a hold (06 §3.10): direct, or for an agency partner (unit allocated to its active distribution contract – ADR-024); no money; the server decides availability, quota and duration (SAL_HOLD_POLICY). */
export function PlaceHoldDialog({ onClose, initialProperty }: { onClose: () => void; initialProperty?: { id: number; code: string } }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = usePlaceHold();
  // opened from the inventory board for one unit: the search is pre-filled with its code and the unit pre-picked (the server still decides availability)
  const [propertySearch, setPropertySearch] = useState(initialProperty?.code ?? '');
  const [customerSearch, setCustomerSearch] = useState('');
  const [propertyId, setPropertyId] = useState<number | null>(initialProperty?.id ?? null);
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
        if (propertyId && customerId) m.mutate({ propertyId, customerId, note: note.trim() || undefined, agencyPartnerId: partnerId ? Number(partnerId) : undefined }, {
          onSuccess: (h) => { toast.show({ tone: 'success', title: t('sal.hold.placed', { no: h.holdNo }) }); onClose(); },
        });
      }}>
        <Input label={t('sal.hold.propertySearch')} value={propertySearch} onChange={(e) => { setPropertySearch(e.target.value); setPropertyId(null); }} />
        <Select label={t('sal.hold.property')} value={propertyId ?? ''} onChange={(e) => setPropertyId(Number(e.target.value) || null)}
          placeholder={t('sal.hold.pickProperty')} options={(properties.data ?? []).map((p) => ({ value: String(p.id), label: p.propertyCode }))} />
        <Input label={t('sal.hold.customerSearch')} value={customerSearch} onChange={(e) => { setCustomerSearch(e.target.value); setCustomerId(null); }} />
        <Select label={t('sal.hold.customer')} value={customerId ?? ''} onChange={(e) => setCustomerId(Number(e.target.value) || null)}
          placeholder={t('sal.hold.pickCustomer')} options={(customers.data ?? []).map((c) => ({ value: String(c.id), label: `${c.customerCode} – ${c.fullName}` }))} />
        {canPickAgency && (
          <Select label={t('sal.hold.channel')} value={partnerId} onChange={(e) => setPartnerId(e.target.value)} placeholder={t('sal.hold.direct')}
            options={(partners.data?.items ?? []).map((p) => ({ value: String(p.id), label: t('sal.hold.viaAgency', { name: `${p.partnerCode} – ${p.partnerName}` }) }))} />
        )}
        <Input label={t('sal.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
        <p className="text-caption text-ink-muted">{t('sal.hold.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!propertyId || !customerId}>{t('sal.hold.submit')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function HoldActionDialog({ hold, action, onClose }: { hold: Hold; action: 'release' | 'extend'; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const release = useReleaseHold();
  const extend = useExtendHold();
  const m = action === 'release' ? release : extend;
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t(`sal.hold.${action}`)} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: hold.id, rowVersion: hold.rowVersion, reason: reason.trim() }, {
          onSuccess: () => { toast.show({ tone: 'success', title: t(`sal.hold.${action}Done`, { no: hold.holdNo }) }); onClose(); },
        });
      }}>
        <p className="text-sm text-ink"><span className="num">{hold.holdNo}</span> · {hold.propertyCode} · {hold.customerName}</p>
        <Input label={t('sal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} required minLength={5} maxLength={500} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('app.confirm')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

export function HoldsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canHold = useCan('sal.transaction.hold');
  const canExtend = useCan('sal.hold.extend');
  const [creating, setCreating] = useState(false);
  const [acting, setActing] = useState<{ hold: Hold; action: 'release' | 'extend' } | null>(null);
  const [mine, setMine] = useState(true);
  const [status, setStatus] = useState('ACTIVE');
  const q = useHolds({ mine, status: status || undefined, pageSize: 100 });
  const narrow = useMediaQuery('(max-width: 767px)');
  const columns: DataColumn<Hold>[] = [
    { key: 'no', header: t('sal.hold.no'), cell: (h) => (
      <Link className="num font-medium text-link underline-offset-2 hover:underline" to={`/app/transactions/${h.transactionId}`}>{h.holdNo}</Link>
    ) },
    { key: 'property', header: t('sal.property'), cell: (h) => h.propertyCode ?? `#${h.propertyId}` },
    { key: 'customer', header: t('sal.customer'), cell: (h) => h.customerName ?? `#${h.customerId}` },
    { key: 'expiresAt', header: t('sal.hold.expiresAt'), numeric: true, cell: (h) => formatDateTime(h.expiresAt) },
    { key: 'remaining', header: t('sal.hold.remaining'), numeric: true, cell: (h) => (h.status === 'ACTIVE' ? formatRemaining(h.remainingSeconds) : '—') },
    { key: 'status', header: t('sal.statusLabel'), cell: (h) => <SalStatus status={h.status} t={t} /> },
    { key: 'actions', header: <span className="sr-only">{t('sal.actions')}</span>, align: 'right', cell: (h) => h.status === 'ACTIVE' && (
      <span className="flex flex-wrap justify-end gap-2">
        {canExtend && <Button size="sm" onClick={() => setActing({ hold: h, action: 'extend' })}>{t('sal.hold.extend')}</Button>}
        <Button size="sm" onClick={() => setActing({ hold: h, action: 'release' })}>{t('sal.hold.release')}</Button>
      </span>
    ) },
  ];
  return (
    <>
      <PageHeader title={t('sal.hold.list')} description={t('sal.hold.description')} actions={canHold && (
        <Button variant="primary" icon={<Plus aria-hidden />} onClick={() => setCreating(true)}>{t('sal.hold.create')}</Button>
      )} />
      <FilterBar className="mb-3" resultCount={q.data?.total ?? null}>
        <Select label={t('sal.statusLabel')} hideLabel className="w-48" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('sal.all')}
          options={HOLD_STATUSES.map((s) => ({ value: s, label: t(`sal.status.${s}`) }))} />
        <Checkbox label={t('sal.mine')} checked={mine} onChange={(e) => setMine(e.target.checked)} />
      </FilterBar>
      <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
        {narrow ? (
          q.isPending ? <Loading /> : q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
            : q.data.items.length === 0 ? <EmptyState>{t('sal.hold.empty')}</EmptyState> : (
              // phones (ui-polish): one card per hold – unit (links to the deal) and customer, time left or the status, and for a live hold its actions
              <MobileCardList items={q.data.items.map((h) => ({
                key: h.id,
                title: <Link className="text-ink hover:underline" to={`/app/transactions/${h.transactionId}`}>{h.propertyCode ?? `#${h.propertyId}`}</Link>,
                subtitle: `${h.customerName ?? `#${h.customerId}`} · ${h.holdNo}`,
                trailing: h.status === 'ACTIVE'
                  ? <span className="flex flex-col items-end gap-0.5"><span className="num whitespace-nowrap text-sm font-semibold text-ink">{formatRemaining(h.remainingSeconds)}</span>
                    <span className="num text-caption text-ink-subtle">{formatDateTime(h.expiresAt)}</span></span>
                  : <SalStatus status={h.status} t={t} />,
                detail: h.status === 'ACTIVE' ? (
                  <span className="flex justify-end gap-2">
                    <Button variant="ghost" onClick={() => setActing({ hold: h, action: 'release' })}>{t('sal.hold.release')}</Button>
                    {canExtend && <Button onClick={() => setActing({ hold: h, action: 'extend' })}>{t('sal.hold.extend')}</Button>}
                  </span>
                ) : undefined,
              }))} />
            )
        ) : <DataTable caption={t('sal.hold.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(h) => h.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('sal.hold.empty')}
          onRowClick={(h) => navigate(`/app/transactions/${h.transactionId}`)} rowLabel={(h) => h.holdNo} />}
      </div>
      {creating && <PlaceHoldDialog onClose={() => setCreating(false)} />}
      {acting && <HoldActionDialog hold={acting.hold} action={acting.action} onClose={() => setActing(null)} />}
    </>
  );
}
