import { Plus, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import {
  Avatar, Badge, Button, Card, DataTable, DatePicker, Dialog, EmptyState, ErrorState, IconButton, Input, KeyFigures, Loading, PageHeader, Select, Skeleton,
  cx, useToast, type DataColumn,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { FormulaPriceNote } from '../../../domain-ui/FormulaPriceNote';
import { GeneratedDocumentsCard } from '../../../domain-ui/GeneratedDocuments';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { Slot } from '../../../platform/extensions/slots';
import { useCan } from '../../../platform/permissions/useCan';
import {
  ACCEPT_CHANNELS, type Deposit, type Quotation, type Transaction, useAcceptQuotation, useCalculateQuotation, useCancelQuotation, useCreateDeposit, useCreateQuotation,
  useDeposits, useIssueQuotation, usePlanOptions, useQuotations, useTimeline, useTransaction,
  PARTY_ROLES, type PartyDraft, partiesProblem, useCustomerOptions, useSetParties,
} from '../api';
import { MoneyList } from '../components/MoneyList';
import { TransactionTimeline } from '../components/TransactionTimeline';
import { useReasonPrompt } from '../components/useReasonPrompt';
import { ChangeRequestsCard } from './ChangeRequests';
import { PromotionLines } from './PromotionLines';
import { SalStatus, businessDatePlus, quotationActions } from './shared';
import { AiAskButtons, AiContextActions } from '../../../domain-ui/AiContextActions';
import { ProcessStatusFlow } from '../../../domain-ui/processes/components/ProcessStatusFlow';

/** A quotation is always computed by the server (M06 calculator); the preview is never what gets stored. */
function QuotationDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const plans = usePlanOptions(tx.projectId);
  const calc = useCalculateQuotation();
  const create = useCreateQuotation();
  const [planId, setPlanId] = useState<number | null>(null);
  const [signDate, setSignDate] = useState('');
  const input = planId ? { propertyId: tx.propertyId, paymentPlanTemplateId: planId, customerId: tx.primaryCustomerId, transactionId: tx.id,
    expectedSignDate: signDate || null } : null;
  const p = calc.data?.pricing;
  return (
    <Dialog open size="lg" title={t('sal.quotation.create')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <div className="grid gap-3 sm:grid-cols-2">
          <Select label={t('sal.quotation.plan')} value={planId ?? ''} onChange={(e) => { setPlanId(Number(e.target.value) || null); calc.reset(); }}
            placeholder={t('sal.quotation.pickPlan')} options={(plans.data ?? []).map((x) => ({ value: String(x.id), label: `${x.planCode} – ${x.planName}` }))} />
          <DatePicker label={t('sal.quotation.expectedSignDate')} value={signDate} onChange={(v) => { setSignDate(v); calc.reset(); }} />
        </div>
        <Button className="self-start" disabled={!input} loading={calc.isPending} onClick={() => input && calc.mutate(input)}>{t('sal.quotation.calculate')}</Button>
        {calc.isError && <ErrorState error={calc.error} />}
        {p && (
          <div className="rounded-md border border-line bg-surface-2/50 p-3">
            <MoneyList rows={[
              { key: 'list', label: t('sal.price.list'), value: formatVnd(p.priceExVat) },
              { key: 'discount', label: t('sal.price.discount'),
                value: p.discountTotal ? `−${formatVnd(p.discountTotal)}${pctText(p.discountPctOfList) ? ` (${pctText(p.discountPctOfList)})` : ''}` : '—' },
              { key: 'net', label: t('sal.price.net'), value: formatVnd(p.netPriceExVat) },
              ...(calc.data?.priceFormula ? [{ key: 'formula', label: '', value: '', full: (
                <FormulaPriceNote code={calc.data.priceFormula.code} versionNo={calc.data.priceFormula.versionNo}
                  trace={calc.data.priceFormula.trace} inputs={calc.data.priceFormula.inputs} />
              ) }] : []),
              { key: 'vat', label: t('sal.price.vat'), value: formatVnd(p.vatAmount) },
              { key: 'fund', label: t('sal.price.fund'), value: formatVnd(p.maintenanceFee) },
              { key: 'total', label: t('sal.price.total'), value: formatVnd(p.totalPrice), strong: true },
              ...(calc.data?.discountApproval?.requiresApproval ? [{ key: 'approval', label: '', value: '', full: (
                <span className="text-warning-fg">{t('sal.quotation.needsApproval', { role: t(`sal.level.${calc.data.discountApproval.approverRole}`) })}</span>
              ) }] : []),
              ...(!p.capsPassed ? [{ key: 'caps', label: '', value: '', full: <span className="text-danger-fg">{t('sal.quotation.capsFailed')}</span> }] : []),
              ...(calc.data?.warnings ?? []).map((w) => ({ key: `w-${w}`, label: '', value: '', full: <span className="text-caption text-ink-muted">{w}</span> })),
            ]} />
          </div>
        )}
        {p && (
          <div className="rounded-md border border-line p-3">
            <PaymentMethodSummary methodName={calc.data?.paymentMethod?.planName ?? p.planName ?? p.planCode} penalty={calc.data?.paymentMethod?.penalty} />
          </div>
        )}
        {p && <PromotionLines lines={p.policies} />}
        {create.isError && <ErrorState error={create.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" disabled={!input || !p} loading={create.isPending} onClick={() => input && create.mutate(input, {
            onSuccess: (q) => { toast.show({ tone: 'success', title: t('sal.quotation.saved', { no: q.quotationNo }) }); onClose(); },
          })}>
            {t('sal.quotation.saveDraft')}
          </Button>
        </div>
      </div>
    </Dialog>
  );
}

/** A discount share as "5,5 %"; nothing for an empty or zero discount, so a quote without one shows "—" instead of a bare "%". */
const pctText = (v: number | null | undefined) => (v ? `${v.toLocaleString('vi-VN', { maximumFractionDigits: 2 })} %` : null);

/** Quotation number with its AI shortcuts, payment method and price formula. */
function QuotationInfo({ q }: { q: Quotation }) {
  return (
    <div className="min-w-[14rem]">
      <span className="num font-medium text-ink">{q.quotationNo}</span>
      <AiAskButtons compact entity={{ type: 'sal.Quotation', id: q.id, label: q.quotationNo }} />
      {q.paymentMethod && <PaymentMethodSummary className="mt-1 grid grid-cols-[auto_1fr] gap-x-2 text-caption" methodName={q.paymentMethod.planName} penalty={q.paymentMethod.penalty} />}
      {q.priceFormula && <FormulaPriceNote className="mt-1 text-caption text-ink-muted" code={q.priceFormula.code} versionNo={q.priceFormula.versionNo}
        snapshotId={q.priceFormula.snapshotId} />}
    </div>
  );
}

function QuotationActions({ q, canCreate, canAccept, card = false }: { q: Quotation; canCreate: boolean; canAccept: boolean; card?: boolean }) {
  const { t } = useTranslation();
  const askReason = useReasonPrompt();
  const issue = useIssueQuotation();
  const accept = useAcceptQuotation();
  const cancel = useCancelQuotation();
  const [channel, setChannel] = useState<string>('IN_PERSON');
  const actions = quotationActions(q.status, q.isExpired);
  const error = issue.error ?? accept.error ?? cancel.error;
  return (
    <div className={cx('flex flex-col gap-2', card ? 'items-stretch' : 'items-end')}>
      <span className={cx('flex flex-wrap items-center gap-2', card ? '[&>button]:flex-1' : 'justify-end')}>
        {actions.includes('issue') && canCreate && (
          <Button size="sm" loading={issue.isPending} onClick={() => issue.mutate({ id: q.id, rowVersion: q.rowVersion })}>{t('sal.quotation.issue')}</Button>
        )}
        {actions.includes('accept') && canAccept && (
          <>
            <Select label={t('sal.quotation.channel')} hideLabel className={card ? 'basis-full' : 'w-36'} value={channel} onChange={(e) => setChannel(e.target.value)}
              options={ACCEPT_CHANNELS.map((c) => ({ value: c, label: t(`sal.acceptChannel.${c}`) }))} />
            <Button size="sm" variant="primary" loading={accept.isPending} onClick={() => accept.mutate({ id: q.id, rowVersion: q.rowVersion, acceptanceChannel: channel })}>
              {t('sal.quotation.accept')}
            </Button>
          </>
        )}
        {actions.includes('cancel') && canCreate && (
          <Button size="sm" loading={cancel.isPending} onClick={async () => {
            const reason = await askReason({ title: t('sal.quotation.cancel'), label: t('sal.reason'), message: t('sal.reasonMin'),
              confirmLabel: t('sal.quotation.cancel'), tone: 'danger', maxLength: 500 });
            if (reason) cancel.mutate({ id: q.id, rowVersion: q.rowVersion, reason });
          }}>{t('sal.quotation.cancel')}</Button>
        )}
      </span>
      {error && <ErrorState error={error} />}
    </div>
  );
}

/** Deposit (06 §3.10): amount and deadlines within SAL_DEPOSIT_POLICY; money is recorded by collections (M12), never here. */
function DepositDialog({ tx, onClose }: { tx: Transaction; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useCreateDeposit();
  const [amount, setAmount] = useState('');
  const [dueDate, setDueDate] = useState(businessDatePlus(3));
  const [signBy, setSignBy] = useState(businessDatePlus(30));
  const value = Number(amount.replace(/[.,\s]/g, ''));
  return (
    <Dialog open title={t('sal.deposit.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ transactionId: tx.id, amount: value, dueDate, signContractBy: signBy }, {
          onSuccess: (d) => { toast.show({ tone: 'success', title: t('sal.deposit.saved', { no: d.depositNo }) }); onClose(); },
        });
      }}>
        <Input label={t('sal.deposit.amount')} value={amount} onChange={(e) => setAmount(e.target.value)} inputMode="numeric" numeric suffix="₫" required
          hint={value > 0 ? formatVnd(value) : undefined} />
        <DatePicker label={t('sal.deposit.dueDate')} value={dueDate} onChange={setDueDate} required />
        <DatePicker label={t('sal.deposit.signBy')} value={signBy} onChange={setSignBy} required />
        <p className="text-caption text-ink-muted">{t('sal.deposit.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
    <Dialog open size="lg" title={t('sal.parties.edit')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); m.mutate({ id: tx.id, rowVersion: tx.rowVersion, parties: rows }, { onSuccess: onClose }); }}>
        <div className="overflow-x-auto rounded-md border border-line">
          <table className="w-full text-sm">
            <thead className="bg-surface-2 text-left text-caption text-ink-muted">
              <tr>
                <th scope="col" className="px-3 py-2 font-medium">{t('sal.parties.customer')}</th>
                <th scope="col" className="px-3 py-2 font-medium">{t('sal.parties.role')}</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">{t('sal.parties.share')}</th>
                <th scope="col" className="px-3 py-2"><span className="sr-only">{t('sal.actions')}</span></th>
              </tr>
            </thead>
            <tbody>{rows.map((r, i) => (
              <tr key={`${r.customerId}-${i}`} className="border-t border-line">
                <td className="px-3 py-2">{r.customerName}</td>
                <td className="px-3 py-2">
                  <Select label={t('sal.parties.role')} hideLabel value={r.partyRole} disabled={r.partyRole === 'BUYER' && r.customerId === tx.primaryCustomerId}
                    onChange={(e) => set(i, { partyRole: e.target.value })}
                    options={PARTY_ROLES.map((x) => ({ value: x, label: t(`sal.partyRole.${x}`, { defaultValue: x }) }))} />
                </td>
                <td className="px-3 py-2">{r.ownershipPct !== null && (
                  <Input label={t('sal.parties.share')} hideLabel numeric className="ml-auto w-24" inputMode="decimal" value={r.ownershipPct}
                    onChange={(e) => set(i, { ownershipPct: Number(e.target.value.replace(',', '.')) || 0 })} />
                )}</td>
                <td className="px-3 py-2 text-right">{!(r.partyRole === 'BUYER' && r.customerId === tx.primaryCustomerId) && (
                  <IconButton type="button" size="sm" variant="ghost" icon={<X aria-hidden />} label={t('sal.parties.remove', { name: r.customerName })}
                    onClick={() => setRows(rows.filter((_, j) => j !== i))} />
                )}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
        <div className="flex flex-col gap-1">
          <Input label={t('sal.parties.find')} hideLabel placeholder={t('sal.parties.find')} value={search} onChange={(e) => setSearch(e.target.value)} />
          {options.data && options.data.length > 0 && (
            <ul className="max-h-40 overflow-y-auto rounded-md border border-line text-sm">{options.data.map((c) => (
              <li key={c.id}><button type="button" className="flex w-full items-center gap-2 px-3 py-1.5 text-left hover:bg-surface-2 focus-visible:bg-surface-2 focus-visible:outline-none"
                onClick={() => {
                  setRows([...rows, { customerId: c.id, customerName: c.fullName, partyRole: 'CO_BUYER', ownershipPct: 0 }]); setSearch('');
                }}><Plus className="h-3.5 w-3.5 text-ink-subtle" aria-hidden />{c.customerCode} – {c.fullName}</button></li>
            ))}</ul>
          )}
        </div>
        {problem && <p className="text-sm text-warning-fg">{t(`sal.parties.problem.${problem}`)}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
  const narrow = useMediaQuery('(max-width: 767px)');
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const tx = q.data;
  const open = tx.isActive && tx.status === 'HOLD';
  const accepted = quotations.data?.items.find((x) => x.id === tx.acceptedQuotationId);
  // deposits that still stand: cancelled or refunded slips do not count towards the figure
  const liveDeposits = deposits.data?.items.filter((d) => d.status !== 'CANCELLED' && d.status !== 'REFUNDED');
  const depositStatus = (d: Deposit) => (
    <span className="flex flex-wrap items-center gap-1">
      <SalStatus status={d.status} t={t} />
      {d.isOverdue && <Badge tone="danger">{t('sal.deposit.overdue')}</Badge>}
      {d.isSignOverdue && <Badge tone="warning">{t('audit05.deposit.signOverdue')}</Badge>}
    </span>
  );
  const quoteColumns: DataColumn<Quotation>[] = [
    { key: 'no', header: t('sal.quotation.no'), cell: (x) => <QuotationInfo q={x} /> },
    { key: 'total', header: t('sal.price.total'), numeric: true, cell: (x) => formatVnd(x.totalPrice) },
    { key: 'discount', header: t('sal.price.discount'), numeric: true, cell: (x) => pctText(x.discountPctOfList) ?? <span className="text-ink-subtle">—</span> },
    { key: 'validUntil', header: t('sal.quotation.validUntil'), numeric: true, cell: (x) => (
      <>{formatDateTime(x.validUntil)}{x.isExpired && <span className="block text-caption text-ink-muted">{t('sal.quotation.expired')}</span>}</>
    ) },
    { key: 'status', header: t('sal.statusLabel'), cell: (x) => <SalStatus status={x.status} t={t} /> },
    { key: 'actions', header: <span className="sr-only">{t('sal.actions')}</span>, align: 'right',
      cell: (x) => <QuotationActions q={x} canCreate={canCreateQuote} canAccept={canAccept} /> },
  ];
  const depositColumns: DataColumn<Deposit>[] = [
    { key: 'no', header: t('sal.deposit.no'), cell: (d) => <span className="num font-medium">{d.depositNo}</span> },
    { key: 'amount', header: t('sal.deposit.amount'), numeric: true, cell: (d) => formatVnd(d.amount) },
    { key: 'dueDate', header: t('sal.deposit.dueDate'), numeric: true, cell: (d) => formatDate(d.dueDate) },
    { key: 'signBy', header: t('sal.deposit.signBy'), numeric: true, cell: (d) => formatDate(d.signContractBy) },
    { key: 'status', header: t('sal.statusLabel'), cell: (d) => depositStatus(d) },
  ];
  return (
    <>
      <PageHeader title={`${t('sal.transaction.title')} ${tx.transactionNo}`} back={{ to: '/app/transactions', label: t('sal.transaction.list') }}>
        <span className="flex flex-wrap items-center gap-2 text-sm"><SalStatus status={tx.status} t={t} />{tx.propertyCode} · {tx.customerName}</span>
      </PageHeader>
      <KeyFigures items={[
        { label: t('sal.property'), value: <Link className="text-link hover:underline" to={`/app/properties/${tx.propertyId}`}>{tx.propertyCode ?? `#${tx.propertyId}`}</Link> },
        { label: t('sal.customer'), value: <Link className="text-link hover:underline" to={`/app/customers/${tx.primaryCustomerId}`}>{tx.customerName ?? `#${tx.primaryCustomerId}`}</Link> },
        { label: t('sal.acceptedTotal'), emphasis: true,
          value: accepted ? formatVnd(accepted.totalPrice) : <span className="text-base font-medium text-ink-subtle">{t('sal.noAcceptedQuote')}</span>,
          hint: accepted?.quotationNo },
        ...(canViewDeposits && liveDeposits ? [{ label: t('sal.depositTotal'), value: formatVnd(liveDeposits.reduce((a, d) => a + d.amount, 0)),
          hint: t('sal.depositCount', { count: liveDeposits.length }) }] : []),
      ]} />
      <ProcessStatusFlow className="mb-4" processId="transaction.sales-transaction" status={{ entity: 'sal.Transaction', value: tx.status }} />
      <AiContextActions entity={{ type: 'sal.Transaction', id, label: tx.transactionNo }} />
      {tx.closeReason && <p className="mb-3 text-sm text-ink-muted">{t('sal.transaction.closeReason')}: {tx.closeReason}</p>}
      {/* money documents (quotes, deposits, generated files) in the wide column; who and when (parties, status history) beside them */}
      <div className="grid items-start gap-4 lg:grid-cols-3">
        <div className="flex min-w-0 flex-col gap-4 lg:col-span-2">
          {canViewQuotes && (
            <Card padding="none" title={t('sal.quotation.list')}
              actions={open && canCreateQuote && <Button size="sm" icon={<Plus aria-hidden />} onClick={() => setDialog('quote')}>{t('sal.quotation.create')}</Button>}>
              {narrow ? (
                quotations.isPending ? <Loading /> : quotations.isError ? <div className="p-4"><ErrorState error={quotations.error} /></div>
                  : quotations.data.items.length === 0 ? <EmptyState size="sm">{t('sal.quotation.empty')}</EmptyState> : (
                    // phones (ui-polish): one stacked card per quotation – number and status, total, validity and discount, then its actions
                    <ul className="divide-y divide-line" aria-label={t('sal.quotation.list')}>
                      {quotations.data.items.map((x) => (
                        <li key={x.id} className="px-4 py-3 text-sm">
                          <div className="flex items-start justify-between gap-3"><QuotationInfo q={x} /><SalStatus status={x.status} t={t} /></div>
                          <div className="num mt-1.5 text-base font-semibold text-ink">{formatVnd(x.totalPrice)}</div>
                          <div className="mt-0.5 text-caption text-ink-muted">
                            {t('sal.quotation.validUntil')} <span className="num text-ink">{formatDateTime(x.validUntil)}</span>
                            {x.isExpired && ` · ${t('sal.quotation.expired')}`}
                            {pctText(x.discountPctOfList) && <> · {t('sal.price.discount')} <span className="num text-ink">{pctText(x.discountPctOfList)}</span></>}
                          </div>
                          <div className="mt-3"><QuotationActions card q={x} canCreate={canCreateQuote} canAccept={canAccept} /></div>
                        </li>
                      ))}
                    </ul>
                  )
              ) : (
                <DataTable caption={t('sal.quotation.list')} columns={quoteColumns} rows={quotations.data?.items ?? []} rowKey={(x) => x.id}
                  loading={quotations.isPending} error={quotations.isError ? quotations.error : undefined} empty={t('sal.quotation.empty')} />
              )}
            </Card>
          )}
          {canViewDeposits && (
            <Card padding="none" title={t('sal.deposit.list')}
              actions={open && canDeposit && tx.acceptedQuotationId !== null && <Button size="sm" variant="primary" onClick={() => setDialog('deposit')}>{t('sal.deposit.create')}</Button>}>
              {narrow ? (
                deposits.isPending ? <Loading /> : deposits.isError ? <div className="p-4"><ErrorState error={deposits.error} /></div>
                  : deposits.data.items.length === 0 ? <EmptyState size="sm">{t('sal.deposit.empty')}</EmptyState> : (
                    <ul className="divide-y divide-line text-sm" aria-label={t('sal.deposit.list')}>
                      {deposits.data.items.map((d) => (
                        <li key={d.id} className="px-4 py-3">
                          <div className="flex items-start justify-between gap-3"><span className="num font-medium text-ink">{d.depositNo}</span>{depositStatus(d)}</div>
                          <div className="num mt-1 text-base font-semibold text-ink">{formatVnd(d.amount)}</div>
                          <div className="mt-0.5 flex flex-wrap gap-x-3 text-caption text-ink-muted">
                            <span>{t('sal.deposit.dueDate')} <span className="num text-ink">{formatDate(d.dueDate)}</span></span>
                            <span>{t('sal.deposit.signBy')} <span className="num text-ink">{formatDate(d.signContractBy)}</span></span>
                          </div>
                        </li>
                      ))}
                    </ul>
                  )
              ) : (
                <DataTable caption={t('sal.deposit.list')} columns={depositColumns} rows={deposits.data?.items ?? []} rowKey={(d) => d.id}
                  loading={deposits.isPending} error={deposits.isError ? deposits.error : undefined} empty={t('sal.deposit.empty')} />
              )}
            </Card>
          )}
          {canViewDeposits && deposits.data && deposits.data.items.length > 0 && (
            <GeneratedDocumentsCard documentType="DEPOSIT_AGREEMENT" recordId={tx.id} />
          )}
        </div>
        <div className="flex min-w-0 flex-col gap-4">
          <Card title={t('sal.transaction.parties')}
            actions={canParties && tx.isActive && ['HOLD', 'BOOKED', 'DEPOSITED'].includes(tx.status) && (
              <Button size="sm" onClick={() => setDialog('parties')}>{t('sal.parties.edit')}</Button>
            )}>
            <ul className="flex flex-col gap-3 text-sm">
              {tx.parties.filter((p) => !p.validTo).map((p) => (
                <li key={p.id} className="flex items-center gap-3">
                  <Avatar name={p.customerName} size="md" />
                  <span className="min-w-0 flex-1">
                    <Link className="block truncate font-medium text-ink hover:underline" to={`/app/customers/${p.customerId}`}>{p.customerName ?? `#${p.customerId}`}</Link>
                    <span className="text-caption text-ink-muted">{t(`sal.partyRole.${p.partyRole}`, { defaultValue: p.partyRole })}</span>
                  </span>
                  {p.ownershipPct !== null && <span className="num text-sm font-medium text-ink">{p.ownershipPct}%</span>}
                </li>
              ))}
            </ul>
          </Card>
          <Card title={t('sal.transaction.timeline')}>
            {timeline.isError ? <ErrorState error={timeline.error} onRetry={() => void timeline.refetch()} />
              : timeline.data ? <TransactionTimeline items={timeline.data} /> : <Skeleton lines={3} />}
          </Card>
        </div>
      </div>
      <Slot name="sales.transaction.detail" props={{ transactionId: tx.id, isActive: tx.isActive, status: tx.status, projectId: tx.projectId }} />
      <ChangeRequestsCard tx={tx} />
      {dialog === 'quote' && <QuotationDialog tx={tx} onClose={() => setDialog(null)} />}
      {dialog === 'deposit' && <DepositDialog tx={tx} onClose={() => setDialog(null)} />}
      {dialog === 'parties' && <PartiesDialog tx={tx} onClose={() => setDialog(null)} />}
    </>
  );
}
