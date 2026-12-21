import { LcHome, LcSecurity, LcSupport } from '../../design-system/icons';
import { useTranslation } from 'react-i18next';
import { PortalShell } from './PortalShell';

/** Customer portal shell (ADR-043): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function CustomerShell() {
  const { t } = useTranslation();
  return (
    <PortalShell title={t('portal.title')} destinations={[
      { key: 'home', short: t('shell.tab.assets'), to: '/portal', end: true, label: t('portal.home'), icon: LcHome },
      { key: 'tickets', short: t('shell.tab.support'), to: '/portal/tickets', label: t('portal.tickets'), icon: LcSupport },
      { key: 'security', short: t('shell.tab.security'), to: '/portal/security', label: t('auth.security'), icon: LcSecurity },
    ]} />
  );
}
