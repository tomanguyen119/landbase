import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, DataTable, Dialog, ErrorState, Input, Select, useToast, type DataColumn } from '../../../design-system';
import { formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  CANCEL_TYPES, type Cancellation, type Transaction, type UnitSwap, useAvailableProperties, useCancellationAction, useCancellations, useCreateCancellation,
  useCreateSwap, useSwapAction, useSwaps,
} from '../api';
import { useReasonPrompt } from '../components/useReasonPrompt';
import { SalStatus, changeRequestOptions, isOpenRequest } from './shared';

/** Cancellation request (ADR-018): the server reads the money collected (from M12) and refuses while any was received; approval in the inbox. */
function CancelDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useCreateCancellation();
  const [type, setType] = useState<string>('CUSTOMER_REQUEST');
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('sal.cancellation.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ transactionId: tx.id, cancelType: type, reason: reason.trim() }, {
          onSuccess: (c) => { toast.show({ tone: 'success', title: t('sal.request.saved', { no: c.cancellationNo }) }); onClose(); },
        });
      }}>
        <Select label={t('sal.cancellation.type')} value={type} onChange={(e) => setType(e.target.value)}
          options={CANCEL_TYPES.map((c) => ({ value: c, label: t(`sal.cancelType.${c}`) }))} />
        <Input label={t('sal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} minLength={5} maxLength={1000} required />
        <p className="text-caption text-ink-muted">{t('sal.cancellation.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
  const toast = useToast();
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
        if (propertyId) m.mutate({ fromTransactionId: tx.id, toPropertyId: propertyId, reason: reason.trim() }, {
          onSuccess: (w) => { toast.show({ tone: 'success', title: t('sal.request.saved', { no: w.swapNo }) }); onClose(); },
        });
      }}>
        <Input label={t('sal.hold.propertySearch')} value={search} onChange={(e) => { setSearch(e.target.value); setPropertyId(null); }} />
        <Select label={t('sal.swap.toProperty')} value={propertyId ?? ''} onChange={(e) => setPropertyId(Number(e.target.value) || null)}
          placeholder={t('sal.hold.pickProperty')} options={options.map((p) => ({ value: String(p.id), label: p.propertyCode }))} />
        <Input label={t('sal.reason')} value={reason} onChange={(e) => setReason(e.target.value)} minLength={5} maxLength={1000} required />
        <p className="text-caption text-ink-muted">{t('sal.swap.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
  const askReason = useReasonPrompt();
  if (!canAct) return null;
  return (
    <div className="flex flex-col items-end gap-2">
      <span className="flex flex-wrap justify-end gap-2">
        <Button size="sm" variant="primary" loading={pending} onClick={onSubmit}>{t('sal.request.submit')}</Button>
        <Button size="sm" loading={pending} onClick={async () => {
          const reason = await askReason({ title: t('sal.request.discard'), label: t('sal.reason'), message: t('sal.reasonMin'),
            confirmLabel: t('sal.request.discard'), tone: 'danger', maxLength: 1000 });
          if (reason) onDiscard(reason);
        }}>{t('sal.request.discard')}</Button>
      </span>
      {error ? <ErrorState error={error} /> : null}
    </div>
  );
}

function CancellationActions({ c, canCreate }: { c: Cancellation; canCreate: boolean }) {
  const m = useCancellationAction();
  if (c.status !== 'DRAFT') return null;
  return (
    <DraftActions canAct={canCreate} pending={m.isPending} error={m.error}
      onSubmit={() => m.mutate({ id: c.id, action: 'submit', rowVersion: c.rowVersion })}
      onDiscard={(reason) => m.mutate({ id: c.id, action: 'discard', rowVersion: c.rowVersion, reason })} />
  );
}

function SwapActions({ w, txId, canCreate }: { w: UnitSwap; txId: number; canCreate: boolean }) {
  const m = useSwapAction();
  if (!(w.status === 'DRAFT' && w.fromTransactionId === txId)) return null;
  return (
    <DraftActions canAct={canCreate} pending={m.isPending} error={m.error}
      onSubmit={() => m.mutate({ id: w.id, action: 'submit', rowVersion: w.rowVersion })}
      onDiscard={(reason) => m.mutate({ id: w.id, action: 'discard', rowVersion: w.rowVersion, reason })} />
  );
}

type RequestRow = { kind: 'cancel'; c: Cancellation } | { kind: 'swap'; w: UnitSwap };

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
  const rows: RequestRow[] = [...cs.map((c) => ({ kind: 'cancel' as const, c })), ...ws.map((w) => ({ kind: 'swap' as const, w }))];
  const columns: DataColumn<RequestRow>[] = [
    { key: 'no', header: t('sal.request.no'), cell: (r) => <span className="num font-medium">{r.kind === 'cancel' ? r.c.cancellationNo : r.w.swapNo}</span> },
    { key: 'what', header: t('sal.request.what'), cell: (r) => {
      if (r.kind === 'cancel') return <span>{t('sal.cancellation.title')} · {t(`sal.cancelType.${r.c.cancelType}`)} · {r.c.reason}</span>;
      const w = r.w;
      const otherId = w.fromTransactionId === tx.id ? w.toTransactionId : w.fromTransactionId;
      const otherNo = w.fromTransactionId === tx.id ? w.toTransactionNo : w.fromTransactionNo;
      return (
        <span className="flex flex-wrap items-center gap-x-2">
          <span>{t('sal.swap.title')} {w.fromPropertyCode} → {w.toPropertyCode}</span>
          <Link className="num text-primary underline-offset-2 hover:underline" to={`/app/transactions/${otherId}`}>{otherNo}</Link>
        </span>
      );
    } },
    { key: 'amount', header: t('sal.price.total'), numeric: true, cell: (r) => (r.kind === 'swap' && r.w.toTotalPrice !== null ? formatVnd(r.w.toTotalPrice) : '') },
    { key: 'status', header: t('sal.statusLabel'), cell: (r) => (
      <span className="flex flex-col items-start gap-0.5">
        <SalStatus status={r.kind === 'cancel' ? r.c.status : r.w.status} t={t} />
        {r.kind === 'cancel' && r.c.completedAt && <span className="num text-caption text-ink-muted">{formatDateTime(r.c.completedAt)}</span>}
      </span>
    ) },
    { key: 'actions', header: <span className="sr-only">{t('sal.actions')}</span>, align: 'right', cell: (r) => (r.kind === 'cancel'
      ? <CancellationActions c={r.c} canCreate={canCreateCancel} />
      : <SwapActions w={r.w} txId={tx.id} canCreate={canCreateSwap} />) },
  ];
  return (
    <Card className="mt-4" padding="none" title={t('sal.request.list')} actions={(
      <span className="flex flex-wrap gap-2">
        {options.includes('swap') && canCreateSwap && <Button size="sm" onClick={() => setDialog('swap')}>{t('sal.swap.create')}</Button>}
        {options.includes('cancel') && canCreateCancel && <Button size="sm" onClick={() => setDialog('cancel')}>{t('sal.cancellation.create')}</Button>}
      </span>
    )}>
      <DataTable caption={t('sal.request.list')} columns={columns} rows={loading ? [] : rows} rowKey={(r) => (r.kind === 'cancel' ? `c${r.c.id}` : `w${r.w.id}`)}
        loading={loading} error={error ?? undefined} empty={t('sal.request.empty')} />
      {open && <p className="border-t border-line px-4 py-2 text-caption text-ink-muted">{t('sal.request.inboxHint')}</p>}
      {dialog === 'cancel' && <CancelDialog tx={tx} onClose={() => setDialog(null)} />}
      {dialog === 'swap' && <SwapDialog tx={tx} onClose={() => setDialog(null)} />}
    </Card>
  );
}
