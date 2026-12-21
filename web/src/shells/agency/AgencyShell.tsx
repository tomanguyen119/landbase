import { LcCommission, LcProject, LcSecurity, LcTransaction } from '../../design-system/icons';
import { useTranslation } from 'react-i18next';
import { PortalShell } from '../customer/PortalShell';

/** Agency portal shell (ADR-044): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function AgencyShell() {
  const { t } = useTranslation();
  return (
    <PortalShell title={t('agencyPortal.title')} destinations={[
      { key: 'home', short: t('shell.tab.cart'), to: '/agency', end: true, label: t('agencyPortal.home'), icon: LcProject },
      { key: 'deals', short: t('shell.tab.deals'), to: '/agency/deals', label: t('agencyPortal.deals'), icon: LcTransaction },
      { key: 'commission', short: t('shell.tab.commission'), to: '/agency/commission', label: t('agencyPortal.commission'), icon: LcCommission },
      { key: 'security', short: t('shell.tab.security'), to: '/agency/security', label: t('auth.security'), icon: LcSecurity },
    ]} />
  );
}
