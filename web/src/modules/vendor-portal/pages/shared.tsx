import type { TFunction } from 'i18next';
import { Badge as DsBadge, DataTable, type DataColumn, type Tone } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import type { VendorInvoice } from '../api';

export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

const tone: Record<string, Tone> = { SUBMITTED: 'warning', ACCEPTED: 'success', REJECTED: 'danger', CONFIRMED: 'success', DECLINED: 'danger' };
/** Invoice review status / my answer to an order – design-system Badge tones. */
export function Badge({ code, label }: { code: string; label: string }) {
  return <DsBadge tone={tone[code] ?? 'neutral'}>{label}</DsBadge>;
}

/** Invoices as the supplier sees them: declared amounts, review status and the reason of a rejection. */
export function InvoiceTable({ invoices, t, showOrder = true }: { invoices: VendorInvoice[]; t: TFunction; showOrder?: boolean }) {
  const columns: DataColumn<VendorInvoice>[] = [
    { key: 'no', header: t('vendorPortal.invoiceNo'), cell: (i) => <span className="font-mono">{i.invoiceNo}</span> },
    ...(showOrder ? [{ key: 'order', header: t('vendorPortal.orderNo'), cell: (i: VendorInvoice) => <span className="font-mono">{i.orderNo}</span> }] : []),
    { key: 'date', header: t('vendorPortal.invoiceDate'), cell: (i) => <span className="num whitespace-nowrap">{formatDate(i.invoiceDate)}</span> },
    { key: 'before', header: t('vendorPortal.amountBeforeTax'), numeric: true, cell: (i) => formatVnd(i.amountBeforeTax) },
    { key: 'vat', header: t('vendorPortal.vat'), numeric: true, cell: (i) => formatVnd(i.vatAmount) },
    { key: 'total', header: t('vendorPortal.total'), numeric: true, cell: (i) => formatVnd(i.totalAmount) },
    { key: 'status', header: t('vendorPortal.invoiceStatusLabel'), cell: (i) => (
      <>
        <Badge code={i.status} label={t(`vendorPortal.invoiceStatus.${i.status}`)} />
        {i.reviewReason && <div className="mt-1 text-caption text-ink-muted">{i.reviewReason}</div>}
      </>
    ) },
  ];
  return <DataTable caption={t('vendorPortal.invoices')} columns={columns} rows={invoices} rowKey={(i) => i.id} />;
}
