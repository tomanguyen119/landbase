import { FilePlus2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Card, cx, EmptyState, ErrorState, focusRing, Loading, PageHeader } from '../../../design-system';
import { useVendorInvoices } from '../api';
import { InvoiceTable } from './shared';

/** A link styled as the primary button (design-system Button look; text-on-primary in both themes). */
export const primaryLinkCls = cx('inline-flex min-h-11 items-center gap-2 rounded-md bg-primary px-3 py-1.5 text-sm font-medium text-on-primary shadow-card hover:bg-primary-dark sm:min-h-8',
  focusRing);

/** Invoices my company has submitted (ADR-075): declared amounts and the developer's review. No payment status here (BQ-140). */
export function VendorInvoicesPage() {
  const { t } = useTranslation();
  const q = useVendorInvoices();
  return (
    <>
      <PageHeader title={t('vendorPortal.invoices')} description={t('vendorPortal.invoiceHint')} actions={
        <Link className={primaryLinkCls} to="/vendor/invoices/new"><FilePlus2 className="h-4 w-4" aria-hidden />{t('vendorPortal.submitInvoice')}</Link>
      } />
      <Card padding={q.data?.length ? 'none' : 'md'}>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
          ? <EmptyState>{t('vendorPortal.noInvoices')}</EmptyState> : <InvoiceTable invoices={q.data} t={t} />}
      </Card>
    </>
  );
}
