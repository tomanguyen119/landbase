import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, DatePicker, EmptyState, ErrorState, Input, Loading, PageHeader, Select, useToast } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CostCodePicker, ProjectPicker, PurchaseOrderPicker, SupplierPicker } from '../../../platform/pickers';
import { LedgerTable } from '../components/LedgerTable';
import { parseMoney, useAging, useApInvoices, useRecordInvoice, useSaveSettings, useSettings, useSupplierLedger, type ApInvoice } from '../api';
import { businessToday, FinBadge } from './shared';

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
      <PageHeader title={t('fin.payablesTitle')} description={t('fin.payablesHint')} />
      <div className="grid gap-4 lg:grid-cols-3 xl:gap-6">
        <div className="min-w-0 space-y-4 lg:col-span-2 xl:space-y-6">
          {canInvoices && <InvoicesCard status={status} setStatus={setStatus} />}
          {canAging && <AgingCard selected={supplierId} onSupplier={setSupplierId} />}
          {canAging && supplierId !== undefined && <LedgerCard supplierId={supplierId} />}
        </div>
        <div className="min-w-0 space-y-4 xl:space-y-6">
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
    <Card title={t('fin.invoices')} padding="none" actions={
      <Select hideLabel label={t('fin.status')} className="w-40" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('fin.allStatuses')}
        options={['SUBMITTED', 'ACCEPTED', 'REJECTED'].map((s) => ({ value: s, label: t(`fin.value.${s}`) }))} />}
      footer={<p className="mr-auto text-caption text-ink-muted">{t('fin.matchNote')}</p>}>
      <DataTable<ApInvoice> caption={t('fin.invoices')} rows={list.data ?? []} rowKey={(i) => i.id} loading={list.isPending} error={list.error}
        empty={t('fin.noInvoices')} columns={[
          { key: 'no', header: t('fin.invoiceNo'), cell: (i) => (
            <><span className="num font-mono">{i.invoiceNo}</span><div className="text-caption text-ink-muted">{formatDate(i.invoiceDate)} · {t(`fin.value.${i.source}`)}</div></>) },
          { key: 'supplier', header: t('fin.supplier'), value: (i) => i.supplierName },
          { key: 'basis', header: t('fin.basis'), value: (i) => i.orderNo ?? i.contractRef ?? '—' },
          { key: 'total', header: t('fin.total'), numeric: true, cell: (i) => formatVnd(i.totalAmount) },
          { key: 'due', header: t('fin.dueDate'), cell: (i) => <span className="num">{formatDate(i.dueDate)}</span> },
          { key: 'status', header: t('fin.status'), cell: (i) => <FinBadge value={i.status} t={t} /> },
          { key: 'match', header: t('fin.match'), cell: (i) => (
            <><FinBadge value={i.matchStatus} t={t} />
              {i.matchExcess > 0 && <div className="num text-caption text-danger-fg">{t('fin.excess', { amount: formatVnd(i.matchExcess) })}</div>}</>) },
        ]} />
    </Card>
  );
}

type AgingRow = { supplierId: number; supplierName: string; buckets: Record<string, number>; total: number };

function AgingCard({ selected, onSupplier }: { selected?: number; onSupplier: (id: number) => void }) {
  const { t } = useTranslation();
  const aging = useAging();
  return (
    <Card title={t('fin.aging')} padding={aging.data && aging.data.rows.length > 0 ? 'none' : 'md'}
      footer={aging.data && aging.data.rows.length > 0 ? <p className="mr-auto text-caption text-ink-muted">{t('fin.agingNote', { asOf: formatDate(aging.data.asOf) })}</p> : undefined}>
      {aging.isPending ? <Loading /> : aging.isError ? <ErrorState error={aging.error} /> : aging.data.rows.length === 0 ? <EmptyState>{t('fin.noPayables')}</EmptyState> : (
        <LedgerTable<AgingRow> caption={t('fin.aging')} rows={aging.data.rows} rowKey={(r) => r.supplierId} selectedKey={selected}
          onRowClick={(r) => onSupplier(r.supplierId)} rowLabel={(r) => r.supplierName}
          columns={[
            { key: 'supplier', header: t('fin.supplier'), cell: (r) => (
              <button type="button" className="rounded-sm text-left text-primary underline-offset-2 hover:underline focus-ring" onClick={() => onSupplier(r.supplierId)}>
                {r.supplierName}</button>) },
            ...aging.data.buckets.map((b) => ({ key: `b-${b}`, header: t(`fin.bucket.${b}`, { defaultValue: b }), numeric: true,
              cell: (r: AgingRow) => (r.buckets[b] ? formatVnd(r.buckets[b]) : '') })),
            { key: 'total', header: t('fin.total'), numeric: true, className: 'font-medium', cell: (r) => formatVnd(r.total) },
          ]}
          totals={[{ key: 'total', cells: {
            supplier: t('fin.total'),
            ...Object.fromEntries(aging.data.buckets.map((b) => [`b-${b}`, aging.data.totals[b] ? formatVnd(aging.data.totals[b]) : ''])),
            total: formatVnd(aging.data.total),
          } }]} />
      )}
    </Card>
  );
}

function LedgerCard({ supplierId }: { supplierId: number }) {
  const { t } = useTranslation();
  const l = useSupplierLedger(supplierId);
  const title = l.data ? t('fin.ledgerOf', { name: l.data.supplierName }) : t('fin.ledger');
  return (
    <Card title={title} padding={l.data ? 'none' : 'md'}>
      {l.isPending ? <Loading /> : l.isError ? <ErrorState error={l.error} /> : (
        <LedgerTable caption={title} rows={l.data.lines} rowKey={(_, n) => n}
          leading={[{ key: 'opening', tone: 'muted', cells: { date: formatDate(l.data.from), doc: t('fin.opening'), balance: formatVnd(l.data.openingBalance) } }]}
          columns={[
            { key: 'date', header: t('fin.date'), width: '7rem', cell: (x) => <span className="num">{formatDate(x.date)}</span> },
            { key: 'doc', header: t('fin.document'), cell: (x) => <>{t(`fin.kind.${x.kind}`, { defaultValue: x.kind })} <span className="num font-mono">{x.documentNo}</span></> },
            { key: 'inc', header: t('fin.increase'), numeric: true, cell: (x) => (x.increase ? formatVnd(x.increase) : '') },
            { key: 'dec', header: t('fin.decrease'), numeric: true, cell: (x) => (x.decrease ? formatVnd(x.decrease) : '') },
            { key: 'balance', header: t('fin.balance'), numeric: true, cell: (x) => formatVnd(x.balance) },
          ]} />
      )}
    </Card>
  );
}

type InvoiceForm = { supplierId: number | null; orderId: number | null; contractRef: string; projectId: number | null; costCode: string | null; invoiceNo: string;
  invoiceDate: string; amountBeforeTax: string; vatAmount: string; dueDate: string; note: string };

/** Supplier, order, project and cost code are searchable pickers (ADR-105); the payload still carries their ids / code. */
function RecordInvoiceCard() {
  const { t } = useTranslation();
  const toast = useToast();
  const record = useRecordInvoice();
  const empty: InvoiceForm = { supplierId: null, orderId: null, contractRef: '', projectId: null, costCode: null, invoiceNo: '', invoiceDate: businessToday(),
    amountBeforeTax: '', vatAmount: '', dueDate: '', note: '' };
  const [f, setF] = useState(empty);
  const byOrder = f.orderId !== null;
  const before = parseMoney(f.amountBeforeTax);
  const vat = parseMoney(f.vatAmount);
  const set = (k: 'contractRef' | 'invoiceNo' | 'amountBeforeTax' | 'vatAmount') => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  return (
    <Card title={t('fin.recordInvoice')}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        record.mutate({
          supplierId: f.supplierId, invoiceNo: f.invoiceNo, invoiceDate: f.invoiceDate, amountBeforeTax: before, vatAmount: vat, totalAmount: before + vat,
          note: f.note || undefined,
          ...(byOrder ? { orderId: f.orderId } : { contractRef: f.contractRef, projectId: f.projectId ?? undefined, costCode: f.costCode ?? undefined,
            dueDate: f.dueDate || undefined }),
        }, { onSuccess: () => { setF(empty); toast.show({ title: t('fin.recorded'), tone: 'success' }); } });
      }}>
        {record.isError && <ErrorState error={record.error} />}
        <SupplierPicker label={t('fin.supplier')} value={f.supplierId} onChange={(v) => setF({ ...f, supplierId: v })} />
        <PurchaseOrderPicker label={t('pickers.label.order')} value={f.orderId} onChange={(v) => setF({ ...f, orderId: v })} />
        {!byOrder && <>
          <Input label={t('fin.contractRef')} value={f.contractRef} onChange={set('contractRef')} />
          <ProjectPicker label={t('pickers.label.project')} value={f.projectId} onChange={(v) => setF({ ...f, projectId: v })} />
          <CostCodePicker label={t('fin.costCode')} projectId={f.projectId} value={f.costCode} onChange={(v) => setF({ ...f, costCode: v })} />
          <DatePicker label={t('fin.dueDate')} value={f.dueDate} onChange={(v) => setF({ ...f, dueDate: v })} />
        </>}
        <Input label={t('fin.invoiceNo')} value={f.invoiceNo} onChange={set('invoiceNo')} />
        <DatePicker label={t('fin.invoiceDate')} value={f.invoiceDate} onChange={(v) => setF({ ...f, invoiceDate: v })} />
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-1 xl:grid-cols-2">
          <Input label={t('fin.amountBeforeTax')} numeric suffix="₫" inputMode="numeric" value={f.amountBeforeTax} onChange={set('amountBeforeTax')} />
          <Input label={t('fin.vatAmount')} numeric suffix="₫" inputMode="numeric" value={f.vatAmount} onChange={set('vatAmount')} />
        </div>
        <p className="flex items-baseline justify-between rounded-md bg-surface-2 px-3 py-2 text-sm">
          <span className="text-ink-muted">{t('fin.total')}</span><strong className="num text-headline">{formatVnd(before + vat)}</strong></p>
        <Button type="submit" variant="primary" disabled={!f.supplierId || !f.invoiceNo || before <= 0 || (!byOrder && (!f.contractRef || !f.projectId)) || record.isPending}>
          {t('fin.save')}</Button>
        <p className="text-caption text-ink-muted">{t('fin.recordNote')}</p>
      </form>
    </Card>
  );
}

function SettingsCard({ manage }: { manage: boolean }) {
  const { t } = useTranslation();
  const toast = useToast();
  const s = useSettings();
  const save = useSaveSettings();
  const [f, setF] = useState<{ pct: string; amount: string; budgetCheck: string } | null>(null);
  if (s.isPending) return <Card title={t('fin.settings')}><Loading /></Card>;
  if (s.isError) return <Card title={t('fin.settings')}><ErrorState error={s.error} /></Card>;
  const v = f ?? { pct: s.data.matchTolerancePct?.toString() ?? '', amount: s.data.matchToleranceAmount?.toString() ?? '', budgetCheck: s.data.budgetCheck };
  return (
    <Card title={t('fin.settings')}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        save.mutate({ matchTolerancePct: v.pct === '' ? null : Number(v.pct), matchToleranceAmount: v.amount === '' ? null : parseMoney(v.amount),
          budgetCheck: v.budgetCheck }, { onSuccess: () => { setF(null); toast.show({ title: t('fin.settingsSaved'), tone: 'success' }); } });
      }}>
        {save.isError && <ErrorState error={save.error} />}
        {s.data.isDefault && <p className="rounded-md bg-warning-soft px-3 py-2 text-caption text-warning-fg">{t('fin.settingsDefault')}</p>}
        <Input label={t('fin.tolerancePct')} numeric suffix="%" disabled={!manage} inputMode="decimal" value={v.pct} onChange={(e) => setF({ ...v, pct: e.target.value })} />
        <Input label={t('fin.toleranceAmount')} numeric suffix="₫" disabled={!manage} inputMode="numeric" value={v.amount}
          onChange={(e) => setF({ ...v, amount: e.target.value })} />
        <Select label={t('fin.budgetCheck')} disabled={!manage} value={v.budgetCheck} onChange={(e) => setF({ ...v, budgetCheck: e.target.value })}
          options={['WARN', 'BLOCK'].map((b) => ({ value: b, label: t(`fin.value.${b}`) }))} />
        {manage && <Button type="submit" disabled={save.isPending || f === null}>{t('fin.save')}</Button>}
        <p className="text-caption text-ink-muted">{t('fin.settingsNote')}</p>
      </form>
    </Card>
  );
}
