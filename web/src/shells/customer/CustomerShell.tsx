import { useTranslation } from 'react-i18next';
import { PortalShell } from '../portal/PortalShell';

/** Customer portal shell (ADR-043): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function CustomerShell() {
  const { t } = useTranslation();
  return <PortalShell title={t('portal.title')} home="/portal" links={[
    { to: '/portal', label: t('portal.home'), end: true },
    { to: '/portal/tickets', label: t('portal.tickets') },
    { to: '/portal/security', label: t('auth.security') },
  ]} />;
}
