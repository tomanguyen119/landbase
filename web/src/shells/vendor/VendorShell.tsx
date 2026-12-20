import { useTranslation } from 'react-i18next';
import { PortalShell } from '../portal/PortalShell';

/** Vendor portal shell (ADR-046): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function VendorShell() {
  const { t } = useTranslation();
  return <PortalShell title={t('vendorPortal.title')} home="/vendor" links={[
    { to: '/vendor', label: t('vendorPortal.orders'), end: true },
    { to: '/vendor/invoices', label: t('vendorPortal.invoices') },
    { to: '/vendor/security', label: t('auth.security') },
  ]} />;
}
