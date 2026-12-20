import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Input, Loading, PageHeader, Select, Textarea, useToast } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { ContractPicker, CustomerPicker, SalesTransactionPicker } from '../../../platform/pickers';
import type { ComboOption } from '../../../design-system/Combobox';
import { METHODS, parseMoney, REFUND_REASONS, REQUEST_STATUSES, useCreateRefund, useCreateRequest, useRefundAction, useRefunds, type Refund } from '../api';
import { FinBadge } from './shared';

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
      <PageHeader title={t('fin.refundsTitle')} description={t('fin.refundsHint')} />
      <div className="grid gap-4 lg:grid-cols-3 xl:gap-6">
        <Card className="lg:col-span-2" title={t('fin.refunds')} actions={
          <Select hideLabel label={t('fin.status')} className="w-44" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('fin.allStatuses')}
            options={REQUEST_STATUSES.map((s) => ({ value: s, label: t(`fin.value.${s}`) }))} />}>
          {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('fin.noRefunds')}</EmptyState> : (
            <ul className="flex flex-col gap-3" aria-label={t('fin.refunds')}>{list.data.map((r) => <RefundRow key={r.id} r={r} />)}</ul>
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
  const toast = useToast();
  const [reason, setReason] = useState('');
  const left = r.amount - r.requested;
  return (
    <li className="rounded-md border border-line bg-surface p-3 text-sm transition-colors duration-fast hover:border-line-strong">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="min-w-0"><span className="num font-mono font-medium">{r.refundNo}</span> · {r.customerName ?? r.payeeName} · <span className="text-ink-muted">{t(`fin.reasonType.${r.reasonType}`)}</span></div>
        <FinBadge value={r.status} t={t} />
      </div>
      <p className="mt-1">{r.reason}</p>
      <p className="mt-1">{t('fin.amount')}: <strong className="num">{formatVnd(r.amount)}</strong> · {t(`fin.value.${r.method}`)}
        {r.bankAccountNo && <> · <span className="num font-mono">{r.bankName} {r.bankAccountNo} {r.bankAccountName}</span></>}</p>
      {r.receivedForTransaction !== null && <p className="num text-caption text-ink-muted">{t('fin.receivedForTx', { amount: formatVnd(r.receivedForTransaction) })}</p>}
      <p className="num text-caption text-ink-muted">{t('fin.refundProgress', { requested: formatVnd(r.requested), paid: formatVnd(r.paid) })}</p>
      {r.statusReason && <p className="text-caption">{r.statusReason}</p>}
      {[act, pay].map((m, n) => m.isError && <ErrorState key={n} error={m.error} />)}
      <div className="mt-2 flex flex-wrap items-center gap-2">
        {canRequest && r.status === 'DRAFT' && <Button type="button" variant="primary" disabled={act.isPending}
          onClick={() => act.mutate({ id: r.id, action: 'submit', rowVersion: r.rowVersion })}>{t('fin.submit')}</Button>}
        {canPayRequest && r.status === 'APPROVED' && left > 0 && <Button type="button" variant="primary" disabled={pay.isPending}
          onClick={() => pay.mutate({ payeeType: 'CUSTOMER', refundId: r.id, purpose: `${t('fin.refundPurpose')} ${r.refundNo}`, method: r.method },
            { onSuccess: (x) => toast.show({ title: t('fin.requestCreated', { no: x.requestNo }), tone: 'success' }) })}>
          {t('fin.requestPayment')}</Button>}
        {canRequest && ['DRAFT', 'PENDING_APPROVAL', 'APPROVED'].includes(r.status) && r.requested === 0 && <>
          <Input hideLabel className="min-w-48 flex-1" label={t('fin.reasonPlaceholder')} placeholder={t('fin.reasonPlaceholder')} value={reason} onChange={(e) => setReason(e.target.value)} />
          <Button type="button" variant="danger" disabled={reason.trim().length < 5 || act.isPending}
            onClick={() => act.mutate({ id: r.id, action: 'cancel', rowVersion: r.rowVersion, reason })}>{t('fin.cancel')}</Button></>}
      </div>
    </li>
  );
}

function NewRefundCard() {
  const { t } = useTranslation();
  const create = useCreateRefund();
  const toast = useToast();
  const empty = { reasonType: 'CANCELLATION', reason: '', amount: '', method: 'BANK_TRANSFER', payeeName: '', bankName: '', bankAccountNo: '', bankAccountName: '' };
  const [f, setF] = useState(empty);
  // ADR-105: customer, deal and contract are searched by name / number; picking a deal fills its customer, the contract list follows the deal.
  const [customer, setCustomer] = useState<ComboOption | null>(null);
  const [transactionId, setTransactionId] = useState<number | null>(null);
  const [contractId, setContractId] = useState<number | null>(null);
  const set = (k: keyof typeof empty) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  return (
    <Card title={t('fin.newRefund')}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        create.mutate({ ...f, customerId: customer?.value, transactionId: transactionId ?? undefined, contractId: contractId ?? undefined,
          amount: parseMoney(f.amount) },
          { onSuccess: () => { setF(empty); setCustomer(null); setTransactionId(null); setContractId(null); toast.show({ title: t('fin.refundCreated'), tone: 'success' }); } });
      }}>
        {create.isError && <ErrorState error={create.error} />}
        <CustomerPicker label={t('pickers.label.customer')} value={customer?.value ?? null} selected={customer}
          onChange={(v, o) => { setCustomer(o ?? (v === null ? null : { value: v, label: '' })); if (v === null || v !== customer?.value) { setTransactionId(null); setContractId(null); } }} />
        <SalesTransactionPicker label={t('pickers.label.transaction')} customerId={customer?.value} value={transactionId}
          onChange={(v, o) => {
            setTransactionId(v); setContractId(null);
            if (o?.data && !customer) setCustomer({ value: o.data.primaryCustomerId, label: o.data.customerName ?? `#${o.data.primaryCustomerId}` });
          }} />
        <ContractPicker label={t('pickers.label.contract')} transactionId={transactionId} value={contractId} onChange={(v) => setContractId(v)} />
        <Select label={t('fin.reasonTypeLabel')} value={f.reasonType} onChange={set('reasonType')}
          options={REFUND_REASONS.map((r) => ({ value: r, label: t(`fin.reasonType.${r}`) }))} />
        <Textarea label={t('fin.reason')} rows={2} value={f.reason} onChange={set('reason')} />
        <Input label={t('fin.amount')} numeric suffix="₫" inputMode="numeric" value={f.amount} onChange={set('amount')} />
        <Select label={t('fin.method')} value={f.method} onChange={set('method')} options={METHODS.map((m) => ({ value: m, label: t(`fin.value.${m}`) }))} />
        <Input label={t('fin.payeeName')} value={f.payeeName} onChange={set('payeeName')} />
        {f.method === 'BANK_TRANSFER' && <>
          <Input label={t('fin.bankName')} value={f.bankName} onChange={set('bankName')} />
          <Input label={t('fin.bankAccountNo')} value={f.bankAccountNo} onChange={set('bankAccountNo')} />
          <Input label={t('fin.bankAccountName')} value={f.bankAccountName} onChange={set('bankAccountName')} />
        </>}
        <Button type="submit" variant="primary" disabled={!customer || f.reason.trim().length < 5 || parseMoney(f.amount) <= 0 || !f.payeeName || create.isPending}>
          {t('fin.save')}</Button>
        <p className="text-caption text-ink-muted">{t('fin.refundNote')}</p>
      </form>
    </Card>
  );
}
