import { LogOut } from 'lucide-react';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router';
import { cx } from '../../design-system';
import { Logo } from '../../design-system/Logo';
import { logout } from '../../platform/auth/session';
import { HelpLink } from '../../platform/help/HelpLink';

export type PortalLink = { to: string; label: string; end?: boolean };

/**
 * Shared frame of the customer / agency / vendor portals: navy bar with the LandCore mark and the portal name; the sections sit in the bar on
 * wide screens and in a second, sideways-scrolling tab row on phones (never wrapping into clipped lines).
 */
export function PortalShell({ title, home, links }: { title: string; home: string; links: PortalLink[] }) {
  const { t } = useTranslation();
  const nav = useNavigate();
  const { pathname } = useLocation();
  const tabs = useRef<HTMLElement>(null);
  // keep the current section visible in the phone tab row
  useEffect(() => { tabs.current?.querySelector('[aria-current="page"]')?.scrollIntoView?.({ inline: 'nearest', block: 'nearest' }); }, [pathname]);
  const pill = ({ isActive }: { isActive: boolean }) => cx('whitespace-nowrap rounded-lg px-3 py-1.5 text-sm transition-colors duration-150',
    isActive ? 'bg-white/15 font-medium text-white' : 'text-white/75 hover:bg-white/10 hover:text-white');
  const tab = ({ isActive }: { isActive: boolean }) => cx('shrink-0 whitespace-nowrap border-b-2 px-1 pb-2.5 pt-2 text-sm transition-colors duration-150',
    isActive ? 'border-gold font-medium text-white' : 'border-transparent text-white/70 hover:text-white');
  return (
    <div className="flex min-h-screen flex-col">
      <a href="#main" className="sr-only focus:not-sr-only focus:absolute focus:left-2 focus:top-2 focus:z-50 focus:rounded focus:bg-surface focus:p-2">
        {t('shell.skip')}
      </a>
      <header className="sticky top-0 z-40 border-b border-white/10 bg-navy text-white">
        <div className="mx-auto flex h-14 w-full max-w-6xl items-center gap-3 px-4">
          <Link to={home} aria-label={t('app.name')} className="shrink-0 rounded-md"><Logo compact /></Link>
          <div className="h-5 w-px shrink-0 bg-white/15" aria-hidden />
          <span className="min-w-0 truncate text-sm font-medium text-white/90">{title}</span>
          <nav aria-label={t('shell.menu')} className="ml-4 hidden items-center gap-1 md:flex">
            {links.map((l) => <NavLink key={l.to} to={l.to} end={l.end} className={pill}>{l.label}</NavLink>)}
          </nav>
          <div className="ml-auto flex shrink-0 items-center gap-1 text-sm">
            <HelpLink />
            <button className="flex h-9 items-center gap-1.5 rounded-lg px-2.5 text-white/80 transition-colors duration-150 hover:bg-white/10 hover:text-white"
              aria-label={t('auth.logout')} onClick={async () => { await logout(); nav('/auth/login', { replace: true }); }}>
              <LogOut className="h-4 w-4" aria-hidden />
              <span className="hidden sm:inline">{t('auth.logout')}</span>
            </button>
          </div>
        </div>
        <nav ref={tabs} aria-label={t('shell.menu')}
          className="lb-scroll flex gap-5 overflow-x-auto scroll-px-4 px-4 pr-8 [mask-image:linear-gradient(to_right,#000_calc(100%-2rem),transparent)] md:hidden">
          {links.map((l) => <NavLink key={l.to} to={l.to} end={l.end} className={tab}>{l.label}</NavLink>)}
        </nav>
      </header>
      <main id="main" className="mx-auto w-full max-w-6xl flex-1 p-4 pb-[max(2.5rem,env(safe-area-inset-bottom))] md:p-6">
        <Outlet />
      </main>
    </div>
  );
}
