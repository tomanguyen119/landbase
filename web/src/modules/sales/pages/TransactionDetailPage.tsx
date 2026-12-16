import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { Slot } from '../../../platform/extensions/slots';
import { useCan } from '../../../platform/permissions/useCan';
import {
  ACCEPT_CHANNELS, type Quotation, type Transaction, useAcceptQuotation, useCalculateQuotation, useCancelQuotation, useCreateDeposit, useCreateQuotation,
  useDeposits, useIssueQuotation, usePlanOptions, useQuotations, useTimeline, useTransaction,
} from '../api';
import { ChangeRequestsCard } from './ChangeRequests';
import { SalStatus, businessDatePlus, inputCls, quotationActions } from './shared';

/** A quotation is always computed by the server (M06 calculator); the preview is never what gets stored. */
function QuotationDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const plans = usePlanOptions(tx.projectId);
  const calc = useCalculateQuotation();
  const create = useCreateQuotation();
  const [planId, setPlanId] = useState<number | null>(null);
  const [signDate, setSignDate] = useState('');
  const input = planId ? { propertyId: tx.propertyId, paymentPlanTemplateId: planId, customerId: tx.primaryCustomerId, transactionId: tx.id,
    expectedSignDate: signDate || null } : null;
  const p = calc.data?.pricing;
  return (
    <Dialog open title={t('sal.quotation.create')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <select aria-label={t('sal.quotation.plan')} className={inputCls} value={planId ?? ''} onChange={(e) => { setPlanId(Number(e.target.value) || null); calc.reset(); }}>
          <option value="">{t('sal.quotation.pickPlan')}</option>
          {(plans.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.planCode} – {x.planName}</option>)}
        </select>
        <Field label={t('sal.quotation.expectedSignDate')} type="date" value={signDate} onChange={(e) => { setSignDate(e.target.value); calc.reset(); }} />
        <Button disabled={!input} loading={calc.isPending} onClick={() => input && calc.mutate(input)}>{t('sal.quotation.calculate')}</Button>
        {calc.isError && <ErrorState error={calc.error} />}
        {p && (
          <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm">
            <dt>{t('sal.price.list')}</dt><dd className="text-right">{formatVnd(p.priceExVat)}</dd>
            <dt>{t('sal.price.discount')}</dt><dd className="text-right">−{formatVnd(p.discountTotal)} ({p.discountPctOfList}%)</dd>
            <dt>{t('sal.price.net')}</dt><dd className="text-right">{formatVnd(p.netPriceExVat)}</dd>
            <dt>{t('sal.price.vat')}</dt><dd className="text-right">{formatVnd(p.vatAmount)}</dd>
            <dt>{t('sal.price.fund')}</dt><dd className="text-right">{formatVnd(p.maintenanceFee)}</dd>
            <dt className="font-semibold">{t('sal.price.total')}</dt><dd className="text-right font-semibold">{formatVnd(p.totalPrice)}</dd>
            {calc.data?.discountApproval?.requiresApproval && (
              <dd className="col-span-2 text-warning">{t('sal.quotation.needsApproval', { role: t(`sal.level.${calc.data.discountApproval.approverRole}`) })}</dd>
            )}
            {!p.capsPassed && <dd className="col-span-2 text-danger">{t('sal.quotation.capsFailed')}</dd>}
            {calc.data?.warnings.map((w) => <dd key={w} className="col-span-2 text-xs text-ink-muted">{w}</dd>)}
          </dl>
        )}
        {create.isError && <ErrorState error={create.error} />}
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" disabled={!input || !p} loading={create.isPending} onClick={() => input && create.mutate(input, { onSuccess: onClose })}>
            {t('sal.quotation.saveDraft')}
          </Button>
        </div>
      </div>
    </Dialog>
  );
}

function QuotationRow({ q, canCreate, canAccept }: { q: Quotation; canCreate: boolean; canAccept: boolean }) {
  const { t } = useTranslation();
  const issue = useIssueQuotation();
  const accept = useAcceptQuotation();
  const cancel = useCancelQuotation();
  const [channel, setChannel] = useState<string>('IN_PERSON');
  const actions = quotationActions(q.status, q.isExpired);
  const error = issue.error ?? accept.error ?? cancel.error;
  return (
    <tr className="border-t border-line align-top">
      <td className="px-3 py-2 font-mono">{q.quotationNo}</td>
      <td className="px-3 py-2 text-right">{formatVnd(q.totalPrice)}</td>
      <td className="px-3 py-2 text-right">{q.discountPctOfList}%</td>
      <td className="px-3 py-2">{formatDateTime(q.validUntil)}{q.isExpired && ` · ${t('sal.quotation.expired')}`}</td>
      <td className="px-3 py-2"><SalStatus status={q.status} t={t} /></td>
      <td className="px-3 py-2">
        <span className="flex flex-wrap justify-end gap-2">
          {actions.includes('issue') && canCreate && (
            <Button loading={issue.isPending} onClick={() => issue.mutate({ id: q.id, rowVersion: q.rowVersion })}>{t('sal.quotation.issue')}</Button>
          )}
          {actions.includes('accept') && canAccept && (
            <>
              <select aria-label={t('sal.quotation.channel')} className={inputCls} value={channel} onChange={(e) => setChannel(e.target.value)}>
                {ACCEPT_CHANNELS.map((c) => <option key={c} value={c}>{t(`sal.acceptChannel.${c}`)}</option>)}
              </select>
              <Button variant="primary" loading={accept.isPending} onClick={() => accept.mutate({ id: q.id, rowVersion: q.rowVersion, acceptanceChannel: channel })}>
                {t('sal.quotation.accept')}
              </Button>
            </>
          )}
          {actions.includes('cancel') && canCreate && (
            <Button loading={cancel.isPending} onClick={() => {
              const reason = window.prompt(t('sal.reason'));
              if (reason && reason.trim().length >= 5) cancel.mutate({ id: q.id, rowVersion: q.rowVersion, reason: reason.trim() });
            }}>{t('sal.quotation.cancel')}</Button>
          )}
        </span>
        {error && <ErrorState error={error} />}
      </td>
    </tr>
  );
}

/** Deposit (06 §3.10): amount and deadlines within SAL_DEPOSIT_POLICY; money is recorded by collections (M12), never here. */
function DepositDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useCreateDeposit();
  const [amount, setAmount] = useState('');
  const [dueDate, setDueDate] = useState(businessDatePlus(3));
  const [signBy, setSignBy] = useState(businessDatePlus(30));
  const value = Number(amount.replace(/[.,\s]/g, ''));
  return (
    <Dialog open title={t('sal.deposit.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ transactionId: tx.id, amount: value, dueDate, signContractBy: signBy }, { onSuccess: onClose });
      }}>
        <Field label={t('sal.deposit.amount')} value={amount} onChange={(e) => setAmount(e.target.value)} inputMode="numeric" required />
        <Field label={t('sal.deposit.dueDate')} type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} required />
        <Field label={t('sal.deposit.signBy')} type="date" value={signBy} onChange={(e) => setSignBy(e.target.value)} required />
        <p className="text-xs text-ink-muted">{t('sal.deposit.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!(value > 0)}>{t('sal.deposit.submit')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

export function TransactionDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useTransaction(id);
  const timeline = useTimeline(id);
  const canViewQuotes = useCan('sal.quotation.view');
  const canCreateQuote = useCan('sal.quotation.create');
  const canAccept = useCan('sal.quotation.accept');
  const canViewDeposits = useCan('sal.deposit.view');
  const canDeposit = useCan('sal.deposit.create');
  const quotations = useQuotations(id);
  const deposits = useDeposits(id);
  const [dialog, setDialog] = useState<'quote' | 'deposit' | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const tx = q.data;
  const open = tx.isActive && tx.status === 'HOLD';
  return (
    <>
      <PageHeader title={`${t('sal.transaction.title')} ${tx.transactionNo}`}>
        <span className="flex items-center gap-2 text-sm"><SalStatus status={tx.status} t={t} />{tx.propertyCode} · {tx.customerName}</span>
      </PageHeader>
      {tx.closeReason && <p className="mb-3 text-sm text-ink-muted">{t('sal.transaction.closeReason')}: {tx.closeReason}</p>}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('sal.transaction.parties')}>
          <ul className="text-sm">
            {tx.parties.filter((p) => !p.validTo).map((p) => (
              <li key={p.id}>{t(`sal.partyRole.${p.partyRole}`, { defaultValue: p.partyRole })}: {p.customerName ?? `#${p.customerId}`}{p.ownershipPct !== null && ` (${p.ownershipPct}%)`}</li>
            ))}
          </ul>
        </Card>
        <Card title={t('sal.transaction.timeline')}>
          {timeline.data ? (
            <ol className="text-sm">
              {timeline.data.map((x) => (
                <li key={x.id}>{formatDateTime(x.createdAt)} · {x.fromStatus ? `${t(`sal.status.${x.fromStatus}`)} → ` : ''}{t(`sal.status.${x.toStatus}`)}{x.reason && ` · ${x.reason}`}</li>
              ))}
            </ol>
          ) : <Loading />}
        </Card>
      </div>
      {canViewQuotes && (
        <Card className="mt-4" title={t('sal.quotation.list')}
          actions={open && canCreateQuote && <Button onClick={() => setDialog('quote')}>{t('sal.quotation.create')}</Button>}>
          {quotations.isPending ? <Loading /> : quotations.isError ? <ErrorState error={quotations.error} /> : quotations.data.items.length === 0 ? (
            <EmptyState>{t('sal.quotation.empty')}</EmptyState>
          ) : (
            <table className="w-full text-sm">
              <thead className="text-left text-ink-muted">
                <tr>{['quotation.no', 'price.total', 'price.discount', 'quotation.validUntil', 'statusLabel', ''].map((h) => <th key={h} className="px-3 py-2 font-medium">{h && t(`sal.${h}`)}</th>)}</tr>
              </thead>
              <tbody>{quotations.data.items.map((x) => <QuotationRow key={x.id} q={x} canCreate={canCreateQuote} canAccept={canAccept} />)}</tbody>
            </table>
          )}
        </Card>
      )}
      {canViewDeposits && (
        <Card className="mt-4" title={t('sal.deposit.list')}
          actions={open && canDeposit && tx.acceptedQuotationId !== null && <Button variant="primary" onClick={() => setDialog('deposit')}>{t('sal.deposit.create')}</Button>}>
          {deposits.isPending ? <Loading /> : deposits.isError ? <ErrorState error={deposits.error} /> : deposits.data.items.length === 0 ? (
            <EmptyState>{t('sal.deposit.empty')}</EmptyState>
          ) : (
            <ul className="text-sm">
              {deposits.data.items.map((d) => (
                <li key={d.id} className="flex flex-wrap items-center gap-2">
                  <span className="font-mono">{d.depositNo}</span>{formatVnd(d.amount)} · {t('sal.deposit.dueDate')} {formatDate(d.dueDate)} ·
                  {t('sal.deposit.signBy')} {formatDate(d.signContractBy)} <SalStatus status={d.status} t={t} />
                  {d.isOverdue && <span className="text-danger">{t('sal.deposit.overdue')}</span>}
                </li>
              ))}
            </ul>
          )}
        </Card>
      )}
      <Slot name="sales.transaction.detail" props={{ transactionId: tx.id, isActive: tx.isActive, status: tx.status }} />
      <ChangeRequestsCard tx={tx} />
      {dialog === 'quote' && <QuotationDialog tx={tx} onClose={() => setDialog(null)} />}
      {dialog === 'deposit' && <DepositDialog tx={tx} onClose={() => setDialog(null)} />}
    </>
  );
}
