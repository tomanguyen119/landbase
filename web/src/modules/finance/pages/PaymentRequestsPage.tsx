import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, DatePicker, Drawer, ErrorState, FilterBar, Input, Loading, PageHeader, Select, useToast } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { LedgerTable } from '../components/LedgerTable';
import { METHODS, parseMoney, REQUEST_STATUSES, requestActions, toAllocations, useCashAccounts, useCreateRequest, useOpenInvoices, usePay, usePaymentRequest,
  usePaymentRequests, useRequestAction, useReversePayment, type PaymentRequestListItem } from '../api';
import { CostCodePicker, ProjectPicker, SupplierPicker, type SupplierRow } from '../../../platform/pickers';
import { businessToday, FinBadge } from './shared';

/**
 * Payment requests → payments (ADR-097). A supplier request is allocated to accepted invoices and goes only to the supplier's approved bank account;
 * approval is in the workflow inbox (never the author); a second person pays from a cash book / bank account; a payment is reversed with a reason,
 * never deleted. No journal is posted here: a draft appears only through an active posting rule.
 * Wave 2: the request opens in a side drawer next to the list (same actions, same rules).
 */
export function PaymentRequestsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const [selected, setSelected] = useState<number | undefined>();
  const list = usePaymentRequests({ status: status || undefined, q: q || undefined });
  const canRequest = useCan('fin.payment.request');
  const statusLabel = status ? t(`fin.value.${status}`) : '';
  return (
    <>
      <PageHeader title={t('fin.requestsTitle')} description={t('fin.requestsHint')} />
      <div className="grid gap-4 lg:grid-cols-3 xl:gap-6">
        <Card className="lg:col-span-2" title={t('fin.requests')} padding="none">
          <FilterBar className="border-b border-line p-3" search={q} onSearch={setQ} searchLabel={t('fin.search')}
            resultCount={list.data?.total}
            active={status ? [{ key: 'status', label: statusLabel, onRemove: () => setStatus('') }] : []}>
            <Select hideLabel label={t('fin.status')} className="w-44" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('fin.allStatuses')}
              options={REQUEST_STATUSES.map((s) => ({ value: s, label: t(`fin.value.${s}`) }))} />
          </FilterBar>
          <DataTable<PaymentRequestListItem> caption={t('fin.requests')} rows={list.data?.items ?? []} rowKey={(r) => r.id} loading={list.isPending}
            error={list.error} empty={t('fin.noRequests')} selectedKey={selected ?? null} onRowClick={(r) => setSelected(r.id)}
            rowLabel={(r) => `${r.requestNo} – ${r.payeeName}`}
            columns={[
              { key: 'no', header: t('fin.requestNo'), cell: (r) => <span className="num font-mono">{r.requestNo}</span> },
              { key: 'payee', header: t('fin.payee'), cell: (r) => <>{r.payeeName}<div className="text-caption text-ink-muted">{t(`fin.value.${r.payeeType}`)}</div></> },
              { key: 'purpose', header: t('fin.purpose'), value: (r) => r.purpose },
              { key: 'amount', header: t('fin.amount'), numeric: true, cell: (r) => formatVnd(r.amount) },
              { key: 'budget', header: t('fin.budget'), cell: (r) => <FinBadge value={r.budgetCheck} t={t} /> },
              { key: 'status', header: t('fin.status'), cell: (r) => <FinBadge value={r.status} t={t} /> },
            ]} />
        </Card>
        {canRequest && <NewRequestCard onCreated={setSelected} />}
      </div>
      {selected !== undefined && <RequestDetail id={selected} onClose={() => setSelected(undefined)} />}
    </>
  );
}

function NewRequestCard({ onCreated }: { onCreated: (id: number) => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const [supplier, setSupplier] = useState<SupplierRow | null>(null);
  const supplierId = supplier?.id;
  const open = useOpenInvoices(supplierId);
  const create = useCreateRequest();
  const [f, setF] = useState<{ purpose: string; method: string; amount: string; projectId: number | null; costCode: string | null }>(
    { purpose: '', method: 'BANK_TRANSFER', amount: '', projectId: null, costCode: null });
  const [alloc, setAlloc] = useState<Record<number, string>>({});
  const rows = toAllocations(Object.entries(alloc).map(([id, amount]) => ({ invoiceId: Number(id), amount })), open.data ?? []);
  const total = rows.length > 0 ? rows.reduce((s, r) => s + r.amount, 0) : parseMoney(f.amount);
  return (
    <Card title={t('fin.newRequest')}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        create.mutate({ payeeType: 'SUPPLIER', supplierId, purpose: f.purpose, method: f.method, projectId: f.projectId ?? undefined,
          costCode: f.costCode ?? undefined, ...(rows.length > 0 ? { allocations: rows } : { amount: parseMoney(f.amount) }) },
        { onSuccess: (r) => {
          setAlloc({}); setF({ ...f, purpose: '', amount: '' }); onCreated(r.id);
          toast.show({ title: t('fin.requestCreated', { no: r.requestNo }), tone: 'success' });
        } });
      }}>
        {create.isError && <ErrorState error={create.error} />}
        <SupplierPicker label={t('fin.supplier')} value={supplierId ?? null} selected={supplier && { value: supplier.id, code: supplier.supplierCode,
          label: supplier.supplierName }} onChange={(_, o) => { setSupplier(o?.data ?? null); setAlloc({}); }} />
        {supplier && f.method === 'BANK_TRANSFER' && (
          <p className="text-caption">{supplier.bankAccountNoMasked ? <span className="num">{t('fin.approvedAccount', { bank: supplier.bankName ?? '', no: supplier.bankAccountNoMasked })}</span>
            : <span className="rounded-sm bg-warning-soft px-1.5 py-0.5 text-warning-fg">{t('fin.noApprovedAccount')}</span>}</p>)}
        <Select label={t('fin.method')} value={f.method} onChange={(e) => setF({ ...f, method: e.target.value })}
          options={METHODS.map((m) => ({ value: m, label: t(`fin.value.${m}`) }))} />
        {supplierId !== undefined && (open.isPending ? <Loading /> : open.isError ? <ErrorState error={open.error} /> : (open.data ?? []).length === 0
          ? <p className="text-sm text-ink-muted">{t('fin.noOpenInvoices')}</p> : (
            <div className="rounded-md border border-line">
              <LedgerTable caption={t('fin.allocate')} rows={open.data!} rowKey={(i) => i.id} columns={[
                { key: 'no', header: t('fin.invoiceNo'), cell: (i) => <><span className="num font-mono">{i.invoiceNo}</span><div className="num text-caption text-ink-muted">{formatDate(i.dueDate)}</div></> },
                { key: 'open', header: t('fin.open'), numeric: true, cell: (i) => formatVnd(i.outstanding - i.reserved) },
                { key: 'match', header: t('fin.match'), cell: (i) => <FinBadge value={i.matchStatus} t={t} /> },
                { key: 'alloc', header: t('fin.allocate'), numeric: true, cell: (i) => (
                  <Input hideLabel numeric className="w-28" label={`${t('fin.allocate')} ${i.invoiceNo}`} inputMode="numeric" disabled={i.matchStatus === 'MISMATCH'}
                    value={alloc[i.id] ?? ''} onChange={(e) => setAlloc({ ...alloc, [i.id]: e.target.value })} />) },
              ]} />
            </div>))}
        {rows.length === 0 && <Input label={t('fin.amountNoInvoice')} numeric suffix="₫" inputMode="numeric" value={f.amount}
          onChange={(e) => setF({ ...f, amount: e.target.value })} />}
        <ProjectPicker label={t('pickers.label.project')} value={f.projectId} onChange={(v) => setF({ ...f, projectId: v })} />
        <CostCodePicker label={t('fin.costCode')} projectId={f.projectId} value={f.costCode} onChange={(v) => setF({ ...f, costCode: v })} />
        <Input label={t('fin.purpose')} value={f.purpose} onChange={(e) => setF({ ...f, purpose: e.target.value })} />
        <p className="flex items-baseline justify-between rounded-md bg-surface-2 px-3 py-2 text-sm">
          <span className="text-ink-muted">{t('fin.amount')}</span><strong className="num text-headline">{formatVnd(total)}</strong></p>
        <Button type="submit" variant="primary" disabled={!supplierId || !f.purpose.trim() || total <= 0 || create.isPending}>{t('fin.createRequest')}</Button>
        <p className="text-caption text-ink-muted">{t('fin.requestNote')}</p>
      </form>
    </Card>
  );
}

function RequestDetail({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const r = usePaymentRequest(id);
  const me = useAuthStore((s) => s.me?.userId);
  const canRequest = useCan('fin.payment.request');
  const canExecute = useCan('fin.payment.execute');
  const act = useRequestAction();
  const pay = usePay();
  const reverse = useReversePayment();
  const accounts = useCashAccounts();
  const [reason, setReason] = useState('');
  const [p, setP] = useState({ cashAccountId: '', paymentDate: businessToday(), bankReference: '' });
  const d = r.data;
  const title = d ? `${d.requestNo} – ${d.payeeName}` : t('fin.requests');
  if (!d) return (
    <Drawer open size="lg" title={title} onClose={onClose}>{r.isError ? <ErrorState error={r.error} onRetry={() => void r.refetch()} /> : <Loading />}</Drawer>
  );
  const actions = requestActions(d, me, canRequest, canExecute);
  const usable = (accounts.data ?? []).filter((a) => a.status === 'ACTIVE' && a.legalEntityId === d.legalEntityId && (d.method === 'CASH' || a.kind === 'BANK'));
  return (
    <Drawer open size="lg" title={title} description={d.purpose} onClose={onClose}>
      <div className="flex flex-col gap-4 text-sm">
        {[act, pay, reverse].map((m, n) => m.isError && <ErrorState key={n} error={m.error} />)}
        <dl className="grid grid-cols-[minmax(7rem,auto)_1fr] gap-x-4 gap-y-2">
          <dt className="text-ink-muted">{t('fin.status')}</dt><dd><FinBadge value={d.status} t={t} /></dd>
          <dt className="text-ink-muted">{t('fin.amount')}</dt><dd className="num font-semibold">{formatVnd(d.amount)}</dd>
          <dt className="text-ink-muted">{t('fin.method')}</dt><dd>{t(`fin.value.${d.method}`)}</dd>
          {d.payeeBankAccountNo && <><dt className="text-ink-muted">{t('fin.payeeAccount')}</dt>
            <dd className="num font-mono">{d.payeeBankName} · {d.payeeBankAccountNo} · {d.payeeBankAccountName}</dd></>}
          <dt className="text-ink-muted">{t('fin.budget')}</dt><dd><FinBadge value={d.budgetCheck} t={t} />{d.budgetNote && <div className="text-caption">{d.budgetNote}</div>}</dd>
          {d.statusReason && <><dt className="text-ink-muted">{t('fin.reason')}</dt><dd>{d.statusReason}</dd></>}
        </dl>
        {d.bankChangePending && <p className="rounded-md bg-warning-soft px-3 py-2 text-caption text-warning-fg">{t('fin.bankChangePending')}</p>}
        {d.allocations.length > 0 && (
          <div className="rounded-md border border-line">
            <LedgerTable caption={t('fin.allocated')} rows={d.allocations} rowKey={(a) => a.invoiceId}
              totals={[{ key: 'sum', cells: { no: t('fin.total'), amount: formatVnd(d.allocations.reduce((s, a) => s + a.amount, 0)) } }]}
              columns={[
                { key: 'no', header: t('fin.invoiceNo'), cell: (a) => <span className="num font-mono">{a.invoiceNo}</span> },
                { key: 'due', header: t('fin.dueDate'), cell: (a) => <span className="num">{formatDate(a.dueDate)}</span> },
                { key: 'amount', header: t('fin.allocated'), numeric: true, cell: (a) => formatVnd(a.amount) },
              ]} />
          </div>
        )}
        {d.payments.length > 0 && (
          <div className="rounded-md border border-line">
            <LedgerTable caption={t('fin.paymentNo')} rows={d.payments} rowKey={(x) => x.id} columns={[
              { key: 'no', header: t('fin.paymentNo'), cell: (x) => <><span className="num font-mono">{x.paymentNo}</span><div className="text-caption text-ink-muted">{x.cashAccountCode}</div></> },
              { key: 'date', header: t('fin.date'), cell: (x) => <span className="num">{formatDate(x.paymentDate)}</span> },
              { key: 'status', header: t('fin.status'), cell: (x) => <><FinBadge value={x.status} t={t} />{x.reverseReason && <div className="text-caption">{x.reverseReason}</div>}</> },
              { key: 'journal', header: t('fin.journal'), className: 'text-caption', cell: (x) => (x.posting?.entryNo
                ? `${x.posting.entryNo} (${t(`gl.status.${x.posting.entryStatus}`, { defaultValue: x.posting.entryStatus ?? '' })})`
                : x.posting?.ruleConfigured ? t('fin.draftPending') : t('fin.noPostingRule')) },
              { key: 'act', header: <span className="sr-only">{t('fin.reverse')}</span>, cell: (x) => x.status === 'PAID' && canExecute && (
                <Button type="button" size="sm" disabled={reason.trim().length < 5 || reverse.isPending}
                  onClick={() => reverse.mutate({ id: x.id, reason }, { onSuccess: () => { setReason(''); toast.show({ title: t('fin.reversed'), tone: 'success' }); } })}>
                  {t('fin.reverse')}</Button>) },
            ]} />
          </div>
        )}
        {actions.includes('pay') && (
          <div className="grid gap-3 rounded-md border border-line p-3 sm:grid-cols-3">
            <Select label={t('fin.payFrom')} value={p.cashAccountId} onChange={(e) => setP({ ...p, cashAccountId: e.target.value })} placeholder="—"
              options={usable.map((a) => ({ value: String(a.id), label: `${a.accountCode} – ${a.accountName}` }))} />
            <DatePicker label={t('fin.date')} value={p.paymentDate} onChange={(v) => setP({ ...p, paymentDate: v })} />
            <Input label={t('fin.bankReference')} value={p.bankReference} onChange={(e) => setP({ ...p, bankReference: e.target.value })} />
            <div className="sm:col-span-3">
              <Button type="button" variant="primary" disabled={!p.cashAccountId || pay.isPending}
                onClick={() => pay.mutate({ id: d.id, cashAccountId: Number(p.cashAccountId), paymentDate: p.paymentDate, bankReference: p.bankReference || undefined,
                  rowVersion: d.rowVersion }, { onSuccess: () => toast.show({ title: t('fin.paid'), tone: 'success' }) })}>{t('fin.pay')}</Button>
            </div>
          </div>
        )}
        {(actions.includes('cancel') || canExecute || actions.includes('submit')) && (
          <div className="flex flex-wrap items-end gap-2">
            {(actions.includes('cancel') || canExecute) && <Input hideLabel className="min-w-48 flex-1" label={t('fin.reasonPlaceholder')} placeholder={t('fin.reasonPlaceholder')}
              value={reason} onChange={(e) => setReason(e.target.value)} />}
            {actions.includes('submit') && <Button type="button" variant="primary" disabled={act.isPending}
              onClick={() => act.mutate({ id: d.id, action: 'submit', rowVersion: d.rowVersion })}>{t('fin.submit')}</Button>}
            {actions.includes('cancel') && <Button type="button" variant="danger" disabled={reason.trim().length < 5 || act.isPending}
              onClick={() => act.mutate({ id: d.id, action: 'cancel', rowVersion: d.rowVersion, reason }, { onSuccess: () => setReason('') })}>{t('fin.cancel')}</Button>}
          </div>
        )}
        {d.status === 'PENDING_APPROVAL' && <p className="text-caption text-ink-muted">{t('fin.approveInInbox')}</p>}
      </div>
    </Drawer>
  );
}
