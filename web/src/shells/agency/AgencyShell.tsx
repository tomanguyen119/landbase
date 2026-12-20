import { useTranslation } from 'react-i18next';
import { PortalShell } from '../portal/PortalShell';

/** Agency portal shell (ADR-044): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function AgencyShell() {
  const { t } = useTranslation();
  return <PortalShell title={t('agencyPortal.title')} home="/agency" links={[
    { to: '/agency', label: t('agencyPortal.home'), short: t('shell.tab.cart'), end: true },
    { to: '/agency/deals', label: t('agencyPortal.deals'), short: t('shell.tab.deals') },
    { to: '/agency/commission', label: t('agencyPortal.commission'), short: t('shell.tab.commission') },
    { to: '/agency/security', label: t('auth.security'), short: t('shell.tab.security') },
  ]} />;
}
