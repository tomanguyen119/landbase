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

  return (
    <div className="flex min-h-screen flex-col">
      <a href="#main" className="sr-only focus:not-sr-only focus:absolute focus:left-2 focus:top-2 focus:z-50 focus:rounded focus:bg-surface focus:p-2">
        {t('shell.skip')}
      </a>
      <header className="flex h-12 items-center gap-3 bg-navy px-3 text-white">
        <button className="rounded p-1 hover:bg-white/10 md:hidden" aria-label={t('shell.menu')} aria-expanded={open} onClick={() => setOpen(!open)}>
          <Menu className="h-5 w-5" aria-hidden />
        </button>
        <Link to="/app" aria-label={t('app.name')}><Logo compact /></Link>
        <div className="mx-2 hidden h-5 w-px bg-white/20 sm:block" aria-hidden />
        <LegalEntitySwitcher />
        <div className="ml-auto flex shrink-0 items-center gap-1">
          <HelpLink />
          <AssistantPanel />
          <NotificationBell />
          <button className="rounded p-1.5 hover:bg-white/10" aria-label={mode === 'dark' ? 'Light' : 'Dark'} onClick={toggle}>
            {mode === 'dark' ? <Sun className="h-4 w-4" aria-hidden /> : <Moon className="h-4 w-4" aria-hidden />}
          </button>
          <Link to="/app/security" className="rounded p-1.5 hover:bg-white/10" aria-label={t('auth.security')} title={t('auth.security')}>
            <ShieldCheck className="h-4 w-4" aria-hidden />
          </Link>
          <button
            className="flex items-center gap-1 rounded px-2 py-1 text-sm hover:bg-white/10"
            onClick={async () => {
              await logout();
              nav('/auth/login', { replace: true });
            }}
          >
            <LogOut className="h-4 w-4" aria-hidden />
            <span className="hidden sm:inline">{t('auth.logout')}</span>
          </button>
        </div>
      </header>
      <div className="flex flex-1">
        <nav aria-label={t('shell.menu')} className={cx('w-60 shrink-0 border-r border-line bg-surface p-3 md:block', open ? 'block' : 'hidden')}>
          <label className="mb-3 block">
            <span className="sr-only">{t('nav.search')}</span>
            <span className="flex items-center gap-2 rounded-md border border-line bg-surface-2 px-2 py-1.5">
              <Search className="h-4 w-4 text-ink-subtle" aria-hidden />
              <input value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t('nav.search')}
                className="w-full bg-transparent text-sm outline-none placeholder:text-ink-subtle" />
            </span>
          </label>
          {shown.length === 0 && <p className="px-2 text-sm text-ink-muted">{t('nav.noMatch')}</p>}
          {shown.map((g) => {
            const expanded = searching || openGroups.has(g.label) || g.items.some((i) => isCurrent(i.to));
            return (
              <div key={g.label} className="mb-1">
                <button type="button" aria-expanded={expanded} onClick={() => toggleGroup(g.label)}
                  className="flex w-full items-center justify-between rounded-md px-2 py-1.5 text-left text-xs font-semibold uppercase tracking-wide text-ink-subtle hover:bg-surface-2">
                  {t(g.label)}
                  <ChevronDown className={cx('h-4 w-4 transition-transform', expanded ? 'rotate-180' : '')} aria-hidden />
                </button>
                {expanded && (
                  <ul className="mb-2">
                    {g.items.map((i) => (
                      <li key={i.to}>
                        <NavLink
                          to={i.to}
                          end={i.to === '/app'}
                          onClick={() => { setOpen(false); setQuery(''); }}
                          className={({ isActive }) =>
                            cx('flex items-center gap-2 rounded-md px-2 py-1.5 text-sm', isActive ? 'bg-primary-soft shadow-[inset_3px_0_0_0_rgb(var(--gold))] font-medium text-primary-dark' : 'text-ink hover:bg-surface-2')
                          }
                        >
                          <i.icon className="h-4 w-4" aria-hidden />
                          {t(i.label)}
                        </NavLink>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            );
          })}
        </nav>
        <main id="main" className="min-w-0 flex-1 p-4 md:p-6">
          <Outlet />
        </main>
      </div>
      <StepUpDialog />
    </div>
  );
}
