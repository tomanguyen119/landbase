import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { METHODS, parseMoney, REQUEST_STATUSES, requestActions, toAllocations, useCashAccounts, useCreateRequest, useOpenInvoices, usePay, usePaymentRequest,
  usePaymentRequests, useRequestAction, useReversePayment, useSupplierOptions } from '../api';
import { businessToday, FinBadge, inputCls } from './shared';

/**
 * Payment requests → payments (ADR-097). A supplier request is allocated to accepted invoices and goes only to the supplier's approved bank account;
 * approval is in the workflow inbox (never the author); a second person pays from a cash book / bank account; a payment is reversed with a reason,
 * never deleted. No journal is posted here: a draft appears only through an active posting rule.
 */
export function PaymentRequestsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const [selected, setSelected] = useState<number | undefined>();
  const list = usePaymentRequests({ status: status || undefined, q: q || undefined });
  const canRequest = useCan('fin.payment.request');
  return (
    <>
      <PageHeader title={t('fin.requestsTitle')}><p className="text-sm text-ink-muted">{t('fin.requestsHint')}</p></PageHeader>
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Card title={t('fin.requests')} actions={
            <div className="flex gap-2">
              <input className={inputCls} placeholder={t('fin.search')} value={q} onChange={(e) => setQ(e.target.value)} />
              <select className={inputCls} aria-label={t('fin.status')} value={status} onChange={(e) => setStatus(e.target.value)}>
                <option value="">{t('fin.allStatuses')}</option>{REQUEST_STATUSES.map((s) => <option key={s} value={s}>{t(`fin.value.${s}`)}</option>)}</select>
            </div>}>
            {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.items.length === 0 ? <EmptyState>{t('fin.noRequests')}</EmptyState> : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('fin.requestNo')}</th><th>{t('fin.payee')}</th><th>{t('fin.purpose')}</th>
                  <th className="text-right">{t('fin.amount')}</th><th>{t('fin.budget')}</th><th>{t('fin.status')}</th></tr></thead>
                <tbody>{list.data.items.map((r) => (
                  <tr key={r.id} className={`cursor-pointer border-t border-line ${selected === r.id ? 'bg-surface-2' : ''}`} onClick={() => setSelected(r.id)}>
                    <td className="font-mono">{r.requestNo}</td><td>{r.payeeName}<div className="text-xs text-ink-muted">{t(`fin.value.${r.payeeType}`)}</div></td>
                    <td>{r.purpose}</td><td className="text-right">{formatVnd(r.amount)}</td><td><FinBadge value={r.budgetCheck} t={t} /></td>
                    <td><FinBadge value={r.status} t={t} /></td>
                  </tr>
                ))}</tbody>
              </table>
            )}
          </Card>
          {selected !== undefined && <RequestDetail id={selected} />}
        </div>
        {canRequest && <NewRequestCard onCreated={setSelected} />}
      </div>
    </>
  );
}

function NewRequestCard({ onCreated }: { onCreated: (id: number) => void }) {
  const { t } = useTranslation();
  const suppliers = useSupplierOptions();
  const [supplierId, setSupplierId] = useState<number | undefined>();
  const open = useOpenInvoices(supplierId);
  const create = useCreateRequest();
  const [f, setF] = useState({ purpose: '', method: 'BANK_TRANSFER', amount: '', projectId: '', costCode: '' });
  const [alloc, setAlloc] = useState<Record<number, string>>({});
  const rows = toAllocations(Object.entries(alloc).map(([id, amount]) => ({ invoiceId: Number(id), amount })), open.data ?? []);
  const total = rows.length > 0 ? rows.reduce((s, r) => s + r.amount, 0) : parseMoney(f.amount);
  const supplier = suppliers.data?.find((s) => s.id === supplierId);
  return (
    <Card title={t('fin.newRequest')}>
      <form className="space-y-2 text-sm" onSubmit={(e) => {
        e.preventDefault();
        create.mutate({ payeeType: 'SUPPLIER', supplierId, purpose: f.purpose, method: f.method, projectId: Number(f.projectId) || undefined,
          costCode: f.costCode || undefined, ...(rows.length > 0 ? { allocations: rows } : { amount: parseMoney(f.amount) }) },
        { onSuccess: (r) => { setAlloc({}); setF({ ...f, purpose: '', amount: '' }); onCreated(r.id); } });
      }}>
        {create.isError && <ErrorState error={create.error} />}
        <label className="block">{t('fin.supplier')}<select className={`${inputCls} w-full`} value={supplierId ?? ''}
          onChange={(e) => { setSupplierId(e.target.value ? Number(e.target.value) : undefined); setAlloc({}); }}>
          <option value="">—</option>{(suppliers.data ?? []).map((s) => <option key={s.id} value={s.id}>{s.supplierCode} – {s.supplierName}</option>)}</select></label>
        {supplier && f.method === 'BANK_TRANSFER' && (
          <p className="text-xs">{supplier.bankAccountNoMasked ? t('fin.approvedAccount', { bank: supplier.bankName ?? '', no: supplier.bankAccountNoMasked })
            : <span className="text-warning">{t('fin.noApprovedAccount')}</span>}</p>)}
        <label className="block">{t('fin.method')}<select className={`${inputCls} w-full`} value={f.method} onChange={(e) => setF({ ...f, method: e.target.value })}>
          {METHODS.map((m) => <option key={m} value={m}>{t(`fin.value.${m}`)}</option>)}</select></label>
        {supplierId !== undefined && (open.isPending ? <Loading /> : open.isError ? <ErrorState error={open.error} /> : (open.data ?? []).length === 0
          ? <p className="text-ink-muted">{t('fin.noOpenInvoices')}</p> : (
            <table className="w-full text-xs">
              <thead><tr className="text-left text-ink-muted"><th>{t('fin.invoiceNo')}</th><th className="text-right">{t('fin.open')}</th><th>{t('fin.match')}</th>
                <th>{t('fin.allocate')}</th></tr></thead>
              <tbody>{open.data!.map((i) => (
                <tr key={i.id} className="border-t border-line"><td className="font-mono">{i.invoiceNo}<div>{formatDate(i.dueDate)}</div></td>
                  <td className="text-right">{formatVnd(i.outstanding - i.reserved)}</td><td><FinBadge value={i.matchStatus} t={t} /></td>
                  <td><input className={`${inputCls} w-28`} inputMode="numeric" disabled={i.matchStatus === 'MISMATCH'} value={alloc[i.id] ?? ''}
                    onChange={(e) => setAlloc({ ...alloc, [i.id]: e.target.value })} /></td></tr>
              ))}</tbody>
            </table>))}
        {rows.length === 0 && <label className="block">{t('fin.amountNoInvoice')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.amount}
          onChange={(e) => setF({ ...f, amount: e.target.value })} /></label>}
        <label className="block">{t('fin.projectId')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.projectId}
          onChange={(e) => setF({ ...f, projectId: e.target.value })} /></label>
        <label className="block">{t('fin.costCode')}<input className={`${inputCls} w-full`} value={f.costCode} onChange={(e) => setF({ ...f, costCode: e.target.value })} /></label>
        <label className="block">{t('fin.purpose')}<input className={`${inputCls} w-full`} value={f.purpose} onChange={(e) => setF({ ...f, purpose: e.target.value })} /></label>
        <p>{t('fin.amount')}: <strong>{formatVnd(total)}</strong></p>
        <Button type="submit" variant="primary" disabled={!supplierId || !f.purpose.trim() || total <= 0 || create.isPending}>{t('fin.createRequest')}</Button>
        <p className="text-xs text-ink-muted">{t('fin.requestNote')}</p>
      </form>
    </Card>
  );
}

function RequestDetail({ id }: { id: number }) {
  const { t } = useTranslation();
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
  if (r.isPending) return <Card><Loading /></Card>;
  if (r.isError) return <Card><ErrorState error={r.error} /></Card>;
  const d = r.data;
  const actions = requestActions(d, me, canRequest, canExecute);
  const usable = (accounts.data ?? []).filter((a) => a.status === 'ACTIVE' && a.legalEntityId === d.legalEntityId && (d.method === 'CASH' || a.kind === 'BANK'));
  return (
    <Card title={`${d.requestNo} – ${d.payeeName}`}>
      {[act, pay, reverse].map((m, n) => m.isError && <div key={n} className="mb-2"><ErrorState error={m.error} /></div>)}
      <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm">
        <dt className="text-ink-muted">{t('fin.status')}</dt><dd><FinBadge value={d.status} t={t} /></dd>
        <dt className="text-ink-muted">{t('fin.amount')}</dt><dd>{formatVnd(d.amount)}</dd>
        <dt className="text-ink-muted">{t('fin.method')}</dt><dd>{t(`fin.value.${d.method}`)}</dd>
        {d.payeeBankAccountNo && <><dt className="text-ink-muted">{t('fin.payeeAccount')}</dt>
          <dd className="font-mono">{d.payeeBankName} · {d.payeeBankAccountNo} · {d.payeeBankAccountName}</dd></>}
        <dt className="text-ink-muted">{t('fin.budget')}</dt><dd><FinBadge value={d.budgetCheck} t={t} />{d.budgetNote && <div className="text-xs">{d.budgetNote}</div>}</dd>
        {d.statusReason && <><dt className="text-ink-muted">{t('fin.reason')}</dt><dd>{d.statusReason}</dd></>}
      </dl>
      {d.bankChangePending && <p className="mt-2 text-xs text-warning">{t('fin.bankChangePending')}</p>}
      {d.allocations.length > 0 && (
        <table className="mt-3 w-full text-sm"><thead><tr className="text-left text-ink-muted"><th>{t('fin.invoiceNo')}</th><th>{t('fin.dueDate')}</th>
          <th className="text-right">{t('fin.allocated')}</th></tr></thead>
          <tbody>{d.allocations.map((a) => <tr key={a.invoiceId} className="border-t border-line"><td className="font-mono">{a.invoiceNo}</td>
            <td>{formatDate(a.dueDate)}</td><td className="text-right">{formatVnd(a.amount)}</td></tr>)}</tbody></table>
      )}
      {d.payments.length > 0 && (
        <table className="mt-3 w-full text-sm"><thead><tr className="text-left text-ink-muted"><th>{t('fin.paymentNo')}</th><th>{t('fin.date')}</th>
          <th>{t('fin.status')}</th><th>{t('fin.journal')}</th><th /></tr></thead>
          <tbody>{d.payments.map((x) => (
            <tr key={x.id} className="border-t border-line"><td className="font-mono">{x.paymentNo}<div className="text-xs">{x.cashAccountCode}</div></td>
              <td>{formatDate(x.paymentDate)}</td><td><FinBadge value={x.status} t={t} />{x.reverseReason && <div className="text-xs">{x.reverseReason}</div>}</td>
              <td className="text-xs">{x.posting?.entryNo ? `${x.posting.entryNo} (${t(`gl.status.${x.posting.entryStatus}`, { defaultValue: x.posting.entryStatus ?? '' })})`
                : x.posting?.ruleConfigured ? t('fin.draftPending') : t('fin.noPostingRule')}</td>
              <td>{x.status === 'PAID' && canExecute && (
                <Button type="button" disabled={reason.trim().length < 5 || reverse.isPending}
                  onClick={() => reverse.mutate({ id: x.id, reason }, { onSuccess: () => setReason('') })}>{t('fin.reverse')}</Button>)}</td></tr>
          ))}</tbody></table>
      )}
      {actions.includes('pay') && (
        <div className="mt-3 flex flex-wrap items-end gap-2 text-sm">
          <label>{t('fin.payFrom')}<select className={`${inputCls} ml-1`} value={p.cashAccountId} onChange={(e) => setP({ ...p, cashAccountId: e.target.value })}>
            <option value="">—</option>{usable.map((a) => <option key={a.id} value={a.id}>{a.accountCode} – {a.accountName}</option>)}</select></label>
          <label>{t('fin.date')}<input type="date" className={`${inputCls} ml-1`} value={p.paymentDate} onChange={(e) => setP({ ...p, paymentDate: e.target.value })} /></label>
          <label>{t('fin.bankReference')}<input className={`${inputCls} ml-1`} value={p.bankReference} onChange={(e) => setP({ ...p, bankReference: e.target.value })} /></label>
          <Button type="button" variant="primary" disabled={!p.cashAccountId || pay.isPending}
            onClick={() => pay.mutate({ id: d.id, cashAccountId: Number(p.cashAccountId), paymentDate: p.paymentDate, bankReference: p.bankReference || undefined,
              rowVersion: d.rowVersion })}>{t('fin.pay')}</Button>
        </div>
      )}
      <div className="mt-3 flex flex-wrap items-center gap-2">
        {(actions.includes('cancel') || canExecute) && <input className={`${inputCls} flex-1`} placeholder={t('fin.reasonPlaceholder')} value={reason}
          onChange={(e) => setReason(e.target.value)} />}
        {actions.includes('submit') && <Button type="button" variant="primary" disabled={act.isPending}
          onClick={() => act.mutate({ id: d.id, action: 'submit', rowVersion: d.rowVersion })}>{t('fin.submit')}</Button>}
        {actions.includes('cancel') && <Button type="button" variant="danger" disabled={reason.trim().length < 5 || act.isPending}
          onClick={() => act.mutate({ id: d.id, action: 'cancel', rowVersion: d.rowVersion, reason }, { onSuccess: () => setReason('') })}>{t('fin.cancel')}</Button>}
      </div>
      {d.status === 'PENDING_APPROVAL' && <p className="mt-2 text-xs text-ink-muted">{t('fin.approveInInbox')}</p>}
    </Card>
  );
}
