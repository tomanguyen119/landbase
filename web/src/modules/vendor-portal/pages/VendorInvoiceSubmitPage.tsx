import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useSearchParams } from 'react-router';
import { Button, Card, DatePicker, ErrorState, Input, Loading, PageHeader, Select, Textarea, useToast } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { INVOICE_FILE_ACCEPT, invoiceTotal, parseDong, useSubmitInvoice, useVendorOrders, type InvoiceForm } from '../api';
import { businessToday } from './shared';

const INVOICEABLE = ['ISSUED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED'];

/** Submit an invoice for one of my orders (ADR-075): number, date, amounts as declared by us and the PDF / XML file. */
export function VendorInvoiceSubmitPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [params] = useSearchParams();
  const orders = useVendorOrders();
  const submit = useSubmitInvoice();
  const toast = useToast();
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
          submit.mutate({ form: f, file }, { onSuccess: () => {
            toast.show({ tone: 'success', title: t('vendorPortal.mobile.invoiceSent', { no: f.invoiceNo.trim() }) });
            nav('/vendor/invoices');
          } });
        }}>
          <Select label={t('vendorPortal.order')} value={f.orderId ? String(f.orderId) : ''} onChange={(e) => set({ orderId: Number(e.target.value) })} required
            placeholder={t('vendorPortal.chooseOrder')} options={choices.map((o) => ({ value: String(o.id), label: `${o.orderNo} · ${formatVnd(o.totalAmount)}` }))} />
          <div className="grid gap-3 sm:grid-cols-2">
            <Input label={t('vendorPortal.invoiceNo')} value={f.invoiceNo} maxLength={50} required onChange={(e) => set({ invoiceNo: e.target.value })} />
            <DatePicker label={t('vendorPortal.invoiceDate')} value={f.invoiceDate} max={businessToday()} required onChange={(v) => set({ invoiceDate: v })} />
            <Input label={t('vendorPortal.amountBeforeTax')} numeric suffix="₫" inputMode="numeric" value={f.amountBeforeTax} required
              onChange={(e) => set({ amountBeforeTax: e.target.value })} />
            <Input label={t('vendorPortal.vat')} numeric suffix="₫" inputMode="numeric" value={f.vatAmount} onChange={(e) => set({ vatAmount: e.target.value })} />
          </div>
          <p className="text-sm">{t('vendorPortal.total')}: <b className="num">{Number.isNaN(total) ? '—' : formatVnd(total)}</b>
            {!amountsOk && f.amountBeforeTax !== '' && <span className="ml-2 text-danger-fg">{t('vendorPortal.amountInvalid')}</span>}</p>
          <label className="grid gap-1 text-sm font-medium">{t('vendorPortal.invoiceFile')}
            <input type="file" accept={INVOICE_FILE_ACCEPT} required onChange={(e) => setFile(e.target.files?.[0] ?? null)}
              className="text-sm font-normal file:mr-2 file:min-h-10 file:rounded-md file:border file:border-line-strong file:bg-surface file:px-3 file:text-sm" />
            <span className="text-caption font-normal text-ink-muted">{t('vendorPortal.invoiceFileHint')}</span>
          </label>
          <Textarea label={t('vendorPortal.note')} rows={2} maxLength={1000} value={f.note} onChange={(e) => set({ note: e.target.value })} />
          <p className="text-caption text-ink-muted">{t('vendorPortal.declaredHint')}</p>
          {submit.isError && <ErrorState error={submit.error} />}
          <div className="flex flex-col-reverse gap-2 sm:flex-row [&_button]:min-h-11 sm:[&_button]:min-h-8">
            <Button variant="primary" type="submit" disabled={!ready} loading={submit.isPending}>{t('vendorPortal.send')}</Button>
            <Button type="button" variant="ghost" onClick={() => nav(-1)}>{t('vendorPortal.back')}</Button>
          </div>
        </form>
      </Card>
    </>
  );
}
