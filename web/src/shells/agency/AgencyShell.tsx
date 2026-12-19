import { LogOut } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { NavLink, Outlet, useNavigate } from 'react-router';
import { cx } from '../../design-system';
import { logout } from '../../platform/auth/session';
import { HelpLink } from '../../platform/help/HelpLink';

/** Agency portal shell (ADR-044): a separate, simple layout – no internal navigation, legal-entity switcher or assistant. */
export function AgencyShell() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const link = ({ isActive }: { isActive: boolean }) => cx('rounded px-2 py-1 text-sm', isActive ? 'bg-white/20 font-medium' : 'hover:bg-white/10');
  return (
    <div className="flex min-h-screen flex-col">
      <header className="flex h-12 items-center gap-3 bg-navy px-3 text-white">
        <span className="font-semibold tracking-wide">{t('agencyPortal.title')}</span>
        <nav aria-label={t('shell.menu')} className="flex gap-1">
          <NavLink to="/agency" end className={link}>{t('agencyPortal.home')}</NavLink>
          <NavLink to="/agency/deals" className={link}>{t('agencyPortal.deals')}</NavLink>
          <NavLink to="/agency/commission" className={link}>{t('agencyPortal.commission')}</NavLink>
          <NavLink to="/agency/security" className={link}>{t('auth.security')}</NavLink>
        </nav>
        <div className="ml-auto flex items-center gap-2 text-sm">
          <HelpLink />
          <button className="flex items-center gap-1 rounded px-2 py-1 hover:bg-white/10" onClick={async () => {
            await logout();
            nav('/auth/login', { replace: true });
          }}>
            <LogOut className="h-4 w-4" aria-hidden />
            <span className="hidden sm:inline">{t('auth.logout')}</span>
          </button>
        </div>
      </header>
      <main id="main" className="mx-auto w-full max-w-5xl flex-1 p-4 md:p-6">
        <Outlet />
      </main>
    </div>
  );
}
