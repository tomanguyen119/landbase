import { LcInvoice, LcPackage, LcSecurity } from '../../design-system/icons';
import { useTranslation } from 'react-i18next';
import { PortalShell } from '../customer/PortalShell';

/** Vendor portal shell (ADR-046): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function VendorShell() {
  const { t } = useTranslation();
  return (
    <PortalShell title={t('vendorPortal.title')} destinations={[
      { key: 'orders', short: t('shell.tab.orders'), to: '/vendor', end: true, label: t('vendorPortal.orders'), icon: LcPackage },
      { key: 'invoices', short: t('shell.tab.invoices'), to: '/vendor/invoices', label: t('vendorPortal.invoices'), icon: LcInvoice },
      { key: 'security', short: t('shell.tab.security'), to: '/vendor/security', label: t('auth.security'), icon: LcSecurity },
    ]} />
  );
}
