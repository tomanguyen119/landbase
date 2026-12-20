import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { remaining, useConfirmOrder, useDeclineOrder, useVendorOrder, type VendorOrderDetail } from '../api';
import { Badge, businessToday, inputCls, InvoiceTable } from './shared';
import { DateInput } from '../../../design-system/DateInput';

/** Confirm (optional promised date, note) or decline (reason) an issued order – once; the answer cannot be changed here (ADR-075). */
function ResponseCard({ d }: { d: VendorOrderDetail }) {
  const { t } = useTranslation();
  const confirm = useConfirmOrder();
  const decline = useDeclineOrder();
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
          <form className="grid gap-2" onSubmit={(e) => { e.preventDefault(); confirm.mutate({ id: d.order.id, promisedDate: promised, note }); }}>
            <label className="grid gap-1 text-sm">{t('vendorPortal.promisedDate')}
              <DateInput className={inputCls} min={businessToday()} value={promised} onChange={(e) => setPromised(e.target.value)} />
            </label>
            <label className="grid gap-1 text-sm">{t('vendorPortal.note')}
              <textarea className={inputCls} rows={2} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
            </label>
            {confirm.isError && <ErrorState error={confirm.error} />}
            <Button variant="primary" type="submit" loading={confirm.isPending}>{t('vendorPortal.confirm')}</Button>
          </form>
          <form className="grid gap-2" onSubmit={(e) => { e.preventDefault(); decline.mutate({ id: d.order.id, reason }); }}>
            <label className="grid gap-1 text-sm">{t('vendorPortal.declineReason')}
              <textarea className={inputCls} rows={3} maxLength={1000} required minLength={5} value={reason} onChange={(e) => setReason(e.target.value)} />
            </label>
            {decline.isError && <ErrorState error={decline.error} />}
            <Button variant="danger" type="submit" disabled={reason.trim().length < 5} loading={decline.isPending}>{t('vendorPortal.decline')}</Button>
          </form>
          <p className="text-xs text-ink-muted md:col-span-2">{t('vendorPortal.responseHint')}</p>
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
  return (
    <>
      <PageHeader title={`${o.orderNo} · ${t(`pur.status.${o.status}`, { defaultValue: o.status })}`} />
      <div className="grid gap-4">
        <Card>
          <dl className="grid grid-cols-2 gap-2 text-sm md:grid-cols-4">
            <div><dt className="text-ink-muted">{t('vendorPortal.orderDate')}</dt><dd>{formatDate(o.orderDate)}</dd></div>
            <div><dt className="text-ink-muted">{t('vendorPortal.expectedDate')}</dt><dd>{formatDate(o.expectedDate)}</dd></div>
            <div><dt className="text-ink-muted">{t('vendorPortal.vat')}</dt><dd>{formatVnd(o.vatAmount)}</dd></div>
            <div><dt className="text-ink-muted">{t('vendorPortal.total')}</dt><dd className="font-semibold">{formatVnd(o.totalAmount)}</dd></div>
          </dl>
          {o.terms && <p className="mt-2 whitespace-pre-wrap text-sm">{t('vendorPortal.terms')}: {o.terms}</p>}
        </Card>
        <ResponseCard d={q.data} />
        <Card title={t('vendorPortal.lines')}>
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>#</th><th>{t('vendorPortal.item')}</th><th>{t('vendorPortal.unit')}</th><th className="text-right">{t('vendorPortal.quantity')}</th>
              <th className="text-right">{t('vendorPortal.unitPrice')}</th><th className="text-right">{t('vendorPortal.received')}</th>
              <th className="text-right">{t('vendorPortal.remaining')}</th>
            </tr></thead>
            <tbody>
              {lines.map((l) => (
                <tr key={l.seq} className="border-t border-line">
                  <td>{l.seq}</td><td>{l.description}</td><td>{l.unit}</td><td className="text-right">{formatNumber(l.quantity)}</td>
                  <td className="text-right">{formatVnd(l.unitPrice)}</td><td className="text-right">{formatNumber(l.receivedQuantity)}</td>
                  <td className="text-right">{formatNumber(remaining(l))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </Card>
        <Card title={t('vendorPortal.receipts')}>
          {receipts.length === 0 ? <p className="text-sm text-ink-muted">{t('vendorPortal.noReceipts')}</p> : (
            <ul className="grid gap-1 text-sm">
              {receipts.map((r) => <li key={r.receiptNo}><span className="font-mono">{r.receiptNo}</span> · {formatDate(r.receivedDate)}</li>)}
            </ul>
          )}
        </Card>
        <Card title={t('vendorPortal.invoices')} actions={q.data.canInvoice ? (
          <Link className="text-sm text-primary hover:underline" to={`/vendor/invoices/new?orderId=${o.id}`}>{t('vendorPortal.submitInvoice')}</Link>) : undefined}>
          {invoices.length === 0 ? <p className="text-sm text-ink-muted">{t('vendorPortal.noInvoices')}</p> : <InvoiceTable invoices={invoices} t={t} showOrder={false} />}
        </Card>
      </div>
    </>
  );
}
