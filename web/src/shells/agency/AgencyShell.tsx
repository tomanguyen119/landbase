import { Building2, Handshake, ShieldCheck, Wallet } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { PortalShell } from '../customer/PortalShell';

/** Agency portal shell (ADR-044): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function AgencyShell() {
  const { t } = useTranslation();
  return (
    <PortalShell title={t('agencyPortal.title')} destinations={[
      { key: 'home', to: '/agency', end: true, label: t('agencyPortal.home'), icon: Building2 },
      { key: 'deals', to: '/agency/deals', label: t('agencyPortal.deals'), icon: Handshake },
      { key: 'commission', to: '/agency/commission', label: t('agencyPortal.commission'), icon: Wallet },
      { key: 'security', to: '/agency/security', label: t('auth.security'), icon: ShieldCheck },
    ]} />
  );
}
