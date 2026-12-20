import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useSearchParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { INVOICE_FILE_ACCEPT, invoiceTotal, parseDong, useSubmitInvoice, useVendorOrders, type InvoiceForm } from '../api';
import { businessToday, inputCls } from './shared';
import { DateInput } from '../../../design-system/DateInput';

const INVOICEABLE = ['ISSUED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED'];

/** Submit an invoice for one of my orders (ADR-075): number, date, amounts as declared by us and the PDF / XML file. */
export function VendorInvoiceSubmitPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [params] = useSearchParams();
  const orders = useVendorOrders();
  const submit = useSubmitInvoice();
  const [f, setF] = useState<InvoiceForm>({ orderId: Number(params.get('orderId')) || 0, invoiceNo: '', invoiceDate: businessToday(), amountBeforeTax: '',
    vatAmount: '0', note: '' });
  const [file, setFile] = useState<File | null>(null);
  if (orders.isPending) return <Loading />;
  if (orders.isError) return <ErrorState error={orders.error} onRetry={() => void orders.refetch()} />;
  const choices = orders.data.filter((o) => INVOICEABLE.includes(o.status));
  const total = invoiceTotal(f);
  const amountsOk = parseDong(f.amountBeforeTax) > 0 && !Number.isNaN(total);
  const ready = f.orderId > 0 && f.invoiceNo.trim() !== '' && f.invoiceDate !== '' && amountsOk && file !== null;
  const set = (p: Partial<InvoiceForm>) => setF({ ...f, ...p });
  return (
    <>
      <PageHeader title={t('vendorPortal.submitInvoice')} />
      <Card>
        <form className="grid max-w-xl gap-3" onSubmit={(e) => {
          e.preventDefault();
          if (!ready || !file) return;
          submit.mutate({ form: f, file }, { onSuccess: () => nav('/vendor/invoices') });
        }}>
          <label className="grid gap-1 text-sm">{t('vendorPortal.order')}
            <select className={inputCls} value={f.orderId || ''} onChange={(e) => set({ orderId: Number(e.target.value) })} required>
              <option value="">{t('vendorPortal.chooseOrder')}</option>
              {choices.map((o) => <option key={o.id} value={o.id}>{o.orderNo} · {formatVnd(o.totalAmount)}</option>)}
            </select>
          </label>
          <div className="grid gap-3 sm:grid-cols-2">
            <label className="grid gap-1 text-sm">{t('vendorPortal.invoiceNo')}
              <input className={inputCls} value={f.invoiceNo} maxLength={50} required onChange={(e) => set({ invoiceNo: e.target.value })} />
            </label>
            <label className="grid gap-1 text-sm">{t('vendorPortal.invoiceDate')}
              <DateInput className={inputCls} value={f.invoiceDate} max={businessToday()} required onChange={(e) => set({ invoiceDate: e.target.value })} />
            </label>
            <label className="grid gap-1 text-sm">{t('vendorPortal.amountBeforeTax')}
              <input className={`${inputCls} text-right`} inputMode="numeric" value={f.amountBeforeTax} required
                onChange={(e) => set({ amountBeforeTax: e.target.value })} />
            </label>
            <label className="grid gap-1 text-sm">{t('vendorPortal.vat')}
              <input className={`${inputCls} text-right`} inputMode="numeric" value={f.vatAmount} onChange={(e) => set({ vatAmount: e.target.value })} />
            </label>
          </div>
          <p className="text-sm">{t('vendorPortal.total')}: <b>{Number.isNaN(total) ? '—' : formatVnd(total)}</b>
            {!amountsOk && f.amountBeforeTax !== '' && <span className="ml-2 text-danger-fg">{t('vendorPortal.amountInvalid')}</span>}</p>
          <label className="grid gap-1 text-sm">{t('vendorPortal.invoiceFile')}
            <input type="file" accept={INVOICE_FILE_ACCEPT} required onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
            <span className="text-xs text-ink-muted">{t('vendorPortal.invoiceFileHint')}</span>
          </label>
          <label className="grid gap-1 text-sm">{t('vendorPortal.note')}
            <textarea className={inputCls} rows={2} maxLength={1000} value={f.note} onChange={(e) => set({ note: e.target.value })} />
          </label>
          <p className="text-xs text-ink-muted">{t('vendorPortal.declaredHint')}</p>
          {submit.isError && <ErrorState error={submit.error} />}
          <div className="flex gap-2">
            <Button variant="primary" type="submit" disabled={!ready} loading={submit.isPending}>{t('vendorPortal.send')}</Button>
            <Button type="button" variant="ghost" onClick={() => nav(-1)}>{t('vendorPortal.back')}</Button>
          </div>
        </form>
      </Card>
    </>
  );
}
