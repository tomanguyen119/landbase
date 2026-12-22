import { useTranslation } from 'react-i18next';
import { NavLink, Outlet, useNavigate } from 'react-router';
import { cx } from '../../design-system';
import { LcLogout, type IconComponent } from '../../design-system/icons';
import { LogoMark } from '../../design-system/Logo';
import { ThemeMenu } from '../../design-system/ThemeMenu';
import { MobileTabBar } from '../../design-system/shell/MobileTabBar';
import { LanguageSwitcher } from '../../platform/i18n/LanguageSwitcher';
import { TopbarButton, TopbarFrame, topbarToolsNavyCls } from '../../design-system/shell/Topbar';
import { PHONE_QUERY, useMediaQuery } from '../../design-system/shell/useMediaQuery';
import { logout } from '../../platform/auth/session';
import { HelpLink } from '../../platform/help/HelpLink';

/** A destination of an external portal: the same links the portal always had (routes and permissions unchanged). */
/** `short`: phone tab caption (ui-polish 2026-12: equal tabs, short labels, never clipped); the full label stays the accessible name. */
export type PortalDestination = { key: string; to: string; label: string; short?: string; icon: IconComponent; end?: boolean };

/**
 * Shared layout of the customer (ADR-043), agency (ADR-044) and vendor (ADR-046) portals – wave 2, mobile: the LandCore navy top bar (the
 * ConBase-style frame shared with the internal shell, 2026-12: active link white/15 with a gold underline),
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
    'rounded-lg px-2.5 py-1.5 text-sm font-medium outline-none transition-colors focus-visible:ring-2 focus-visible:ring-on-navy/80',
    isActive ? 'bg-white/15 text-on-navy shadow-[inset_0_-2px_0_0_rgb(var(--gold))]' : 'text-on-navy/75 hover:bg-white/10 hover:text-on-navy',
  );
  return (
    <div className="flex min-h-screen flex-col bg-canvas text-ink">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-2 focus:top-2 focus:z-[70] focus:rounded-lg focus:bg-surface focus:p-2 focus:shadow-lg">
        {t('shell.skip')}
      </a>
      <TopbarFrame tone="navy" className="gap-3">
        <span className="flex min-w-0 items-center gap-2">
          <LogoMark className="h-7 w-7 shrink-0" />
          <span className="truncate font-display text-sm font-semibold tracking-tight text-on-navy">{title}</span>
        </span>
        {!phone && (
          <nav aria-label={t('shell.menu')} className="flex min-w-0 items-center gap-1 overflow-x-auto">
            {destinations.map((d) => <NavLink key={d.key} to={d.to} end={d.end} className={link}>{d.label}</NavLink>)}
          </nav>
        )}
        <div className={cx(topbarToolsNavyCls, 'ml-auto')}>
          <HelpLink />
          <ThemeMenu iconOnly className="hidden sm:inline-flex" />
          <LanguageSwitcher tone="navy" />
          <TopbarButton icon={LcLogout} label={t('auth.logout')} onClick={() => void signOut()} />
        </div>
      </TopbarFrame>
      <main id="main" tabIndex={-1} className={cx('mx-auto w-full max-w-5xl flex-1 p-4 outline-none md:p-6', phone && 'pb-24')}>
        <Outlet />
      </main>
      {phone && <MobileTabBar label={t('shell.menu')} tabs={destinations} />}
    </div>
  );
}
