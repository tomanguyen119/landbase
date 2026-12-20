import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { invoiceReviewActions, openInvoiceFile, orderActions, useOrder, useOrderAction, useOrderVendorActivity, useReceive, useReviewInvoice } from '../api';
import { businessToday, inputCls, PurStatus } from './shared';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateInput } from '../../../design-system/DateInput';

/** One purchase order: issue by a second person, receipts line by line, cancel / close. */
export function OrderDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useOrder(id);
  const me = useAuthStore((s) => s.me?.userId);
  const canCreate = useCan('pur.order.create');
  const canIssue = useCan('pur.order.issue');
  const canReceive = useCan('pur.receipt.manage');
  const act = useOrderAction();
  const receive = useReceive();
  const [qty, setQty] = useState<Record<number, string>>({});
  const [date, setDate] = useState(businessToday());
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const o = q.data;
  const receivable = (o.status === 'ISSUED' || o.status === 'PARTIALLY_RECEIVED') && canReceive;
  return (
    <>
      <PageHeader title={`${o.orderNo} · ${o.supplierName}`} actions={
        <span className="flex gap-2">
          {orderActions(o, me, canCreate, canIssue).map((a) => (
            <Button key={a} variant={a === 'issue' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
              const reason = a !== 'issue' ? window.prompt(t('pur.reasonAsk')) ?? '' : undefined;
              if (a !== 'issue' && !reason?.trim()) return;
              act.mutate({ id: o.id, action: a, rowVersion: o.rowVersion, reason });
            }}>{t(`pur.act.${a}`)}</Button>
          ))}
        </span>
      }>
        <span className="flex flex-wrap items-center gap-2 text-sm"><PurStatus status={o.status} t={t} />{formatDate(o.orderDate)} ·
          <Link className="text-primary underline" to={`/app/pur/requests/${o.requestId}`}>{o.requestNo}</Link>
          · {t('pur.subTotal')} {formatVnd(o.subTotal)} · {t('pur.vat')} {formatVnd(o.vatAmount)} · <b>{formatVnd(o.totalAmount)}</b>
          {o.paymentTermDays != null && <> · {t('pur.paymentTermShow', { n: o.paymentTermDays })}</>}</span>
      </PageHeader>
      <AiContextActions entity={{ type: 'pur.PurchaseOrder', id, label: o.orderNo }} />
      {[act, receive].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {o.status === 'DRAFT' && <p className="mb-3 text-xs text-ink-muted">{t('pur.issueHint')}</p>}
      {o.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('pur.reason')}: {o.statusReason}</p>}
      <Card title={t('pur.items')}>
        <form onSubmit={(e) => {
          e.preventDefault();
          const lines = Object.entries(qty).map(([k, v]) => ({ orderLineId: Number(k), quantity: Number(v.replace(',', '.')) })).filter((x) => x.quantity > 0);
          receive.mutate({ id: o.id, receivedDate: date, lines }, { onSuccess: () => setQty({}) });
        }}>
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('pur.item')}</th><th>{t('pur.costCode')}</th><th>{t('pur.unit')}</th><th className="text-right">{t('pur.qty')}</th>
              <th className="text-right">{t('pur.received')}</th><th className="text-right">{t('pur.amount')}</th>{receivable && <th>{t('pur.receiveNow')}</th>}</tr></thead>
            <tbody>{o.lines.map((l) => (
              <tr key={l.id} className="border-t border-line"><td>{l.description}</td><td>{l.costCode ?? '—'}</td><td>{l.unit}</td><td className="text-right">{l.quantity.toLocaleString('vi-VN')}</td>
                <td className="text-right">{l.receivedQuantity.toLocaleString('vi-VN')}</td><td className="text-right tabular-nums">{formatVnd(l.amount)}</td>
                {receivable && <td><input className={`${inputCls} w-24 text-right`} inputMode="decimal" aria-label={t('pur.receiveNow')} disabled={l.receivedQuantity >= l.quantity}
                  value={qty[l.id] ?? ''} onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} /></td>}</tr>
            ))}</tbody>
          </table>
          {receivable && (
            <div className="mt-2 flex gap-2">
              <DateInput className={inputCls} aria-label={t('pur.receivedDate')} value={date} max={businessToday()} onChange={(e) => setDate(e.target.value)} />
              <Button variant="primary" type="submit" loading={receive.isPending}>{t('pur.receive')}</Button>
            </div>
          )}
        </form>
      </Card>
      {o.status !== 'DRAFT' && <VendorActivityCard orderId={o.id} />}
      {o.receipts.length > 0 && (
        <Card title={t('pur.receipts')} className="mt-4">
          <ul className="text-sm">{o.receipts.map((r) => <li key={r.id}><span className="font-mono">{r.receiptNo}</span> · {formatDate(r.receivedDate)} · {r.lines.length} {t('pur.lines')}{r.note && ` · ${r.note}`}</li>)}</ul>
        </Card>
      )}
    </>
  );
}

/** The supplier's answer and the invoices it submitted on the vendor portal (ADR-075); reviewers accept (documents in order) or reject with a reason. */
function VendorActivityCard({ orderId }: { orderId: number }) {
  const { t } = useTranslation();
  const q = useOrderVendorActivity(orderId);
  const review = useReviewInvoice();
  if (q.isPending) return null;
  if (q.isError) return <div className="mt-4"><ErrorState error={q.error} /></div>;
  const { response: r, invoices, canReview } = q.data;
  return (
    <Card title={t('vendorPortal.internal.title')} className="mt-4">
      <p className="text-sm">
        {r ? <>{t(`vendorPortal.responseStatus.${r.response}`)} · {formatDate(r.respondedAt)}
          {r.promisedDate && <> · {t('vendorPortal.promisedDate')} {formatDate(r.promisedDate)}</>}
          {r.note && <> · {r.note}</>}</> : <span className="text-ink-muted">{t('vendorPortal.internal.noResponse')}</span>}
      </p>
      {review.isError && <div className="mt-2"><ErrorState error={review.error} /></div>}
      {invoices.length === 0 ? <p className="mt-2 text-sm text-ink-muted">{t('vendorPortal.noInvoices')}</p> : (
        <table className="mt-2 w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('vendorPortal.invoiceNo')}</th><th>{t('vendorPortal.invoiceDate')}</th>
            <th className="text-right">{t('vendorPortal.amountBeforeTax')}</th><th className="text-right">{t('vendorPortal.vat')}</th>
            <th className="text-right">{t('vendorPortal.total')}</th><th>{t('vendorPortal.invoiceStatusLabel')}</th><th /></tr></thead>
          <tbody>{invoices.map((i) => (
            <tr key={i.id} className="border-t border-line align-top">
              <td className="font-mono"><button type="button" className="text-primary underline" onClick={() => void openInvoiceFile(i.documentId)}>{i.invoiceNo}</button></td>
              <td>{formatDate(i.invoiceDate)}</td><td className="text-right tabular-nums">{formatVnd(i.amountBeforeTax)}</td>
              <td className="text-right tabular-nums">{formatVnd(i.vatAmount)}</td><td className="text-right tabular-nums">{formatVnd(i.totalAmount)}</td>
              <td>{t(`vendorPortal.invoiceStatus.${i.status}`)}{i.reviewReason && <div className="text-xs text-ink-muted">{i.reviewReason}</div>}
                {i.vendorNote && <div className="text-xs text-ink-muted">{i.vendorNote}</div>}</td>
              <td className="whitespace-nowrap">{invoiceReviewActions(i, canReview).map((a) => (
                <Button key={a} variant={a === 'accept' ? 'primary' : 'danger'} className="ml-1" loading={review.isPending} onClick={() => {
                  const reason = a === 'reject' ? window.prompt(t('vendorPortal.internal.rejectAsk')) ?? '' : undefined;
                  if (a === 'reject' && !reason?.trim()) return;
                  review.mutate({ id: i.id, action: a, rowVersion: i.rowVersion, reason });
                }}>{t(`vendorPortal.internal.${a}`)}</Button>
              ))}</td>
            </tr>
          ))}</tbody>
        </table>
      )}
      <p className="mt-2 text-xs text-ink-muted">{t('vendorPortal.internal.hint')}</p>
    </Card>
  );
}
