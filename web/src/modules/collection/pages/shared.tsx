import { Fragment, useState } from 'react';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Dialog, ErrorState, Field, cx } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { RECEIPT_CHANNELS, type Receipt, type ReceiptAllocation, useAllocate, useCreateReceipt, useReceiptAction, useReverseAllocation, useSchedules } from '../api';
import { allocationError, canReverse, receiptActions, receiptInputError } from '../logic';
import { DateField } from '../../../design-system/DateInput';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  PENDING_CONFIRMATION: 'bg-warning-soft text-warning-fg', CONFIRMED: 'bg-success-soft text-success-fg', CANCELLED: 'bg-surface-2 text-ink-muted',
  ACTIVE: 'bg-info-soft text-info-fg', CLOSED: 'bg-surface-2 text-ink-muted', SUPERSEDED: 'bg-surface-2 text-ink-muted',
  NOT_DUE: 'bg-surface-2 text-ink-muted', DUE: 'bg-warning-soft text-warning-fg', PARTIALLY_PAID: 'bg-info-soft text-info-fg', PAID: 'bg-success-soft text-success-fg',
  OVERDUE: 'bg-danger-soft text-danger-fg', WAIVED: 'bg-surface-2 text-ink-muted',
};

/**
 * What an open installment's status and the line under its due date say, kept consistent. The stored status is refreshed by a daily job, while
 * the days past due are counted live, so an installment can still read "Chưa đến hạn" the day after its due date: it is then shown as "Đến hạn"
 * (never "Quá hạn" – that depends on the grace days the job applies). The note: "quá hạn N ngày" only when the status is overdue, "đến hạn N ngày
 * trước" when it is due within grace, "còn N ngày" in the month before the due date.
 */
export function dueState(i: { status: string; dueDate: string | null; daysPastDue: number }, today: Date = new Date()):
  { status: string; note: { key: 'daysPastDue' | 'dueAgo' | 'dueToday' | 'dueIn'; days: number } | null } {
  const status = i.status === 'NOT_DUE' && i.daysPastDue > 0 ? 'DUE' : i.status;
  if (!i.dueDate) return { status, note: null };
  if (i.daysPastDue > 0) return { status, note: { key: status === 'OVERDUE' ? 'daysPastDue' : 'dueAgo', days: i.daysPastDue } };
  const [y, m, d] = i.dueDate.slice(0, 10).split('-').map(Number);
  const days = Math.round((Date.UTC(y!, m! - 1, d!) - Date.UTC(today.getFullYear(), today.getMonth(), today.getDate())) / 86_400_000);
  if (days < 0 || days > 30) return { status, note: null };   // a countdown only for the coming month
  if (days === 0) return { status: status === 'NOT_DUE' ? 'DUE' : status, note: { key: 'dueToday', days: 0 } };
  return { status, note: { key: 'dueIn', days } };
}

export function ColStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('lb-pill', tone[status] ?? 'bg-surface-2')}>{t(`col.status.${status}`, { defaultValue: status })}</span>;
}

/** Records money received (pending): a second person confirms it against the bank statement or the cash count. */
export function ReceiptDialog({ transactionId, onClose }: { transactionId: number; onClose: () => void }) {
  const { t } = useTranslation();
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
          description: description.trim() || undefined }, { onSuccess: onClose });
      }}>
        <select aria-label={t('col.receipt.channel')} className={inputCls} value={channel} onChange={(e) => setChannel(e.target.value)}>
          {RECEIPT_CHANNELS.map((c) => <option key={c} value={c}>{t(`col.channel.${c}`)}</option>)}
        </select>
        <Field label={t('col.receipt.amount')} inputMode="numeric" value={amount} onChange={(e) => setAmount(e.target.value.replace(/[^\d]/g, ''))} required />
        {amount && Number(amount) > 0 && <p className="text-xs text-ink-muted">{formatVnd(Number(amount))}</p>}
        {channel === 'BANK_TRANSFER' && (
          <Field label={t('col.receipt.bankReference')} value={bankReference} onChange={(e) => setBankReference(e.target.value)} maxLength={100} required />
        )}
        <DateField label={t('col.receipt.receivedDate')} max={businessToday()} value={receivedDate} onChange={(e) => setReceivedDate(e.target.value)} required />
        <Field label={t('col.receipt.description')} value={description} onChange={(e) => setDescription(e.target.value)} maxLength={500} />
        <p className="text-xs text-ink-muted">{t('col.receipt.hint')}</p>
        {error && amount && <p className="text-xs text-danger">{t(error)}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  const [allocating, setAllocating] = useState(false);
  const actions = receiptActions(r.status, r.createdBy, me?.userId ?? null, perms);
  const result = m.data?.deposits[0];
  return (
    <span className="flex flex-wrap justify-end gap-2">
      {canAllocate && r.status === 'CONFIRMED' && r.unallocated > 0 && r.transactionId !== null && (
        <Button onClick={() => setAllocating(true)}>{t('col.allocate.action')}</Button>
      )}
      {allocating && r.transactionId !== null && <AllocateDialog receipt={r} transactionId={r.transactionId} onClose={() => setAllocating(false)} />}
      {m.data?.allocationNote && <span className="text-xs text-warning">{m.data.allocationNote}</span>}
      {actions.includes('confirm') && (
        <Button variant="primary" loading={m.isPending} onClick={() => { if (window.confirm(t('col.receipt.confirmAsk'))) m.mutate({ id: r.id, action: 'confirm' }); }}>
          {t('col.receipt.confirm')}
        </Button>
      )}
      {actions.includes('cancel') && (
        <Button loading={m.isPending} onClick={() => {
          const reason = window.prompt(t('col.receipt.cancelReason'));
          if (reason && reason.trim().length >= 5) m.mutate({ id: r.id, action: 'cancel', reason: reason.trim() });
        }}>{t('col.receipt.cancel')}</Button>
      )}
      {result?.note && <span className="text-xs text-warning">{t('col.receipt.stayedBooked')}: {result.note}</span>}
      {m.isError && <ErrorState error={m.error} />}
    </span>
  );
}

/** Receipts table; the transaction column links to the deal unless the table already sits on it. */
export function ReceiptTable({ items, showTransaction }: { items: Receipt[]; showTransaction: boolean }) {
  const { t } = useTranslation();
  return (
    <>
    {/* phones: one stacked card per receipt (amount first), the same actions and allocation lines */}
    <ul className="divide-y divide-line text-sm md:hidden">
      {items.map((r) => (
        <li key={r.id} className="py-3 first:pt-1">
          <div className="flex items-start justify-between gap-3">
            <span className="min-w-0">
              <span className="block font-mono font-medium text-ink">{r.receiptNo}</span>
              <span className="mt-0.5 block truncate text-xs text-ink-muted">
                {[r.payerName, t(`col.channel.${r.receiptChannel}`), formatDate(r.receivedDate)].filter(Boolean).join(' · ')}
              </span>
            </span>
            <ColStatus status={r.status} t={t} />
          </div>
          <div className="mt-1.5 flex items-baseline justify-between gap-3">
            <span className="text-base font-semibold tabular-nums text-ink">{formatVnd(r.amount)}</span>
            {showTransaction && r.transactionId && (
              <Link className="text-xs text-link underline-offset-2 hover:underline" to={`/app/transactions/${r.transactionId}`}>{r.transactionNo}</Link>
            )}
          </div>
          {r.status === 'CONFIRMED' && r.unallocated > 0 && <div className="text-xs text-warning">{t('col.receipt.unallocated')} {formatVnd(r.unallocated)}</div>}
          {r.bankReference && <div className="mt-0.5 break-all font-mono text-xs text-ink-subtle">{r.bankReference}</div>}
          {r.cancelReason && <div className="text-xs text-ink-muted">{r.cancelReason}</div>}
          {r.allocations.length > 0 && <div className="mt-2"><AllocationLines lines={r.allocations} /></div>}
          <div className="mt-2 empty:hidden"><ReceiptActions r={r} /></div>
        </li>
      ))}
    </ul>
    <div className="hidden overflow-x-auto md:block">
      <table className="w-full text-sm">
        <thead className="bg-surface-2 text-left text-ink-muted">
          <tr>
            <th className="px-3 py-2 font-medium">{t('col.receipt.no')}</th>
            {showTransaction && <th className="px-3 py-2 font-medium">{t('col.receipt.transaction')}</th>}
            <th className="px-3 py-2 font-medium">{t('col.receipt.channel')}</th>
            <th className="px-3 py-2 font-medium">{t('col.receipt.receivedDate')}</th>
            <th className="px-3 py-2 text-right font-medium">{t('col.receipt.amount')}</th>
            <th className="px-3 py-2 text-right font-medium">{t('col.receipt.allocated')}</th>
            <th className="px-3 py-2 font-medium">{t('col.statusLabel')}</th>
            <th className="px-3 py-2" />
          </tr>
        </thead>
        <tbody>
          {items.map((r) => (
            <Fragment key={r.id}>
            <tr className="border-t border-line align-top">
              <td className="px-3 py-2">
                <span className="font-mono">{r.receiptNo}</span>
                {r.payerName && <div className="text-xs text-ink-muted">{r.payerName}</div>}
              </td>
              {showTransaction && (
                <td className="px-3 py-2">
                  {r.transactionId && <Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${r.transactionId}`}>{r.transactionNo}</Link>}
                </td>
              )}
              <td className="px-3 py-2">{t(`col.channel.${r.receiptChannel}`)}{r.bankReference && <div className="font-mono text-xs">{r.bankReference}</div>}</td>
              <td className="px-3 py-2">{formatDate(r.receivedDate)}</td>
              <td className="px-3 py-2 text-right">{formatVnd(r.amount)}</td>
              <td className="px-3 py-2 text-right">
                {formatVnd(r.allocatedAmount)}
                {r.status === 'CONFIRMED' && r.unallocated > 0 && <div className="text-xs text-warning">{t('col.receipt.unallocated')} {formatVnd(r.unallocated)}</div>}
              </td>
              <td className="px-3 py-2">
                <ColStatus status={r.status} t={t} />
                {r.confirmedAt && <div className="text-xs text-ink-muted">{formatDateTime(r.confirmedAt)}</div>}
                {r.cancelReason && <div className="text-xs text-ink-muted">{r.cancelReason}</div>}
              </td>
              <td className="px-3 py-2"><ReceiptActions r={r} /></td>
            </tr>
            {r.allocations.length > 0 && (
              <tr className="align-top">
                <td colSpan={showTransaction ? 8 : 7} className="px-3 pb-2"><AllocationLines lines={r.allocations} /></td>
              </tr>
            )}
            </Fragment>
          ))}
        </tbody>
      </table>
    </div>
    </>
  );
}

/** How a receipt's money went to installments: each line with its method; a reversal is a negative line pointing at the line it undoes. */
function AllocationLines({ lines }: { lines: ReceiptAllocation[] }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const perm = useCan('col.allocation.reverse');
  const m = useReverseAllocation();
  return (
    <div className="rounded-md bg-surface-2 px-3 py-1 text-xs">
      {lines.map((a) => (
        <div key={a.id} className={cx('flex flex-wrap items-center gap-2 py-0.5', a.reversed && 'text-ink-muted line-through')}>
          <span>{a.seqNo}. {a.installmentName}</span>
          <span className={cx('font-medium', a.amount < 0 && 'text-danger')}>{formatVnd(a.amount)}</span>
          <span className="text-ink-muted">{t(`col.allocate.method.${a.method}`, { defaultValue: a.method })} · {formatDateTime(a.allocatedAt)}</span>
          {a.note && <span className="text-ink-muted">“{a.note}”</span>}
          {canReverse(a, a.component === 'DEPOSIT', me?.userId ?? null, perm) && (
            <Button loading={m.isPending} onClick={() => {
              const reason = window.prompt(t('col.allocate.reverseReason'));
              if (reason && reason.trim().length >= 5) m.mutate({ allocationId: a.id, reason: reason.trim() });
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
          note: note.trim() || undefined }, { onSuccess: onClose });
      }}>
        <p className="text-sm">{t('col.allocate.available', { amount: formatVnd(receipt.unallocated) })}</p>
        {schedules.isError && <ErrorState error={schedules.error} />}
        {open.length === 0 && !schedules.isPending && <p className="text-sm text-ink-muted">{t('col.allocate.none')}</p>}
        {open.map((i) => (
          <label key={i.id} className="flex items-center justify-between gap-3 text-sm">
            <span>
              {i.seqNo}. {i.installmentName}
              <span className="block text-xs text-ink-muted">
                {i.dueDate ? formatDate(i.dueDate) : '—'} · {t('col.installment.outstanding')} {formatVnd(i.outstanding)}
              </span>
            </span>
            <input aria-label={`${i.seqNo}. ${i.installmentName}`} inputMode="numeric" className={cx(inputCls, 'w-40 text-right')} value={amounts[i.id] ?? ''}
              onChange={(e) => setAmounts((a) => ({ ...a, [i.id]: e.target.value.replace(/[^\d]/g, '') }))} />
          </label>
        ))}
        <Field label={t('col.allocate.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
        <p className="text-xs text-ink-muted">{t('col.allocate.hint')}</p>
        {error && rows.some((r) => r.amount) && <p className="text-xs text-danger">{t(error)}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!!error}>{t('col.allocate.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
