import { LogOut, Menu, Moon, ShieldCheck, Sun } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet, useNavigate } from 'react-router';
import { cx } from '../../design-system';
import { useAuthStore } from '../../platform/auth/authStore';
import { logout } from '../../platform/auth/session';
import { NotificationBell } from '../../domain-ui/NotificationBell';
import { StepUpDialog } from '../../platform/auth/StepUpDialog';
import { LegalEntitySwitcher } from '../../platform/legal-entity/LegalEntitySwitcher';
import { useTheme } from '../../platform/theme';
import { AssistantPanel } from '../../modules/assistant/AssistantPanel';
import { visibleNavigation } from './navigation';

/** Internal shell (08 §4.1): header with legal-entity switcher, permission-filtered sidebar, main outlet. */
export function InternalShell() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const me = useAuthStore((s) => s.me);
  const { mode, toggle } = useTheme();
  const [open, setOpen] = useState(false);
  const groups = visibleNavigation(me?.permissions ?? []);

  return (
    <div className="flex min-h-screen flex-col">
      <a href="#main" className="sr-only focus:not-sr-only focus:absolute focus:left-2 focus:top-2 focus:z-50 focus:rounded focus:bg-surface focus:p-2">
        {t('shell.skip')}
      </a>
      <header className="flex h-12 items-center gap-3 bg-navy px-3 text-white">
        <button className="rounded p-1 hover:bg-white/10 md:hidden" aria-label={t('shell.menu')} aria-expanded={open} onClick={() => setOpen(!open)}>
          <Menu className="h-5 w-5" aria-hidden />
        </button>
        <span className="font-semibold tracking-wide">{t('app.name')}</span>
        <div className="mx-2 h-5 w-px bg-white/20" aria-hidden />
        <LegalEntitySwitcher />
        <div className="ml-auto flex items-center gap-1">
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
          {groups.map((g) => (
            <div key={g.label} className="mb-4">
              <div className="mb-1 px-2 text-xs font-semibold uppercase tracking-wide text-ink-subtle">{t(g.label)}</div>
              <ul>
                {g.items.map((i) => (
                  <li key={i.to}>
                    <NavLink
                      to={i.to}
                      end={i.to === '/app'}
                      onClick={() => setOpen(false)}
                      className={({ isActive }) =>
                        cx('flex items-center gap-2 rounded-md px-2 py-1.5 text-sm', isActive ? 'bg-primary-soft font-medium text-primary-dark' : 'text-ink hover:bg-surface-2')
                      }
                    >
                      <i.icon className="h-4 w-4" aria-hidden />
                      {t(i.label)}
                    </NavLink>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </nav>
        <main id="main" className="min-w-0 flex-1 p-4 md:p-6">
          <Outlet />
        </main>
      </div>
      <StepUpDialog />
    </div>
  );
}
