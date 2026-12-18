import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { remaining, useVendorOrder } from '../api';

/** One purchase order issued to my company: lines with the quantity received so far, and the goods receipts (ADR-046). */
export function VendorOrderPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useVendorOrder(id);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const { order: o, lines, receipts } = q.data;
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
      </div>
    </>
  );
}
