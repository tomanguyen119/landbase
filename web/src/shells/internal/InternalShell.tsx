import { Logo } from '../../design-system/Logo';
import { ChevronDown, LogOut, Menu, Moon, Search, ShieldCheck, Sun } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router';
import { cx } from '../../design-system';
import { useAuthStore } from '../../platform/auth/authStore';
import { logout } from '../../platform/auth/session';
import { NotificationBell } from '../../domain-ui/NotificationBell';
import { StepUpDialog } from '../../platform/auth/StepUpDialog';
import { LegalEntitySwitcher } from '../../platform/legal-entity/LegalEntitySwitcher';
import { useTheme } from '../../platform/theme';
import { AssistantPanel } from '../../modules/assistant/AssistantPanel';
import { searchNavigation, visibleNavigation } from './navigation';
import { HelpLink } from '../../platform/help/HelpLink';

const MENU_KEY = 'landcore-menu-open';

/** Internal shell (08 §4.1): header with legal-entity switcher, permission-filtered sidebar, main outlet. */
export function InternalShell() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const me = useAuthStore((s) => s.me);
  const { mode, toggle } = useTheme();
  const [open, setOpen] = useState(false);
  const groups = visibleNavigation(me?.permissions ?? []);
  const { pathname } = useLocation();
  const [query, setQuery] = useState('');
  const searching = query.trim().length > 0;
  const shown = searchNavigation(groups, query, (k) => t(k));
  const isCurrent = (to: string) => (to === '/app' ? pathname === '/app' : pathname === to || pathname.startsWith(`${to}/`));
  // Groups the user opened stay open across visits; the group of the current page is always open.
  const [openGroups, setOpenGroups] = useState<Set<string>>(() => {
    try { return new Set(JSON.parse(localStorage.getItem(MENU_KEY) ?? '["nav.overview"]') as string[]); } catch { return new Set(['nav.overview']); }
  });
  const toggleGroup = (label: string) => setOpenGroups((prev) => {
    const next = new Set(prev);
    if (next.has(label)) next.delete(label); else next.add(label);
    localStorage.setItem(MENU_KEY, JSON.stringify([...next]));
    return next;
  });

  const iconBtn = 'flex h-9 w-9 items-center justify-center rounded-lg text-white/80 transition-colors duration-150 hover:bg-white/10 hover:text-white';
  return (
    <div className="flex min-h-screen flex-col">
      <a href="#main" className="sr-only focus:not-sr-only focus:absolute focus:left-2 focus:top-2 focus:z-50 focus:rounded focus:bg-surface focus:p-2">
        {t('shell.skip')}
      </a>
      <header className="sticky top-0 z-40 flex h-14 items-center gap-2 border-b border-white/10 bg-navy px-3 text-white sm:gap-3 sm:px-4">
        <button className={cx(iconBtn, 'md:hidden')} aria-label={t('shell.menu')} aria-expanded={open} onClick={() => setOpen(!open)}>
          <Menu className="h-5 w-5" aria-hidden />
        </button>
        <Link to="/app" aria-label={t('app.name')} className="shrink-0 rounded-md"><Logo compact /></Link>
        <div className="mx-1 hidden h-5 w-px bg-white/15 sm:block" aria-hidden />
        <div className="hidden min-w-0 sm:block"><LegalEntitySwitcher /></div>
        <div className="ml-auto flex shrink-0 items-center gap-0.5 sm:gap-1">
          <HelpLink />
          <AssistantPanel />
          <NotificationBell />
          <button className={iconBtn} aria-label={mode === 'dark' ? 'Light' : 'Dark'} onClick={toggle}>
            {mode === 'dark' ? <Sun className="h-4 w-4" aria-hidden /> : <Moon className="h-4 w-4" aria-hidden />}
          </button>
          <Link to="/app/security" className={cx(iconBtn, 'hidden sm:flex')} aria-label={t('auth.security')} title={t('auth.security')}>
            <ShieldCheck className="h-4 w-4" aria-hidden />
          </Link>
          <div className="mx-1 hidden h-5 w-px bg-white/15 sm:block" aria-hidden />
          <button
            className="flex h-9 items-center gap-1.5 rounded-lg px-2 text-sm text-white/80 transition-colors duration-150 hover:bg-white/10 hover:text-white sm:px-2.5"
            aria-label={t('auth.logout')}
            onClick={async () => {
              await logout();
              nav('/auth/login', { replace: true });
            }}
          >
            <LogOut className="h-4 w-4" aria-hidden />
            <span className="hidden lg:inline">{t('auth.logout')}</span>
          </button>
        </div>
      </header>
      <div className="flex flex-1">
        {open && <div aria-hidden className="fixed inset-0 top-14 z-30 bg-navy/40 backdrop-blur-[1px] md:hidden" onClick={() => setOpen(false)} />}
        <nav aria-label={t('shell.menu')}
          className={cx('lb-scroll w-64 shrink-0 overflow-y-auto border-r border-line bg-surface px-3 pb-6 pt-4',
            'fixed bottom-0 left-0 top-14 z-40 shadow-2xl shadow-navy/20 md:sticky md:bottom-auto md:z-auto md:block md:h-[calc(100dvh-3.5rem)] md:shadow-none',
            open ? 'block' : 'hidden')}>
          <div className="mb-3 sm:hidden"><LegalEntitySwitcher /></div>
          <label className="mb-4 block">
            <span className="sr-only">{t('nav.search')}</span>
            <span className="flex h-9 items-center gap-2 rounded-lg border border-line bg-surface-2 px-2.5 transition-colors focus-within:border-primary focus-within:bg-surface focus-within:ring-[3px] focus-within:ring-teal/25">
              <Search className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
              <input value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t('nav.search')}
                className="w-full border-0 bg-transparent p-0 text-sm shadow-none outline-none placeholder:text-ink-subtle focus-visible:shadow-none" />
            </span>
          </label>
          {shown.length === 0 && <p className="px-2 text-sm text-ink-muted">{t('nav.noMatch')}</p>}
          {shown.map((g) => {
            const expanded = searching || openGroups.has(g.label) || g.items.some((i) => isCurrent(i.to));
            return (
              <div key={g.label} className="mb-1">
                <button type="button" aria-expanded={expanded} onClick={() => toggleGroup(g.label)}
                  className="group flex w-full items-center justify-between rounded-md px-2.5 py-1.5 text-left text-xs font-semibold tracking-wide text-ink-subtle transition-colors hover:text-ink">
                  {t(g.label)}
                  <ChevronDown className={cx('h-3.5 w-3.5 opacity-60 transition-transform duration-200 group-hover:opacity-100', expanded ? '' : '-rotate-90')} aria-hidden />
                </button>
                {expanded && (
                  <ul className="mb-3 mt-0.5 flex flex-col gap-px">
                    {g.items.map((i) => (
                      <li key={i.to}>
                        <NavLink
                          to={i.to}
                          end={i.to === '/app'}
                          onClick={() => { setOpen(false); setQuery(''); }}
                          className={({ isActive }) =>
                            cx('group relative flex items-center gap-2.5 rounded-lg px-2.5 py-1.5 text-sm transition-colors duration-150',
                              isActive
                                ? 'bg-primary-soft font-medium text-primary-dark before:absolute before:-left-3 before:top-1.5 before:bottom-1.5 before:w-[3px] before:rounded-r-full before:bg-gold'
                                : 'text-ink-muted hover:bg-surface-2 hover:text-ink')
                          }
                        >
                          {({ isActive }) => (
                            <>
                              <i.icon className={cx('h-4 w-4 shrink-0', isActive ? 'text-primary-dark' : 'text-ink-subtle group-hover:text-ink-muted')} aria-hidden />
                              <span className="truncate">{t(i.label)}</span>
                            </>
                          )}
                        </NavLink>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            );
          })}
        </nav>
        <main id="main" className="min-w-0 flex-1 px-4 pb-[max(2.5rem,env(safe-area-inset-bottom))] pt-5 sm:px-6 lg:px-8 lg:pt-7">
          <Outlet />
        </main>
      </div>
      <StepUpDialog />
    </div>
  );
}
