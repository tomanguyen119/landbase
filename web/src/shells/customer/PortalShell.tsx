import { LogOut, type LucideIcon } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { NavLink, Outlet, useNavigate } from 'react-router';
import { cx } from '../../design-system';
import { LogoMark } from '../../design-system/Logo';
import { ThemeMenu } from '../../design-system/ThemeMenu';
import { MobileTabBar } from '../../design-system/shell/MobileTabBar';
import { TopbarButton, TopbarFrame, topbarToolsCls } from '../../design-system/shell/Topbar';
import { PHONE_QUERY, useMediaQuery } from '../../design-system/shell/useMediaQuery';
import { logout } from '../../platform/auth/session';
import { HelpLink } from '../../platform/help/HelpLink';

/** A destination of an external portal: the same links the portal always had (routes and permissions unchanged). */
export type PortalDestination = { key: string; to: string; label: string; icon: LucideIcon; end?: boolean };

/**
 * Shared layout of the customer (ADR-043), agency (ADR-044) and vendor (ADR-046) portals – wave 2, mobile: the LandCore light glass top bar,
 * the destinations as links on tablet / desktop and as a bottom tab bar on phones (< 640 px). Still no internal navigation, legal-entity
 * switcher or assistant. Local to the portal shells; proposed for promotion to design-system/shell.
 */
export function PortalShell({ title, destinations }: { title: string; destinations: PortalDestination[] }) {
  const { t } = useTranslation();
  const nav = useNavigate();
  const phone = useMediaQuery(PHONE_QUERY);
  const signOut = async () => {
    await logout();
    nav('/auth/login', { replace: true });
  };
  const link = ({ isActive }: { isActive: boolean }) => cx(
    'rounded-lg px-2.5 py-1.5 text-sm font-medium outline-none transition-colors focus-visible:ring-2 focus-visible:ring-primary/60',
    isActive ? 'bg-primary-soft text-primary-dark dark:text-ink' : 'text-ink-muted hover:bg-surface-2 hover:text-ink',
  );
  return (
    <div className="flex min-h-screen flex-col bg-canvas text-ink">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-2 focus:top-2 focus:z-[70] focus:rounded-lg focus:bg-surface focus:p-2 focus:shadow-lg">
        {t('shell.skip')}
      </a>
      <TopbarFrame className="gap-3">
        <span className="flex min-w-0 items-center gap-2">
          <LogoMark className="h-6 w-6 shrink-0" />
          <span className="truncate font-display text-sm font-semibold tracking-tight">{title}</span>
        </span>
        {!phone && (
          <nav aria-label={t('shell.menu')} className="flex min-w-0 items-center gap-1 overflow-x-auto">
            {destinations.map((d) => <NavLink key={d.key} to={d.to} end={d.end} className={link}>{d.label}</NavLink>)}
          </nav>
        )}
        <div className={cx(topbarToolsCls, 'ml-auto')}>
          <HelpLink />
          <ThemeMenu iconOnly className="hidden sm:inline-flex" />
          <TopbarButton icon={LogOut} label={t('auth.logout')} onClick={() => void signOut()} />
        </div>
      </TopbarFrame>
      <main id="main" tabIndex={-1} className={cx('mx-auto w-full max-w-5xl flex-1 p-4 outline-none md:p-6', phone && 'pb-24')}>
        <Outlet />
      </main>
      {phone && <MobileTabBar label={t('shell.menu')} tabs={destinations} />}
    </div>
  );
}
