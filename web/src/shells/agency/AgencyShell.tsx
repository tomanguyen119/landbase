import { useTranslation } from 'react-i18next';
import { PortalShell } from '../portal/PortalShell';

/** Agency portal shell (ADR-044): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function AgencyShell() {
  const { t } = useTranslation();
  return <PortalShell title={t('agencyPortal.title')} home="/agency" links={[
    { to: '/agency', label: t('agencyPortal.home'), end: true },
    { to: '/agency/deals', label: t('agencyPortal.deals') },
    { to: '/agency/commission', label: t('agencyPortal.commission') },
    { to: '/agency/security', label: t('auth.security') },
  ]} />;
}
