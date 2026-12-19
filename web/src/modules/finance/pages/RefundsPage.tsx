import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { METHODS, parseMoney, REFUND_REASONS, REQUEST_STATUSES, useCreateRefund, useCreateRequest, useRefundAction, useRefunds, type Refund } from '../api';
import { FinBadge, inputCls } from './shared';

/**
 * Customer refunds (ADR-097): the amount comes from the case file (never computed here – the legal / accounting basis is the chief accountant's),
 * approval in the workflow inbox by someone other than the author, then a payment request pays it to the account approved on the refund.
 */
export function RefundsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const list = useRefunds(status || undefined);
  const canRequest = useCan('fin.refund.request');
  return (
    <>
      <PageHeader title={t('fin.refundsTitle')}><p className="text-sm text-ink-muted">{t('fin.refundsHint')}</p></PageHeader>
      <div className="grid gap-4 lg:grid-cols-3">
        <Card className="lg:col-span-2" title={t('fin.refunds')} actions={
          <select className={inputCls} aria-label={t('fin.status')} value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">{t('fin.allStatuses')}</option>{REQUEST_STATUSES.map((s) => <option key={s} value={s}>{t(`fin.value.${s}`)}</option>)}</select>}>
          {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('fin.noRefunds')}</EmptyState> : (
            <div className="space-y-3">{list.data.map((r) => <RefundRow key={r.id} r={r} />)}</div>
          )}
        </Card>
        {canRequest && <NewRefundCard />}
      </div>
    </>
  );
}

function RefundRow({ r }: { r: Refund }) {
  const { t } = useTranslation();
  const canRequest = useCan('fin.refund.request');
  const canPayRequest = useCan('fin.payment.request');
  const act = useRefundAction();
  const pay = useCreateRequest();
  const [reason, setReason] = useState('');
  const left = r.amount - r.requested;
  return (
    <div className="rounded border border-line p-3 text-sm">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div><span className="font-mono">{r.refundNo}</span> · {r.customerName ?? r.payeeName} · {t(`fin.reasonType.${r.reasonType}`)}</div>
        <FinBadge value={r.status} t={t} />
      </div>
      <p className="mt-1">{r.reason}</p>
      <p className="mt-1">{t('fin.amount')}: <strong>{formatVnd(r.amount)}</strong> · {t(`fin.value.${r.method}`)}
        {r.bankAccountNo && <> · <span className="font-mono">{r.bankName} {r.bankAccountNo} {r.bankAccountName}</span></>}</p>
      {r.receivedForTransaction !== null && <p className="text-xs text-ink-muted">{t('fin.receivedForTx', { amount: formatVnd(r.receivedForTransaction) })}</p>}
      <p className="text-xs text-ink-muted">{t('fin.refundProgress', { requested: formatVnd(r.requested), paid: formatVnd(r.paid) })}</p>
      {r.statusReason && <p className="text-xs">{r.statusReason}</p>}
      {[act, pay].map((m, n) => m.isError && <ErrorState key={n} error={m.error} />)}
      <div className="mt-2 flex flex-wrap items-center gap-2">
        {canRequest && r.status === 'DRAFT' && <Button type="button" variant="primary" disabled={act.isPending}
          onClick={() => act.mutate({ id: r.id, action: 'submit', rowVersion: r.rowVersion })}>{t('fin.submit')}</Button>}
        {canPayRequest && r.status === 'APPROVED' && left > 0 && <Button type="button" variant="primary" disabled={pay.isPending}
          onClick={() => pay.mutate({ payeeType: 'CUSTOMER', refundId: r.id, purpose: `${t('fin.refundPurpose')} ${r.refundNo}`, method: r.method })}>
          {t('fin.requestPayment')}</Button>}
        {pay.isSuccess && <span className="text-success">{t('fin.requestCreated', { no: pay.data.requestNo })}</span>}
        {canRequest && ['DRAFT', 'PENDING_APPROVAL', 'APPROVED'].includes(r.status) && r.requested === 0 && <>
          <input className={`${inputCls} flex-1`} placeholder={t('fin.reasonPlaceholder')} value={reason} onChange={(e) => setReason(e.target.value)} />
          <Button type="button" variant="danger" disabled={reason.trim().length < 5 || act.isPending}
            onClick={() => act.mutate({ id: r.id, action: 'cancel', rowVersion: r.rowVersion, reason })}>{t('fin.cancel')}</Button></>}
      </div>
    </div>
  );
}

function NewRefundCard() {
  const { t } = useTranslation();
  const create = useCreateRefund();
  const empty = { customerId: '', transactionId: '', contractId: '', reasonType: 'CANCELLATION', reason: '', amount: '', method: 'BANK_TRANSFER', payeeName: '',
    bankName: '', bankAccountNo: '', bankAccountName: '' };
  const [f, setF] = useState(empty);
  const set = (k: keyof typeof empty) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const id = (s: string) => (s.trim() ? Number(s) : undefined);
  return (
    <Card title={t('fin.newRefund')}>
      <form className="space-y-2 text-sm" onSubmit={(e) => {
        e.preventDefault();
        create.mutate({ ...f, customerId: id(f.customerId), transactionId: id(f.transactionId), contractId: id(f.contractId), amount: parseMoney(f.amount) },
          { onSuccess: () => setF(empty) });
      }}>
        {create.isError && <ErrorState error={create.error} />}
        <label className="block">{t('fin.customerId')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.customerId} onChange={set('customerId')} /></label>
        <label className="block">{t('fin.transactionId')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.transactionId} onChange={set('transactionId')} /></label>
        <label className="block">{t('fin.contractId')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.contractId} onChange={set('contractId')} /></label>
        <label className="block">{t('fin.reasonTypeLabel')}<select className={`${inputCls} w-full`} value={f.reasonType} onChange={set('reasonType')}>
          {REFUND_REASONS.map((r) => <option key={r} value={r}>{t(`fin.reasonType.${r}`)}</option>)}</select></label>
        <label className="block">{t('fin.reason')}<textarea className={`${inputCls} w-full`} rows={2} value={f.reason} onChange={set('reason')} /></label>
        <label className="block">{t('fin.amount')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.amount} onChange={set('amount')} /></label>
        <label className="block">{t('fin.method')}<select className={`${inputCls} w-full`} value={f.method} onChange={set('method')}>
          {METHODS.map((m) => <option key={m} value={m}>{t(`fin.value.${m}`)}</option>)}</select></label>
        <label className="block">{t('fin.payeeName')}<input className={`${inputCls} w-full`} value={f.payeeName} onChange={set('payeeName')} /></label>
        {f.method === 'BANK_TRANSFER' && <>
          <label className="block">{t('fin.bankName')}<input className={`${inputCls} w-full`} value={f.bankName} onChange={set('bankName')} /></label>
          <label className="block">{t('fin.bankAccountNo')}<input className={`${inputCls} w-full`} value={f.bankAccountNo} onChange={set('bankAccountNo')} /></label>
          <label className="block">{t('fin.bankAccountName')}<input className={`${inputCls} w-full`} value={f.bankAccountName} onChange={set('bankAccountName')} /></label>
        </>}
        <Button type="submit" variant="primary" disabled={!f.customerId || f.reason.trim().length < 5 || parseMoney(f.amount) <= 0 || !f.payeeName || create.isPending}>
          {t('fin.save')}</Button>
        <p className="text-xs text-ink-muted">{t('fin.refundNote')}</p>
      </form>
    </Card>
  );
}
