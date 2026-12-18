import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { useVendorInvoices } from '../api';
import { InvoiceTable } from './shared';

/** Invoices my company has submitted (ADR-075): declared amounts and the developer's review. No payment status here (BQ-140). */
export function VendorInvoicesPage() {
  const { t } = useTranslation();
  const q = useVendorInvoices();
  return (
    <>
      <PageHeader title={t('vendorPortal.invoices')} actions={
        <Link className="rounded-md bg-primary px-3 py-1.5 text-sm font-medium text-white hover:bg-primary-dark" to="/vendor/invoices/new">{t('vendorPortal.submitInvoice')}</Link>
      } />
      <p className="mb-3 text-xs text-ink-muted">{t('vendorPortal.invoiceHint')}</p>
      <Card>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
          ? <EmptyState>{t('vendorPortal.noInvoices')}</EmptyState> : <InvoiceTable invoices={q.data} t={t} />}
      </Card>
    </>
  );
}
