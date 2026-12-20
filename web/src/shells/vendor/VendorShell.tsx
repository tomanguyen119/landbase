import { FileText, Package, ShieldCheck } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { PortalShell } from '../customer/PortalShell';

/** Vendor portal shell (ADR-046): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function VendorShell() {
  const { t } = useTranslation();
  return (
    <PortalShell title={t('vendorPortal.title')} destinations={[
      { key: 'orders', to: '/vendor', end: true, label: t('vendorPortal.orders'), icon: Package },
      { key: 'invoices', to: '/vendor/invoices', label: t('vendorPortal.invoices'), icon: FileText },
      { key: 'security', to: '/vendor/security', label: t('auth.security'), icon: ShieldCheck },
    ]} />
  );
}
