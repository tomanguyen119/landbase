import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, DataTable, DatePicker, ErrorState, Loading, PageHeader, Textarea, useToast, type DataColumn } from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { remaining, useConfirmOrder, useDeclineOrder, useVendorOrder, type VendorOrderDetail, type VendorOrderLine } from '../api';
import { Badge, businessToday, InvoiceTable } from './shared';

/** Confirm (optional promised date, note) or decline (reason) an issued order – once; the answer cannot be changed here (ADR-075). */
function ResponseCard({ d }: { d: VendorOrderDetail }) {
  const { t } = useTranslation();
  const confirm = useConfirmOrder();
  const decline = useDeclineOrder();
  const toast = useToast();
  const done = (label: string) => () => toast.show({ tone: 'success', title: t('vendorPortal.mobile.done', { action: label }) });
  const [promised, setPromised] = useState('');
  const [note, setNote] = useState('');
  const [reason, setReason] = useState('');
  const r = d.response;
  return (
    <Card title={t('vendorPortal.response')}>
      {r ? (
        <div className="grid gap-1 text-sm">
          <div><Badge code={r.response} label={t(`vendorPortal.responseStatus.${r.response}`)} /> · {formatDate(r.respondedAt)}</div>
          {r.promisedDate && <div>{t('vendorPortal.promisedDate')}: {formatDate(r.promisedDate)}</div>}
          {r.note && <div className="whitespace-pre-wrap">{r.response === 'DECLINED' ? t('vendorPortal.declineReason') : t('vendorPortal.note')}: {r.note}</div>}
          <p className="text-xs text-ink-muted">{t('vendorPortal.responseFinal')}</p>
        </div>
      ) : !d.canRespond ? <p className="text-sm text-ink-muted">{t('vendorPortal.responseClosed')}</p> : (
        <div className="grid gap-4 md:grid-cols-2">
          <form className="grid content-start gap-3" onSubmit={(e) => { e.preventDefault(); confirm.mutate({ id: d.order.id, promisedDate: promised, note }, { onSuccess: done(t('vendorPortal.confirm')) }); }}>
            <DatePicker label={t('vendorPortal.promisedDate')} min={businessToday()} value={promised} onChange={setPromised} />
            <Textarea label={t('vendorPortal.note')} rows={2} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
            {confirm.isError && <ErrorState error={confirm.error} />}
            <Button variant="primary" type="submit" className="min-h-11 sm:min-h-8" loading={confirm.isPending}>{t('vendorPortal.confirm')}</Button>
          </form>
          <form className="grid content-start gap-3" onSubmit={(e) => { e.preventDefault(); decline.mutate({ id: d.order.id, reason }, { onSuccess: done(t('vendorPortal.decline')) }); }}>
            <Textarea label={t('vendorPortal.declineReason')} rows={3} maxLength={1000} required minLength={5} value={reason} onChange={(e) => setReason(e.target.value)} />
            {decline.isError && <ErrorState error={decline.error} />}
            <Button variant="danger" type="submit" className="min-h-11 sm:min-h-8" disabled={reason.trim().length < 5} loading={decline.isPending}>{t('vendorPortal.decline')}</Button>
          </form>
          <p className="text-caption text-ink-muted md:col-span-2">{t('vendorPortal.responseHint')}</p>
        </div>
      )}
    </Card>
  );
}

/** One purchase order issued to my company: lines with the quantity received so far, the goods receipts (ADR-046), my answer and invoices (ADR-075). */
export function VendorOrderPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useVendorOrder(id);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const { order: o, lines, receipts } = q.data;
  const invoices = q.data.invoices ?? [];
  const lineCols: DataColumn<VendorOrderLine>[] = [
    { key: 'seq', header: '#', numeric: true, value: (l) => l.seq },
    { key: 'item', header: t('vendorPortal.item'), value: (l) => l.description, className: 'min-w-[12rem]' },
    { key: 'unit', header: t('vendorPortal.unit'), value: (l) => l.unit },
    { key: 'qty', header: t('vendorPortal.quantity'), numeric: true, cell: (l) => formatNumber(l.quantity) },
    { key: 'price', header: t('vendorPortal.unitPrice'), numeric: true, cell: (l) => formatVnd(l.unitPrice) },
    { key: 'received', header: t('vendorPortal.received'), numeric: true, cell: (l) => formatNumber(l.receivedQuantity) },
    { key: 'remaining', header: t('vendorPortal.remaining'), numeric: true, cell: (l) => formatNumber(remaining(l)) },
  ];
  return (
    <>
      <PageHeader title={`${o.orderNo} · ${t(`pur.status.${o.status}`, { defaultValue: o.status })}`} />
      <div className="grid gap-4">
        <Card>
          <dl className="grid grid-cols-2 gap-3 text-sm md:grid-cols-4">
            <div><dt className="text-caption text-ink-muted">{t('vendorPortal.orderDate')}</dt><dd className="num">{formatDate(o.orderDate)}</dd></div>
            <div><dt className="text-caption text-ink-muted">{t('vendorPortal.expectedDate')}</dt><dd className="num">{formatDate(o.expectedDate)}</dd></div>
            <div><dt className="text-caption text-ink-muted">{t('vendorPortal.vat')}</dt><dd className="num">{formatVnd(o.vatAmount)}</dd></div>
            <div><dt className="text-caption text-ink-muted">{t('vendorPortal.total')}</dt><dd className="num font-semibold">{formatVnd(o.totalAmount)}</dd></div>
          </dl>
          {o.terms && <p className="mt-2 whitespace-pre-wrap text-sm">{t('vendorPortal.terms')}: {o.terms}</p>}
        </Card>
        <ResponseCard d={q.data} />
        <Card title={t('vendorPortal.lines')} padding="none">
          <DataTable caption={t('vendorPortal.lines')} columns={lineCols} rows={lines} rowKey={(l) => l.seq} />
        </Card>
        <Card title={t('vendorPortal.receipts')}>
          {receipts.length === 0 ? <p className="text-sm text-ink-muted">{t('vendorPortal.noReceipts')}</p> : (
            <ul className="grid gap-1 text-sm">
              {receipts.map((r) => <li key={r.receiptNo}><span className="font-mono">{r.receiptNo}</span> · <span className="num">{formatDate(r.receivedDate)}</span></li>)}
            </ul>
          )}
        </Card>
        <Card title={t('vendorPortal.invoices')} padding={invoices.length === 0 ? 'md' : 'none'} actions={q.data.canInvoice ? (
          <Link className="inline-flex min-h-11 items-center text-sm text-primary hover:underline sm:min-h-0" to={`/vendor/invoices/new?orderId=${o.id}`}>{t('vendorPortal.submitInvoice')}</Link>) : undefined}>
          {invoices.length === 0 ? <p className="text-sm text-ink-muted">{t('vendorPortal.noInvoices')}</p> : <InvoiceTable invoices={invoices} t={t} showOrder={false} />}
        </Card>
      </div>
    </>
  );
}
