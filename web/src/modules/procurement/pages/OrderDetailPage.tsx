import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, DatePicker, ErrorState, Input, LedgerTable, Loading, PageHeader, useConfirm, useToast } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { invoiceReviewActions, openInvoiceFile, orderActions, useOrder, useOrderAction, useOrderVendorActivity, useReceive, useReviewInvoice } from '../api';
import { useOverBudgetApproval } from '../overBudget';
import { businessToday, PurStatus } from './shared';
import { AiContextActions } from '../../../domain-ui/AiContextActions';

/** One purchase order: issue by a second person, receipts line by line, cancel / close. */
export function OrderDetailPage() {
  const { t } = useTranslation();
  const { prompt } = useConfirm();
  const toast = useToast();
  const id = Number(useParams().id);
  const q = useOrder(id);
  const me = useAuthStore((s) => s.me?.userId);
  const canCreate = useCan('pur.order.create');
  const canIssue = useCan('pur.order.issue');
  const canReceive = useCan('pur.receipt.manage');
  const act = useOrderAction();
  const withOverBudgetReason = useOverBudgetApproval();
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
        <>
          {orderActions(o, me, canCreate, canIssue).map((a) => (
            <Button key={a} variant={a === 'issue' ? 'primary' : a === 'cancel' ? 'danger' : undefined} loading={act.isPending} onClick={async () => {
              const reason = a !== 'issue'
                ? await prompt({ title: t(`pur.act.${a}`), label: t('pur.reasonAsk'), confirmLabel: t(`pur.act.${a}`), cancelLabel: t('app.back'),
                  tone: a === 'cancel' ? 'danger' : 'default' }) ?? ''
                : undefined;
              if (a !== 'issue' && !reason?.trim()) return;
              if (a !== 'issue') { act.mutate({ id: o.id, action: a, rowVersion: o.rowVersion, reason }); return; }
              // FIN_BUDGET_CONTROL = REQUIRE_APPROVAL: an overrun is issued only with the issuer's reason (LD-020)
              await withOverBudgetReason((overBudgetReason) => act.mutateAsync({ id: o.id, action: a, rowVersion: o.rowVersion, overBudgetReason }),
                { confirmLabel: t('pur.act.issue'), reset: act.reset });
            }}>{t(`pur.act.${a}`)}</Button>
          ))}
        </>
      }>
        <span className="flex flex-wrap items-center gap-2"><PurStatus status={o.status} t={t} /><span className="num">{formatDate(o.orderDate)}</span> ·
          <Link className="num text-link underline-offset-2 hover:underline" to={`/app/pur/requests/${o.requestId}`}>{o.requestNo}</Link>
          · {t('pur.subTotal')} <span className="num">{formatVnd(o.subTotal)}</span> · {t('pur.vat')} <span className="num">{formatVnd(o.vatAmount)}</span> ·
          <b className="num text-ink">{formatVnd(o.totalAmount)}</b>
          {o.paymentTermDays != null && <> · {t('pur.paymentTermShow', { n: o.paymentTermDays })}</>}</span>
      </PageHeader>
      <AiContextActions entity={{ type: 'pur.PurchaseOrder', id, label: o.orderNo }} />
      {[act, receive].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {o.status === 'DRAFT' && <p className="mb-3 rounded-md bg-info-soft px-3 py-2 text-caption text-info-fg">{t('pur.issueHint')}</p>}
      {o.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('pur.reason')}: {o.statusReason}</p>}
      <div className="flex flex-col gap-4 xl:gap-6">
      <Card title={t('pur.items')} padding="none">
        <form onSubmit={(e) => {
          e.preventDefault();
          const lines = Object.entries(qty).map(([k, v]) => ({ orderLineId: Number(k), quantity: Number(v.replace(',', '.')) })).filter((x) => x.quantity > 0);
          receive.mutate({ id: o.id, receivedDate: date, lines }, { onSuccess: () => { setQty({}); toast.show({ title: t('pur.receivedOk'), tone: 'success' }); } });
        }}>
          <LedgerTable caption={t('pur.items')} rows={o.lines} rowKey={(l) => l.id}
            columns={[
              { key: 'item', header: t('pur.item'), cell: (l) => l.description },
              { key: 'code', header: t('pur.costCode'), cell: (l) => <span className="font-mono">{l.costCode ?? '—'}</span> },
              { key: 'unit', header: t('pur.unit'), cell: (l) => l.unit },
              { key: 'qty', header: t('pur.qty'), numeric: true, cell: (l) => formatNumber(l.quantity) },
              { key: 'received', header: t('pur.received'), numeric: true, cell: (l) => formatNumber(l.receivedQuantity) },
              { key: 'amount', header: t('pur.amount'), numeric: true, cell: (l) => formatVnd(l.amount) },
              ...(receivable ? [{ key: 'now', header: t('pur.receiveNow'), numeric: true, cell: (l: (typeof o.lines)[number]) => (
                <Input hideLabel numeric className="ml-auto w-24" inputMode="decimal" label={`${t('pur.receiveNow')} – ${l.description}`} disabled={l.receivedQuantity >= l.quantity}
                  value={qty[l.id] ?? ''} onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} />) }] : []),
            ]}
            totals={[{ key: 'total', cells: { item: t('pur.subTotal'), amount: formatVnd(o.subTotal) } }]} />
          {receivable && (
            <div className="flex flex-wrap items-end gap-2 border-t border-line px-4 py-3">
              <DatePicker className="w-48" label={t('pur.receivedDate')} value={date} max={businessToday()} onChange={setDate} />
              <Button variant="primary" type="submit" loading={receive.isPending}>{t('pur.receive')}</Button>
            </div>
          )}
        </form>
      </Card>
      {o.status !== 'DRAFT' && <VendorActivityCard orderId={o.id} />}
      {o.receipts.length > 0 && (
        <Card title={t('pur.receipts')}>
          <ul className="flex flex-col divide-y divide-line text-sm">{o.receipts.map((r) => (
            <li key={r.id} className="py-2 first:pt-0 last:pb-0"><span className="num font-mono">{r.receiptNo}</span> · <span className="num">{formatDate(r.receivedDate)}</span> ·
              {' '}{r.lines.length} {t('pur.lines')}{r.note && ` · ${r.note}`}</li>))}</ul>
        </Card>
      )}
      </div>
    </>
  );
}

/** The supplier's answer and the invoices it submitted on the vendor portal (ADR-075); reviewers accept (documents in order) or reject with a reason. */
function VendorActivityCard({ orderId }: { orderId: number }) {
  const { t } = useTranslation();
  const q = useOrderVendorActivity(orderId);
  const review = useReviewInvoice();
  const { prompt } = useConfirm();
  if (q.isPending) return null;
  if (q.isError) return <ErrorState error={q.error} />;
  const { response: r, invoices, canReview } = q.data;
  return (
    <Card title={t('vendorPortal.internal.title')} footer={<p className="mr-auto text-caption text-ink-muted">{t('vendorPortal.internal.hint')}</p>}>
      <p className="text-sm">
        {r ? <>{t(`vendorPortal.responseStatus.${r.response}`)} · {formatDate(r.respondedAt)}
          {r.promisedDate && <> · {t('vendorPortal.promisedDate')} {formatDate(r.promisedDate)}</>}
          {r.note && <> · {r.note}</>}</> : <span className="text-ink-muted">{t('vendorPortal.internal.noResponse')}</span>}
      </p>
      {review.isError && <div className="mt-2"><ErrorState error={review.error} /></div>}
      {invoices.length === 0 ? <p className="mt-2 text-sm text-ink-muted">{t('vendorPortal.noInvoices')}</p> : (
        <div className="-mx-4 mt-3 border-y border-line">
          <LedgerTable caption={t('vendorPortal.internal.title')} rows={invoices} rowKey={(i) => i.id}
            columns={[
              { key: 'no', header: t('vendorPortal.invoiceNo'), className: 'align-top', cell: (i) => (
                <button type="button" className="num rounded-sm font-mono text-link underline-offset-2 hover:underline focus-ring" onClick={() => void openInvoiceFile(i.documentId)}>{i.invoiceNo}</button>) },
              { key: 'date', header: t('vendorPortal.invoiceDate'), className: 'align-top', cell: (i) => <span className="num">{formatDate(i.invoiceDate)}</span> },
              { key: 'before', header: t('vendorPortal.amountBeforeTax'), numeric: true, className: 'align-top', cell: (i) => formatVnd(i.amountBeforeTax) },
              { key: 'vat', header: t('vendorPortal.vat'), numeric: true, className: 'align-top', cell: (i) => formatVnd(i.vatAmount) },
              { key: 'total', header: t('vendorPortal.total'), numeric: true, className: 'align-top', cell: (i) => formatVnd(i.totalAmount) },
              { key: 'status', header: t('vendorPortal.invoiceStatusLabel'), className: 'align-top', cell: (i) => (
                <>{t(`vendorPortal.invoiceStatus.${i.status}`)}{i.reviewReason && <div className="text-caption text-ink-muted">{i.reviewReason}</div>}
                  {i.vendorNote && <div className="text-caption text-ink-muted">{i.vendorNote}</div>}</>) },
              { key: 'act', header: <span className="sr-only">{t('vendorPortal.invoiceStatusLabel')}</span>, className: 'align-top whitespace-nowrap', cell: (i) => (
                <div className="flex gap-1.5">{invoiceReviewActions(i, canReview).map((a) => (
                  <Button key={a} size="sm" variant={a === 'accept' ? 'primary' : 'danger'} loading={review.isPending} onClick={async () => {
                    const reason = a === 'reject'
                      ? await prompt({ title: `${t('vendorPortal.internal.reject')} ${i.invoiceNo}`, label: t('vendorPortal.internal.rejectAsk'),
                        confirmLabel: t('vendorPortal.internal.reject'), cancelLabel: t('app.back'), tone: 'danger' }) ?? ''
                      : undefined;
                    if (a === 'reject' && !reason?.trim()) return;
                    review.mutate({ id: i.id, action: a, rowVersion: i.rowVersion, reason });
                  }}>{t(`vendorPortal.internal.${a}`)}</Button>
                ))}</div>) },
            ]} />
        </div>
      )}
    </Card>
  );
}
