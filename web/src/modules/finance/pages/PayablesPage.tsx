import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { agingBucketLabel, formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CostCodePicker, ProjectPicker, PurchaseOrderPicker, SupplierPicker } from '../../../platform/pickers';
import { parseMoney, useAging, useApInvoices, useRecordInvoice, useSaveSettings, useSettings, useSupplierLedger } from '../api';
import { businessToday, FinBadge, inputCls } from './shared';
import { DateInput } from '../../../design-system/DateInput';

/**
 * Payables (ADR-097): supplier / contractor invoices with their live 3-way match, invoices recorded by staff (against an order, or a contract of a
 * project), AP aging by supplier, the supplier ledger and the tenant's match tolerance / budget check. Accepting an invoice stays on the order screen.
 */
export function PayablesPage() {
  const { t } = useTranslation();
  const canInvoices = useCan('pur.invoice.record', 'pur.invoice.review');
  const canRecord = useCan('pur.invoice.record');
  const canAging = useCan('fin.payable.view');
  const canSettings = useCan('fin.settings.manage');
  const [status, setStatus] = useState('');
  const [supplierId, setSupplierId] = useState<number | undefined>();
  return (
    <>
      <PageHeader title={t('fin.payablesTitle')}><p className="text-sm text-ink-muted">{t('fin.payablesHint')}</p></PageHeader>
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          {canInvoices && <InvoicesCard status={status} setStatus={setStatus} />}
          {canAging && <AgingCard onSupplier={setSupplierId} />}
          {canAging && supplierId !== undefined && <LedgerCard supplierId={supplierId} />}
        </div>
        <div className="space-y-4">
          {canRecord && <RecordInvoiceCard />}
          {(canAging || canSettings) && <SettingsCard manage={canSettings} />}
        </div>
      </div>
    </>
  );
}

function InvoicesCard({ status, setStatus }: { status: string; setStatus: (s: string) => void }) {
  const { t } = useTranslation();
  const list = useApInvoices({ status: status || undefined });
  return (
    <Card title={t('fin.invoices')} actions={
      <select className={inputCls} aria-label={t('fin.status')} value={status} onChange={(e) => setStatus(e.target.value)}>
        <option value="">{t('fin.allStatuses')}</option>{['SUBMITTED', 'ACCEPTED', 'REJECTED'].map((s) => <option key={s} value={s}>{t(`fin.value.${s}`)}</option>)}
      </select>}>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('fin.noInvoices')}</EmptyState> : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('fin.invoiceNo')}</th><th>{t('fin.supplier')}</th><th>{t('fin.basis')}</th>
            <th className="text-right">{t('fin.total')}</th><th>{t('fin.dueDate')}</th><th>{t('fin.status')}</th><th>{t('fin.match')}</th></tr></thead>
          <tbody>{list.data.map((i) => (
            <tr key={i.id} className="border-t border-line">
              <td className="font-mono">{i.invoiceNo}<div className="text-xs text-ink-muted">{formatDate(i.invoiceDate)} · {t(`fin.value.${i.source}`)}</div></td>
              <td>{i.supplierName}</td><td>{i.orderNo ?? i.contractRef ?? '—'}</td><td className="text-right">{formatVnd(i.totalAmount)}</td>
              <td>{formatDate(i.dueDate)}</td><td><FinBadge value={i.status} t={t} /></td>
              <td><FinBadge value={i.matchStatus} t={t} />{i.matchExcess > 0 && <div className="text-xs text-danger">{t('fin.excess', { amount: formatVnd(i.matchExcess) })}</div>}</td>
            </tr>
          ))}</tbody>
        </table>
      )}
      <p className="mt-2 text-xs text-ink-muted">{t('fin.matchNote')}</p>
    </Card>
  );
}

function AgingCard({ onSupplier }: { onSupplier: (id: number) => void }) {
  const { t } = useTranslation();
  const aging = useAging();
  return (
    <Card title={t('fin.aging')}>
      {aging.isPending ? <Loading /> : aging.isError ? <ErrorState error={aging.error} /> : aging.data.rows.length === 0 ? <EmptyState>{t('fin.noPayables')}</EmptyState> : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('fin.supplier')}</th>
              {aging.data.buckets.map((b) => <th key={b} className="text-right">{t(`fin.bucket.${b}`, { defaultValue: agingBucketLabel(b) ?? b })}</th>)}<th className="text-right">{t('fin.total')}</th></tr></thead>
            <tbody>{aging.data.rows.map((r) => (
              <tr key={r.supplierId} className="border-t border-line">
                <td><button type="button" className="text-primary underline" onClick={() => onSupplier(r.supplierId)}>{r.supplierName}</button></td>
                {aging.data.buckets.map((b) => <td key={b} className="text-right">{r.buckets[b] ? formatVnd(r.buckets[b]) : ''}</td>)}
                <td className="text-right font-medium">{formatVnd(r.total)}</td>
              </tr>
            ))}
              <tr className="border-t border-line font-medium"><td>{t('fin.total')}</td>
                {aging.data.buckets.map((b) => <td key={b} className="text-right">{aging.data.totals[b] ? formatVnd(aging.data.totals[b]) : ''}</td>)}
                <td className="text-right">{formatVnd(aging.data.total)}</td></tr>
            </tbody>
          </table>
          <p className="mt-2 text-xs text-ink-muted">{t('fin.agingNote', { asOf: formatDate(aging.data.asOf) })}</p>
        </div>
      )}
    </Card>
  );
}

function LedgerCard({ supplierId }: { supplierId: number }) {
  const { t } = useTranslation();
  const l = useSupplierLedger(supplierId);
  return (
    <Card title={l.data ? t('fin.ledgerOf', { name: l.data.supplierName }) : t('fin.ledger')}>
      {l.isPending ? <Loading /> : l.isError ? <ErrorState error={l.error} /> : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('fin.date')}</th><th>{t('fin.document')}</th><th className="text-right">{t('fin.increase')}</th>
            <th className="text-right">{t('fin.decrease')}</th><th className="text-right">{t('fin.balance')}</th></tr></thead>
          <tbody>
            <tr className="border-t border-line text-ink-muted"><td>{formatDate(l.data.from)}</td><td>{t('fin.opening')}</td><td /><td />
              <td className="text-right">{formatVnd(l.data.openingBalance)}</td></tr>
            {l.data.lines.map((x, n) => (
              <tr key={n} className="border-t border-line"><td>{formatDate(x.date)}</td>
                <td>{t(`fin.kind.${x.kind}`, { defaultValue: x.kind })} <span className="font-mono">{x.documentNo}</span></td>
                <td className="text-right">{x.increase ? formatVnd(x.increase) : ''}</td><td className="text-right">{x.decrease ? formatVnd(x.decrease) : ''}</td>
                <td className="text-right">{formatVnd(x.balance)}</td></tr>
            ))}
          </tbody>
        </table>
      )}
    </Card>
  );
}

type InvoiceForm = { supplierId: number | null; orderId: number | null; contractRef: string; projectId: number | null; costCode: string | null; invoiceNo: string;
  invoiceDate: string; amountBeforeTax: string; vatAmount: string; dueDate: string; note: string };

/** Supplier, order, project and cost code are searchable pickers (ADR-105); the payload still carries their ids / code. */
function RecordInvoiceCard() {
  const { t } = useTranslation();
  const record = useRecordInvoice();
  const empty: InvoiceForm = { supplierId: null, orderId: null, contractRef: '', projectId: null, costCode: null, invoiceNo: '', invoiceDate: businessToday(),
    amountBeforeTax: '', vatAmount: '', dueDate: '', note: '' };
  const [f, setF] = useState(empty);
  const byOrder = f.orderId !== null;
  const before = parseMoney(f.amountBeforeTax);
  const vat = parseMoney(f.vatAmount);
  const set = (k: 'contractRef' | 'invoiceNo' | 'invoiceDate' | 'amountBeforeTax' | 'vatAmount' | 'dueDate' | 'note') =>
    (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  return (
    <Card title={t('fin.recordInvoice')}>
      <form className="space-y-2 text-sm" onSubmit={(e) => {
        e.preventDefault();
        record.mutate({
          supplierId: f.supplierId, invoiceNo: f.invoiceNo, invoiceDate: f.invoiceDate, amountBeforeTax: before, vatAmount: vat, totalAmount: before + vat,
          note: f.note || undefined,
          ...(byOrder ? { orderId: f.orderId } : { contractRef: f.contractRef, projectId: f.projectId ?? undefined, costCode: f.costCode ?? undefined,
            dueDate: f.dueDate || undefined }),
        }, { onSuccess: () => setF(empty) });
      }}>
        {record.isError && <ErrorState error={record.error} />}
        {record.isSuccess && <p className="text-success">{t('fin.recorded')}</p>}
        <SupplierPicker label={t('fin.supplier')} value={f.supplierId} onChange={(v) => setF({ ...f, supplierId: v })} />
        <PurchaseOrderPicker label={t('pickers.label.order')} value={f.orderId} onChange={(v) => setF({ ...f, orderId: v })} />
        {!byOrder && <>
          <label className="block">{t('fin.contractRef')}<input className={`${inputCls} w-full`} value={f.contractRef} onChange={set('contractRef')} /></label>
          <ProjectPicker label={t('pickers.label.project')} value={f.projectId} onChange={(v) => setF({ ...f, projectId: v })} />
          <CostCodePicker label={t('fin.costCode')} projectId={f.projectId} value={f.costCode} onChange={(v) => setF({ ...f, costCode: v })} />
          <label className="block">{t('fin.dueDate')}<DateInput className={`${inputCls} w-full`} value={f.dueDate} onChange={set('dueDate')} /></label>
        </>}
        <label className="block">{t('fin.invoiceNo')}<input className={`${inputCls} w-full`} value={f.invoiceNo} onChange={set('invoiceNo')} /></label>
        <label className="block">{t('fin.invoiceDate')}<DateInput className={`${inputCls} w-full`} value={f.invoiceDate} onChange={set('invoiceDate')} /></label>
        <label className="block">{t('fin.amountBeforeTax')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.amountBeforeTax} onChange={set('amountBeforeTax')} /></label>
        <label className="block">{t('fin.vatAmount')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.vatAmount} onChange={set('vatAmount')} /></label>
        <p>{t('fin.total')}: <strong>{formatVnd(before + vat)}</strong></p>
        <Button type="submit" variant="primary" disabled={!f.supplierId || !f.invoiceNo || before <= 0 || (!byOrder && (!f.contractRef || !f.projectId)) || record.isPending}>
          {t('fin.save')}</Button>
        <p className="text-xs text-ink-muted">{t('fin.recordNote')}</p>
      </form>
    </Card>
  );
}

function SettingsCard({ manage }: { manage: boolean }) {
  const { t } = useTranslation();
  const s = useSettings();
  const save = useSaveSettings();
  const [f, setF] = useState<{ pct: string; amount: string; budgetCheck: string } | null>(null);
  if (s.isPending) return <Card title={t('fin.settings')}><Loading /></Card>;
  if (s.isError) return <Card title={t('fin.settings')}><ErrorState error={s.error} /></Card>;
  const v = f ?? { pct: s.data.matchTolerancePct?.toString() ?? '', amount: s.data.matchToleranceAmount?.toString() ?? '', budgetCheck: s.data.budgetCheck };
  return (
    <Card title={t('fin.settings')}>
      <form className="space-y-2 text-sm" onSubmit={(e) => {
        e.preventDefault();
        save.mutate({ matchTolerancePct: v.pct === '' ? null : Number(v.pct), matchToleranceAmount: v.amount === '' ? null : parseMoney(v.amount),
          budgetCheck: v.budgetCheck }, { onSuccess: () => setF(null) });
      }}>
        {save.isError && <ErrorState error={save.error} />}
        {s.data.isDefault && <p className="text-xs text-warning">{t('fin.settingsDefault')}</p>}
        <label className="block">{t('fin.tolerancePct')}<input className={`${inputCls} w-full`} disabled={!manage} inputMode="decimal" value={v.pct}
          onChange={(e) => setF({ ...v, pct: e.target.value })} /></label>
        <label className="block">{t('fin.toleranceAmount')}<input className={`${inputCls} w-full`} disabled={!manage} inputMode="numeric" value={v.amount}
          onChange={(e) => setF({ ...v, amount: e.target.value })} /></label>
        <label className="block">{t('fin.budgetCheck')}<select className={`${inputCls} w-full`} disabled={!manage} value={v.budgetCheck}
          onChange={(e) => setF({ ...v, budgetCheck: e.target.value })}>
          {['WARN', 'BLOCK'].map((b) => <option key={b} value={b}>{t(`fin.value.${b}`)}</option>)}</select></label>
        {manage && <Button type="submit" disabled={save.isPending || f === null}>{t('fin.save')}</Button>}
        <p className="text-xs text-ink-muted">{t('fin.settingsNote')}</p>
      </form>
    </Card>
  );
}
