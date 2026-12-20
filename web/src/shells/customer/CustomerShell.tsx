import { House, MessageSquareText, ShieldCheck } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { PortalShell } from './PortalShell';

/** Customer portal shell (ADR-043): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function CustomerShell() {
  const { t } = useTranslation();
  return (
    <PortalShell title={t('portal.title')} destinations={[
      { key: 'home', to: '/portal', end: true, label: t('portal.home'), icon: House },
      { key: 'tickets', to: '/portal/tickets', label: t('portal.tickets'), icon: MessageSquareText },
      { key: 'security', to: '/portal/security', label: t('auth.security'), icon: ShieldCheck },
    ]} />
  );
}
