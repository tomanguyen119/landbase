import { useState } from 'react';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Dialog, ErrorState, Field, cx } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { RECEIPT_CHANNELS, type Receipt, useCreateReceipt, useReceiptAction } from '../api';
import { receiptActions, receiptInputError } from '../logic';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  PENDING_CONFIRMATION: 'bg-warning-soft text-warning', CONFIRMED: 'bg-success-soft text-success', CANCELLED: 'bg-surface-2 text-ink-muted',
  ACTIVE: 'bg-info-soft text-info', CLOSED: 'bg-surface-2 text-ink-muted', SUPERSEDED: 'bg-surface-2 text-ink-muted',
  NOT_DUE: 'bg-surface-2 text-ink-muted', DUE: 'bg-warning-soft text-warning', PARTIALLY_PAID: 'bg-info-soft text-info', PAID: 'bg-success-soft text-success',
  OVERDUE: 'bg-danger-soft text-danger', WAIVED: 'bg-surface-2 text-ink-muted',
};

export function ColStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`col.status.${status}`, { defaultValue: status })}</span>;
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
        <Field label={t('col.receipt.receivedDate')} type="date" max={businessToday()} value={receivedDate} onChange={(e) => setReceivedDate(e.target.value)} required />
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
  const m = useReceiptAction();
  const actions = receiptActions(r.status, r.createdBy, me?.userId ?? null, perms);
  const result = m.data?.deposits[0];
  return (
    <span className="flex flex-wrap justify-end gap-2">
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
    <div className="overflow-x-auto">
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
            <tr key={r.id} className="border-t border-line align-top">
              <td className="px-3 py-2">
                <span className="font-mono">{r.receiptNo}</span>
                {r.payerName && <div className="text-xs text-ink-muted">{r.payerName}</div>}
              </td>
              {showTransaction && (
                <td className="px-3 py-2">
                  {r.transactionId && <Link className="text-primary underline-offset-2 hover:underline" to={`/app/transactions/${r.transactionId}`}>{r.transactionNo}</Link>}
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
          ))}
        </tbody>
      </table>
    </div>
  );
}
