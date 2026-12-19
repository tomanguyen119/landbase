import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { FormulaPriceNote } from '../../../domain-ui/FormulaPriceNote';
import { GeneratedDocumentsCard } from '../../../domain-ui/GeneratedDocuments';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { Slot } from '../../../platform/extensions/slots';
import { useCan } from '../../../platform/permissions/useCan';
import {
  ACCEPT_CHANNELS, type Quotation, type Transaction, useAcceptQuotation, useCalculateQuotation, useCancelQuotation, useCreateDeposit, useCreateQuotation,
  useDeposits, useIssueQuotation, usePlanOptions, useQuotations, useTimeline, useTransaction,
  PARTY_ROLES, type PartyDraft, partiesProblem, useCustomerOptions, useSetParties,
} from '../api';
import { ChangeRequestsCard } from './ChangeRequests';
import { PromotionLines } from './PromotionLines';
import { SalStatus, businessDatePlus, inputCls, quotationActions } from './shared';
import { AiAskButtons, AiContextActions } from '../../../domain-ui/AiContextActions';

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
            {calc.data?.priceFormula && (
              <dd className="col-span-2"><FormulaPriceNote code={calc.data.priceFormula.code} versionNo={calc.data.priceFormula.versionNo}
                trace={calc.data.priceFormula.trace} inputs={calc.data.priceFormula.inputs} /></dd>
            )}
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
        {p && (
          <div className="rounded-md border border-line p-2">
            <PaymentMethodSummary methodName={calc.data?.paymentMethod?.planName ?? p.planName ?? p.planCode} penalty={calc.data?.paymentMethod?.penalty} />
          </div>
        )}
        {p && <PromotionLines lines={p.policies} />}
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
      <td className="px-3 py-2">
        <span className="font-mono">{q.quotationNo}</span>
        <AiAskButtons compact entity={{ type: 'sal.Quotation', id: q.id, label: q.quotationNo }} />
        {q.paymentMethod && <PaymentMethodSummary className="mt-1 grid grid-cols-[auto_1fr] gap-x-2 text-xs" methodName={q.paymentMethod.planName} penalty={q.paymentMethod.penalty} />}
        {q.priceFormula && <FormulaPriceNote className="mt-1 text-xs text-ink-muted" code={q.priceFormula.code} versionNo={q.priceFormula.versionNo}
          snapshotId={q.priceFormula.snapshotId} />}
      </td>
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

/** Buyer, co-owners and other parties before the contract (06: PUT /sal/transactions/{id}/parties); history is kept by the server. */
function PartiesDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSetParties();
  const [rows, setRows] = useState<PartyDraft[]>(() => tx.parties.filter((p) => !p.validTo)
    .map((p) => ({ customerId: p.customerId, customerName: p.customerName ?? `#${p.customerId}`, partyRole: p.partyRole, ownershipPct: p.ownershipPct })));
  const [search, setSearch] = useState('');
  const options = useCustomerOptions(search);
  const problem = partiesProblem(rows, tx.primaryCustomerId);
  const set = (i: number, patch: Partial<PartyDraft>) => setRows(rows.map((r, j) => {
    if (j !== i) return r;
    const next = { ...r, ...patch };
    const owning = next.partyRole === 'BUYER' || next.partyRole === 'CO_BUYER';
    return { ...next, ownershipPct: owning ? next.ownershipPct ?? 0 : null };
  }));
  return (
    <Dialog open title={t('sal.parties.edit')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); m.mutate({ id: tx.id, rowVersion: tx.rowVersion, parties: rows }, { onSuccess: onClose }); }}>
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('sal.parties.customer')}</th><th>{t('sal.parties.role')}</th><th>{t('sal.parties.share')}</th><th /></tr></thead>
          <tbody>{rows.map((r, i) => (
            <tr key={`${r.customerId}-${i}`} className="border-t border-line">
              <td>{r.customerName}</td>
              <td>
                <select className={inputCls} aria-label={t('sal.parties.role')} value={r.partyRole} disabled={r.partyRole === 'BUYER' && r.customerId === tx.primaryCustomerId}
                  onChange={(e) => set(i, { partyRole: e.target.value })}>
                  {PARTY_ROLES.map((x) => <option key={x} value={x}>{t(`sal.partyRole.${x}`, { defaultValue: x })}</option>)}
                </select>
              </td>
              <td>{r.ownershipPct !== null && (
                <input className={`${inputCls} w-20`} aria-label={t('sal.parties.share')} inputMode="decimal" value={r.ownershipPct}
                  onChange={(e) => set(i, { ownershipPct: Number(e.target.value.replace(',', '.')) || 0 })} />
              )}</td>
              <td>{!(r.partyRole === 'BUYER' && r.customerId === tx.primaryCustomerId) && (
                <Button type="button" onClick={() => setRows(rows.filter((_, j) => j !== i))}>×</Button>
              )}</td>
            </tr>
          ))}</tbody>
        </table>
        <div className="flex flex-col gap-1">
          <input className={inputCls} placeholder={t('sal.parties.find')} aria-label={t('sal.parties.find')} value={search} onChange={(e) => setSearch(e.target.value)} />
          {options.data && options.data.length > 0 && (
            <ul className="max-h-40 overflow-y-auto rounded border border-line text-sm">{options.data.map((c) => (
              <li key={c.id}><button type="button" className="w-full px-2 py-1 text-left hover:bg-surface-2" onClick={() => {
                setRows([...rows, { customerId: c.id, customerName: c.fullName, partyRole: 'CO_BUYER', ownershipPct: 0 }]); setSearch('');
              }}>{c.customerCode} – {c.fullName}</button></li>
            ))}</ul>
          )}
        </div>
        {problem && <p className="text-sm text-warning-fg">{t(`sal.parties.problem.${problem}`)}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={problem !== null}>{t('app.save')}</Button>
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
  const canParties = useCan('sal.transaction.party.manage');
  const [dialog, setDialog] = useState<'quote' | 'deposit' | 'parties' | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const tx = q.data;
  const open = tx.isActive && tx.status === 'HOLD';
  return (
    <>
      <PageHeader title={`${t('sal.transaction.title')} ${tx.transactionNo}`}>
        <span className="flex items-center gap-2 text-sm"><SalStatus status={tx.status} t={t} />{tx.propertyCode} · {tx.customerName}</span>
      </PageHeader>
      <AiContextActions entity={{ type: 'sal.Transaction', id, label: tx.transactionNo }} />
      {tx.closeReason && <p className="mb-3 text-sm text-ink-muted">{t('sal.transaction.closeReason')}: {tx.closeReason}</p>}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('sal.transaction.parties')}>
          <ul className="text-sm">
            {tx.parties.filter((p) => !p.validTo).map((p) => (
              <li key={p.id}>{t(`sal.partyRole.${p.partyRole}`, { defaultValue: p.partyRole })}: {p.customerName ?? `#${p.customerId}`}{p.ownershipPct !== null && ` (${p.ownershipPct}%)`}</li>
            ))}
          </ul>
          {canParties && tx.isActive && ['HOLD', 'BOOKED', 'DEPOSITED'].includes(tx.status) && (
            <Button className="mt-2" onClick={() => setDialog('parties')}>{t('sal.parties.edit')}</Button>
          )}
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
      {canViewDeposits && deposits.data && deposits.data.items.length > 0 && (
        <GeneratedDocumentsCard documentType="DEPOSIT_AGREEMENT" recordId={tx.id} className="mt-4" />
      )}
      <Slot name="sales.transaction.detail" props={{ transactionId: tx.id, isActive: tx.isActive, status: tx.status, projectId: tx.projectId }} />
      <ChangeRequestsCard tx={tx} />
      {dialog === 'quote' && <QuotationDialog tx={tx} onClose={() => setDialog(null)} />}
      {dialog === 'deposit' && <DepositDialog tx={tx} onClose={() => setDialog(null)} />}
      {dialog === 'parties' && <PartiesDialog tx={tx} onClose={() => setDialog(null)} />}
    </>
  );
}
