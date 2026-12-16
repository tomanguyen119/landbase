import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading } from '../../../design-system';
import { formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  CANCEL_TYPES, type Cancellation, type Transaction, type UnitSwap, useAvailableProperties, useCancellationAction, useCancellations, useCreateCancellation,
  useCreateSwap, useSwapAction, useSwaps,
} from '../api';
import { SalStatus, changeRequestOptions, inputCls, isOpenRequest } from './shared';

/** Cancellation request (ADR-018): the server reads the money collected (from M12) and refuses while any was received; approval in the inbox. */
function CancelDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useCreateCancellation();
  const [type, setType] = useState<string>('CUSTOMER_REQUEST');
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('sal.cancellation.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ transactionId: tx.id, cancelType: type, reason: reason.trim() }, { onSuccess: onClose });
      }}>
        <select aria-label={t('sal.cancellation.type')} className={inputCls} value={type} onChange={(e) => setType(e.target.value)}>
          {CANCEL_TYPES.map((c) => <option key={c} value={c}>{t(`sal.cancelType.${c}`)}</option>)}
        </select>
        <Field label={t('sal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} minLength={5} maxLength={1000} required />
        <p className="text-xs text-ink-muted">{t('sal.cancellation.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('sal.cancellation.saveDraft')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Unit swap (ADR-018): the target unit is held at once for the same customer; quote it, then submit the swap for approval. */
function SwapDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useCreateSwap();
  const [search, setSearch] = useState('');
  const [propertyId, setPropertyId] = useState<number | null>(null);
  const [reason, setReason] = useState('');
  const properties = useAvailableProperties(search);
  const options = (properties.data ?? []).filter((p) => p.projectId === tx.projectId && p.id !== tx.propertyId);
  return (
    <Dialog open title={t('sal.swap.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (propertyId) m.mutate({ fromTransactionId: tx.id, toPropertyId: propertyId, reason: reason.trim() }, { onSuccess: onClose });
      }}>
        <Field label={t('sal.hold.propertySearch')} value={search} onChange={(e) => { setSearch(e.target.value); setPropertyId(null); }} />
        <select aria-label={t('sal.swap.toProperty')} className={inputCls} value={propertyId ?? ''} onChange={(e) => setPropertyId(Number(e.target.value) || null)}>
          <option value="">{t('sal.hold.pickProperty')}</option>
          {options.map((p) => <option key={p.id} value={p.id}>{p.propertyCode}</option>)}
        </select>
        <Field label={t('sal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} minLength={5} maxLength={1000} required />
        <p className="text-xs text-ink-muted">{t('sal.swap.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!propertyId || reason.trim().length < 5}>{t('sal.swap.submitCreate')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function DraftActions({ canAct, pending, error, onSubmit, onDiscard }: {
  canAct: boolean; pending: boolean; error: unknown; onSubmit: () => void; onDiscard: (reason: string) => void;
}) {
  const { t } = useTranslation();
  if (!canAct) return null;
  return (
    <span className="flex flex-wrap justify-end gap-2">
      <Button variant="primary" loading={pending} onClick={onSubmit}>{t('sal.request.submit')}</Button>
      <Button loading={pending} onClick={() => {
        const reason = window.prompt(t('sal.reason'));
        if (reason && reason.trim().length >= 5) onDiscard(reason.trim());
      }}>{t('sal.request.discard')}</Button>
      {error ? <ErrorState error={error} /> : null}
    </span>
  );
}

function CancellationRow({ c, canCreate }: { c: Cancellation; canCreate: boolean }) {
  const { t } = useTranslation();
  const m = useCancellationAction();
  return (
    <li className="flex flex-wrap items-center gap-2 border-t border-line py-2 text-sm">
      <span className="font-mono">{c.cancellationNo}</span>
      <span>{t('sal.cancellation.title')} · {t(`sal.cancelType.${c.cancelType}`)} · {c.reason}</span>
      <SalStatus status={c.status} t={t} />
      {c.completedAt && <span className="text-ink-muted">{formatDateTime(c.completedAt)}</span>}
      {c.status === 'DRAFT' && (
        <DraftActions canAct={canCreate} pending={m.isPending} error={m.error}
          onSubmit={() => m.mutate({ id: c.id, action: 'submit', rowVersion: c.rowVersion })}
          onDiscard={(reason) => m.mutate({ id: c.id, action: 'discard', rowVersion: c.rowVersion, reason })} />
      )}
    </li>
  );
}

function SwapRow({ w, txId, canCreate }: { w: UnitSwap; txId: number; canCreate: boolean }) {
  const { t } = useTranslation();
  const m = useSwapAction();
  const otherId = w.fromTransactionId === txId ? w.toTransactionId : w.fromTransactionId;
  const otherNo = w.fromTransactionId === txId ? w.toTransactionNo : w.fromTransactionNo;
  return (
    <li className="flex flex-wrap items-center gap-2 border-t border-line py-2 text-sm">
      <span className="font-mono">{w.swapNo}</span>
      <span>{t('sal.swap.title')} {w.fromPropertyCode} → {w.toPropertyCode}</span>
      <Link className="text-primary underline-offset-2 hover:underline" to={`/app/transactions/${otherId}`}>{otherNo}</Link>
      {w.toTotalPrice !== null && <span>{formatVnd(w.toTotalPrice)}</span>}
      <SalStatus status={w.status} t={t} />
      {w.status === 'DRAFT' && w.fromTransactionId === txId && (
        <DraftActions canAct={canCreate} pending={m.isPending} error={m.error}
          onSubmit={() => m.mutate({ id: w.id, action: 'submit', rowVersion: w.rowVersion })}
          onDiscard={(reason) => m.mutate({ id: w.id, action: 'discard', rowVersion: w.rowVersion, reason })} />
      )}
    </li>
  );
}

/** Cancellation and unit-swap requests of a transaction; approval happens in the approval inbox (a person, never AI). */
export function ChangeRequestsCard({ tx }: { tx: Transaction }) {
  const { t } = useTranslation();
  const canViewCancel = useCan('sal.cancellation.view');
  const canCreateCancel = useCan('sal.cancellation.create');
  const canViewSwap = useCan('sal.swap.view');
  const canCreateSwap = useCan('sal.swap.create');
  const cancellations = useCancellations(tx.id, canViewCancel);
  const swaps = useSwaps(tx.id, canViewSwap);
  const [dialog, setDialog] = useState<'cancel' | 'swap' | null>(null);
  if (!canViewCancel && !canViewSwap) return null;
  const loading = (canViewCancel && cancellations.isPending) || (canViewSwap && swaps.isPending);
  const error = cancellations.error ?? swaps.error;
  const cs = cancellations.data?.items ?? [];
  const ws = swaps.data?.items ?? [];
  const open = cs.some((c) => isOpenRequest(c.status)) || ws.some((w) => isOpenRequest(w.status));
  const options = changeRequestOptions(tx.status, tx.isActive, open);
  return (
    <Card className="mt-4" title={t('sal.request.list')} actions={(
      <span className="flex gap-2">
        {options.includes('swap') && canCreateSwap && <Button onClick={() => setDialog('swap')}>{t('sal.swap.create')}</Button>}
        {options.includes('cancel') && canCreateCancel && <Button onClick={() => setDialog('cancel')}>{t('sal.cancellation.create')}</Button>}
      </span>
    )}>
      {loading ? <Loading /> : error ? <ErrorState error={error} /> : cs.length + ws.length === 0 ? (
        <EmptyState>{t('sal.request.empty')}</EmptyState>
      ) : (
        <ul>
          {cs.map((c) => <CancellationRow key={`c${c.id}`} c={c} canCreate={canCreateCancel} />)}
          {ws.map((w) => <SwapRow key={`w${w.id}`} w={w} txId={tx.id} canCreate={canCreateSwap} />)}
        </ul>
      )}
      {open && <p className="mt-2 text-xs text-ink-muted">{t('sal.request.inboxHint')}</p>}
      {dialog === 'cancel' && <CancelDialog tx={tx} onClose={() => setDialog(null)} />}
      {dialog === 'swap' && <SwapDialog tx={tx} onClose={() => setDialog(null)} />}
    </Card>
  );
}
