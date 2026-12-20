import { Fragment, useState } from 'react';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  Badge, Button, DatePicker, Dialog, EmptyState, ErrorState, Input, Select, cx, focusRing, useConfirm, useToast, type Tone,
} from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { RECEIPT_CHANNELS, type Receipt, type ReceiptAllocation, useAllocate, useCreateReceipt, useReceiptAction, useReverseAllocation, useSchedules } from '../api';
import { allocationError, canReverse, receiptActions, receiptInputError } from '../logic';
import { useReasonPrompt } from '../components/useReasonPrompt';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

/** Status → badge tone (the text carries the meaning; the tone only reinforces it). */
const tone: Record<string, Tone> = {
  PENDING_CONFIRMATION: 'warning', CONFIRMED: 'success', CANCELLED: 'neutral', ACTIVE: 'info', CLOSED: 'neutral', SUPERSEDED: 'neutral',
  NOT_DUE: 'neutral', DUE: 'warning', PARTIALLY_PAID: 'info', PAID: 'success', OVERDUE: 'danger', WAIVED: 'neutral',
};

export function ColStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`col.status.${status}`, { defaultValue: status })}</Badge>;
}

/** Records money received (pending): a second person confirms it against the bank statement or the cash count. */
export function ReceiptDialog({ transactionId, onClose }: { transactionId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useCreateReceipt();
  const [channel, setChannel] = useState<string>('BANK_TRANSFER');
  const [amount, setAmount] = useState('');
  const [bankReference, setBankReference] = useState('');
  const [receivedDate, setReceivedDate] = useState(businessToday());
  const [description, setDescription] = useState('');
  const error = receiptInputError({ channel, amount, bankReference, receivedDate }, businessToday());
  return (
    <Dialog open title={t('col.receipt.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (error) return;
        m.mutate({ transactionId, receiptChannel: channel, receivedDate, amount: Number(amount), bankReference: bankReference.trim() || undefined,
          description: description.trim() || undefined }, {
          onSuccess: (r) => { toast.show({ tone: 'success', title: t('col.receipt.saved', { no: r.receiptNo }), description: t('col.receipt.savedHint') }); onClose(); },
        });
      }}>
        <Select label={t('col.receipt.channel')} value={channel} onChange={(e) => setChannel(e.target.value)}
          options={RECEIPT_CHANNELS.map((c) => ({ value: c, label: t(`col.channel.${c}`) }))} />
        <Input label={t('col.receipt.amount')} inputMode="numeric" numeric suffix="₫" value={amount} onChange={(e) => setAmount(e.target.value.replace(/[^\d]/g, ''))} required
          hint={amount && Number(amount) > 0 ? formatVnd(Number(amount)) : undefined} />
        {channel === 'BANK_TRANSFER' && (
          <Input label={t('col.receipt.bankReference')} value={bankReference} onChange={(e) => setBankReference(e.target.value)} maxLength={100} required />
        )}
        <DatePicker label={t('col.receipt.receivedDate')} max={businessToday()} value={receivedDate} onChange={setReceivedDate} required />
        <Input label={t('col.receipt.description')} value={description} onChange={(e) => setDescription(e.target.value)} maxLength={500} />
        <p className="text-caption text-ink-muted">{t('col.receipt.hint')}</p>
        {error && amount && <p role="alert" className="text-caption text-danger-fg">{t(error)}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!!error}>{t('col.receipt.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function ReceiptActions({ r }: { r: Receipt }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const perms = { confirm: useCan('pay.receipt.confirm'), create: useCan('pay.receipt.create') };
  const canAllocate = useCan('col.receipt.allocate');
  const m = useReceiptAction();
  const { confirm } = useConfirm();
  const askReason = useReasonPrompt();
  const [allocating, setAllocating] = useState(false);
  const actions = receiptActions(r.status, r.createdBy, me?.userId ?? null, perms);
  const result = m.data?.deposits[0];
  return (
    <span className="flex flex-wrap items-center justify-end gap-2">
      {canAllocate && r.status === 'CONFIRMED' && r.unallocated > 0 && r.transactionId !== null && (
        <Button size="sm" onClick={() => setAllocating(true)}>{t('col.allocate.action')}</Button>
      )}
      {allocating && r.transactionId !== null && <AllocateDialog receipt={r} transactionId={r.transactionId} onClose={() => setAllocating(false)} />}
      {m.data?.allocationNote && <span className="text-caption text-warning-fg">{m.data.allocationNote}</span>}
      {actions.includes('confirm') && (
        <Button size="sm" variant="primary" loading={m.isPending} onClick={async () => {
          if (await confirm({ title: t('col.receipt.confirmAsk'), message: <ReceiptSummary r={r} />, confirmLabel: t('col.receipt.confirm') })) {
            m.mutate({ id: r.id, action: 'confirm' });
          }
        }}>
          {t('col.receipt.confirm')}
        </Button>
      )}
      {actions.includes('cancel') && (
        <Button size="sm" loading={m.isPending} onClick={async () => {
          const reason = await askReason({ title: t('col.receipt.cancel'), label: t('col.receipt.cancelReason'), message: t('col.reasonMin'),
            confirmLabel: t('col.receipt.cancel'), tone: 'danger', maxLength: 500 });
          if (reason) m.mutate({ id: r.id, action: 'cancel', reason });
        }}>{t('col.receipt.cancel')}</Button>
      )}
      {result?.note && <span className="text-caption text-warning-fg">{t('col.receipt.stayedBooked')}: {result.note}</span>}
      {m.isError && <ErrorState error={m.error} />}
    </span>
  );
}

/** What the second person checks before confirming: number, payer, channel, bank reference, date and amount – all as recorded. */
function ReceiptSummary({ r }: { r: Receipt }) {
  const { t } = useTranslation();
  return (
    <dl className="mt-1 grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5 text-sm">
      <dt className="text-ink-muted">{t('col.receipt.no')}</dt><dd className="num text-ink">{r.receiptNo}</dd>
      {r.payerName && <><dt className="text-ink-muted">{t('col.receipt.payer')}</dt><dd className="text-ink">{r.payerName}</dd></>}
      <dt className="text-ink-muted">{t('col.receipt.channel')}</dt><dd className="text-ink">{t(`col.channel.${r.receiptChannel}`)}</dd>
      {r.bankReference && <><dt className="text-ink-muted">{t('col.receipt.bankReference')}</dt><dd className="num break-all text-ink">{r.bankReference}</dd></>}
      <dt className="text-ink-muted">{t('col.receipt.receivedDate')}</dt><dd className="num text-ink">{formatDate(r.receivedDate)}</dd>
      <dt className="text-ink-muted">{t('col.receipt.amount')}</dt><dd className="num font-semibold text-ink">{formatVnd(r.amount)}</dd>
    </dl>
  );
}

const th = 'sticky top-0 z-10 border-b border-line bg-surface/95 px-3 py-2 text-caption font-medium text-ink-muted backdrop-blur';

/**
 * Receipts table; the transaction column links to the deal unless the table already sits on it. Hand-written (not DataTable) because each receipt
 * carries its allocation lines as a sub-row – same look as DataTable (sticky header, caption, tabular right-aligned money).
 */
export function ReceiptTable({ items, showTransaction, caption }: { items: Receipt[]; showTransaction: boolean; caption?: string }) {
  const { t } = useTranslation();
  if (items.length === 0) return <EmptyState size="sm">{t('col.receipt.empty')}</EmptyState>;
  return (
    <div className="overflow-x-auto scrollbar-thin">
      <table className="lc-table w-full border-separate border-spacing-0 text-sm">
        <caption className="sr-only">{caption ?? t('col.receipt.list')}</caption>
        <thead>
          <tr>
            <th scope="col" className={cx(th, 'text-left')}>{t('col.receipt.no')}</th>
            {showTransaction && <th scope="col" className={cx(th, 'text-left')}>{t('col.receipt.transaction')}</th>}
            <th scope="col" className={cx(th, 'text-left')}>{t('col.receipt.channel')}</th>
            <th scope="col" className={cx(th, 'text-right')}>{t('col.receipt.receivedDate')}</th>
            <th scope="col" className={cx(th, 'text-right')}>{t('col.receipt.amount')}</th>
            <th scope="col" className={cx(th, 'text-right')}>{t('col.receipt.allocated')}</th>
            <th scope="col" className={cx(th, 'text-left')}>{t('col.statusLabel')}</th>
            <th scope="col" className={th}><span className="sr-only">{t('col.actions')}</span></th>
          </tr>
        </thead>
        <tbody>
          {items.map((r) => (
            <Fragment key={r.id}>
            <tr className={cx('align-top', r.allocations.length === 0 && '[&>td]:border-b [&>td]:border-line')}>
              <td className="px-3 py-2">
                <span className="num font-medium text-ink">{r.receiptNo}</span>
                {r.payerName && <div className="text-caption text-ink-muted">{r.payerName}</div>}
              </td>
              {showTransaction && (
                <td className="px-3 py-2">
                  {r.transactionId && <Link className={cx('num rounded-sm text-primary underline-offset-2 hover:underline', focusRing)} to={`/app/transactions/${r.transactionId}`}>{r.transactionNo}</Link>}
                </td>
              )}
              <td className="px-3 py-2">{t(`col.channel.${r.receiptChannel}`)}{r.bankReference && <div className="num break-all text-caption text-ink-muted">{r.bankReference}</div>}</td>
              <td className="num whitespace-nowrap px-3 py-2 text-right">{formatDate(r.receivedDate)}</td>
              <td className="num whitespace-nowrap px-3 py-2 text-right font-medium text-ink">{formatVnd(r.amount)}</td>
              <td className="num whitespace-nowrap px-3 py-2 text-right">
                {formatVnd(r.allocatedAmount)}
                {r.status === 'CONFIRMED' && r.unallocated > 0 && <div className="text-caption text-warning-fg">{t('col.receipt.unallocated')} {formatVnd(r.unallocated)}</div>}
              </td>
              <td className="px-3 py-2">
                <ColStatus status={r.status} t={t} />
                {r.confirmedAt && <div className="num mt-0.5 text-caption text-ink-muted">{formatDateTime(r.confirmedAt)}</div>}
                {r.cancelReason && <div className="text-caption text-ink-muted">{r.cancelReason}</div>}
              </td>
              <td className="px-3 py-2"><ReceiptActions r={r} /></td>
            </tr>
            {r.allocations.length > 0 && (
              <tr className="align-top [&>td]:border-b [&>td]:border-line">
                <td colSpan={showTransaction ? 8 : 7} className="px-3 pb-2"><AllocationLines lines={r.allocations} /></td>
              </tr>
            )}
            </Fragment>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** How a receipt's money went to installments: each line with its method; a reversal is a negative line pointing at the line it undoes. */
function AllocationLines({ lines }: { lines: ReceiptAllocation[] }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const perm = useCan('col.allocation.reverse');
  const m = useReverseAllocation();
  const askReason = useReasonPrompt();
  return (
    <div className="rounded-md bg-surface-2 px-3 py-1.5 text-caption" aria-label={t('col.allocate.linesLabel')}>
      {lines.map((a) => (
        <div key={a.id} className={cx('flex flex-wrap items-center gap-2 py-0.5', a.reversed && 'text-ink-muted line-through')}>
          <span>{a.seqNo}. {a.installmentName}</span>
          <span className={cx('num font-medium', a.amount < 0 && 'text-danger')}>{formatVnd(a.amount)}</span>
          <span className="text-ink-muted">{t(`col.allocate.method.${a.method}`, { defaultValue: a.method })} · <span className="num">{formatDateTime(a.allocatedAt)}</span></span>
          {a.note && <span className="text-ink-muted">“{a.note}”</span>}
          {canReverse(a, a.component === 'DEPOSIT', me?.userId ?? null, perm) && (
            <Button size="sm" loading={m.isPending} onClick={async () => {
              const reason = await askReason({ title: t('col.allocate.reverse'), label: t('col.allocate.reverseReason'), message: t('col.reasonMin'),
                confirmLabel: t('col.allocate.reverse'), tone: 'danger', maxLength: 500 });
              if (reason) m.mutate({ allocationId: a.id, reason });
            }}>{t('col.allocate.reverse')}</Button>
          )}
        </div>
      ))}
      {m.isError && <ErrorState error={m.error} />}
    </div>
  );
}

/** Allocation by hand of a confirmed receipt's unallocated money to open installments of the deal's current schedule (another person than the seller). */
function AllocateDialog({ receipt, transactionId, onClose }: { receipt: Receipt; transactionId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const schedules = useSchedules(transactionId);
  const toast = useToast();
  const m = useAllocate();
  const [amounts, setAmounts] = useState<Record<number, string>>({});
  const [note, setNote] = useState('');
  const open = (schedules.data?.find((s) => s.isCurrent && s.status === 'ACTIVE')?.installments ?? [])
    .filter((i) => !['PAID', 'WAIVED', 'CANCELLED'].includes(i.status) && i.outstanding > 0);
  const rows = open.map((i) => ({ installmentId: i.id, amount: amounts[i.id] ?? '', outstanding: i.outstanding }));
  const error = allocationError(rows, receipt.unallocated);
  return (
    <Dialog open title={t('col.allocate.title', { no: receipt.receiptNo })} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (error) return;
        m.mutate({ id: receipt.id, lines: rows.filter((r) => r.amount.trim() !== '').map((r) => ({ installmentId: r.installmentId, amount: Number(r.amount) })),
          note: note.trim() || undefined }, {
          onSuccess: () => { toast.show({ tone: 'success', title: t('col.allocate.saved', { no: receipt.receiptNo }) }); onClose(); },
        });
      }}>
        <p className="num text-sm text-ink">{t('col.allocate.available', { amount: formatVnd(receipt.unallocated) })}</p>
        {schedules.isError && <ErrorState error={schedules.error} />}
        {open.length === 0 && !schedules.isPending && <p className="text-sm text-ink-muted">{t('col.allocate.none')}</p>}
        {open.map((i) => (
          <div key={i.id} className="flex flex-wrap items-center justify-between gap-3 border-b border-line pb-2 text-sm last-of-type:border-0">
            <span>
              {i.seqNo}. {i.installmentName}
              <span className="num block text-caption text-ink-muted">
                {i.dueDate ? formatDate(i.dueDate) : '—'} · {t('col.installment.outstanding')} {formatVnd(i.outstanding)}
              </span>
            </span>
            <Input label={`${i.seqNo}. ${i.installmentName}`} hideLabel inputMode="numeric" numeric suffix="₫" className="w-44" value={amounts[i.id] ?? ''}
              onChange={(e) => setAmounts((a) => ({ ...a, [i.id]: e.target.value.replace(/[^\d]/g, '') }))} />
          </div>
        ))}
        <Input label={t('col.allocate.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
        <p className="text-caption text-ink-muted">{t('col.allocate.hint')}</p>
        {error && rows.some((r) => r.amount) && <p role="alert" className="text-caption text-danger-fg">{t(error)}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!!error}>{t('col.allocate.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
