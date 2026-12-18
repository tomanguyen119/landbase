import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import type { VendorInvoice } from '../api';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, string> = {
  SUBMITTED: 'bg-warning-soft text-warning', ACCEPTED: 'bg-success-soft text-success', REJECTED: 'bg-danger-soft text-danger',
  CONFIRMED: 'bg-success-soft text-success', DECLINED: 'bg-danger-soft text-danger',
};
export function Badge({ code, label }: { code: string; label: string }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[code] ?? 'bg-surface-2')}>{label}</span>;
}

/** Invoices as the supplier sees them: declared amounts, review status and the reason of a rejection. */
export function InvoiceTable({ invoices, t, showOrder = true }: { invoices: VendorInvoice[]; t: TFunction; showOrder?: boolean }) {
  return (
    <table className="w-full text-sm">
      <thead><tr className="text-left text-ink-muted">
        <th>{t('vendorPortal.invoiceNo')}</th>{showOrder && <th>{t('vendorPortal.orderNo')}</th>}<th>{t('vendorPortal.invoiceDate')}</th>
        <th className="text-right">{t('vendorPortal.amountBeforeTax')}</th><th className="text-right">{t('vendorPortal.vat')}</th>
        <th className="text-right">{t('vendorPortal.total')}</th><th>{t('vendorPortal.invoiceStatusLabel')}</th>
      </tr></thead>
      <tbody>
        {invoices.map((i) => (
          <tr key={i.id} className="border-t border-line align-top">
            <td className="font-mono">{i.invoiceNo}</td>{showOrder && <td className="font-mono">{i.orderNo}</td>}<td>{formatDate(i.invoiceDate)}</td>
            <td className="text-right tabular-nums">{formatVnd(i.amountBeforeTax)}</td><td className="text-right tabular-nums">{formatVnd(i.vatAmount)}</td>
            <td className="text-right tabular-nums">{formatVnd(i.totalAmount)}</td>
            <td>
              <Badge code={i.status} label={t(`vendorPortal.invoiceStatus.${i.status}`)} />
              {i.reviewReason && <div className="mt-1 text-xs text-ink-muted">{i.reviewReason}</div>}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
