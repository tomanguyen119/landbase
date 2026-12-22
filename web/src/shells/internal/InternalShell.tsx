import { ThemeMenu } from '../../design-system/ThemeMenu';
import { ScanQrCode, X } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useDisabledModules } from '../../platform/businessModel/api';
import { filterNavigationByModules } from '../../platform/businessModel/navModules';
import { Link, Outlet, useLocation, useNavigate } from 'react-router';
import { cx } from '../../design-system';
import {
  LcApproval, LcAssistant, LcBell, LcHelp, LcKey, LcLogout, LcMap, LcMenu, LcMoon, LcOverview, LcRailCollapse, LcRailExpand, LcSecurity, LcSun, LcUser,
} from '../../design-system/icons';
import { Logo, LogoMark } from '../../design-system/Logo';
import { Breadcrumb } from '../../design-system/shell/Breadcrumb';
import { CommandPalette, type PaletteEntry, type PaletteSection } from '../../design-system/shell/CommandPalette';
import { MobileTabBar, type MobileTab } from '../../design-system/shell/MobileTabBar';
import { SidebarFrame, SidebarNav, SidebarRail, SidebarSearch, type SidebarGroup } from '../../design-system/shell/Sidebar';
import { setLanguage } from '../../platform/i18n';
import { LanguageSwitcher } from '../../platform/i18n/LanguageSwitcher';
import { TopbarFrame, TopbarSearchButton, UserMenu, topbarToolsCls } from '../../design-system/shell/Topbar';
import { PHONE_QUERY, TABLET_QUERY, useMediaQuery } from '../../design-system/shell/useMediaQuery';
import { NotificationBell } from '../../domain-ui/NotificationBell';
import { AssistantPanel } from '../../modules/assistant/AssistantPanel';
import { ProcessGuideButton } from '../../modules/processes/components/ProcessGuideButton';
import { useAiContextStore } from '../../platform/ai-context/aiContextStore';
import { useAuthStore } from '../../platform/auth/authStore';
import { logout } from '../../platform/auth/session';
import { StepUpDialog } from '../../platform/auth/StepUpDialog';
import { HelpLink } from '../../platform/help/HelpLink';
import { guideFor, helpBase } from '../../platform/help/guides';
import { LegalEntitySwitcher } from '../../platform/legal-entity/LegalEntitySwitcher';
import { useTheme } from '../../platform/theme';
import { fold, searchNavigation, visibleNavigation, type NavGroup } from './navigation';
import {
  breadcrumbFor, contentWidth, mobileTabKeys, quickActionKeys, storedRail, writeRail, type MobileTabKey, type QuickActionKey,
} from './shellModel';

const MENU_KEY = 'landcore-menu-open';
const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform ?? '');
const SHORTCUT = isMac ? '⌘K' : 'Ctrl K';

/**
 * Restyles the existing workspace (legal-entity) switcher – written for a navy bar – for the light top bar (rail mode), without
 * editing it: descendant rules win over its own classes.
 */
const workspaceCls = cx(
  'min-w-0 [&_label]:w-full [&_select]:w-full [&_select]:max-w-none [&_select]:rounded-lg [&_select]:border-line [&_select]:bg-surface-2',
  '[&_select]:py-1.5 [&_select]:text-ink [&_span]:text-ink-muted',
);
/** The same switcher on the navy sidebar / drawer: a white/5 field like the menu search. */
const workspaceNavyCls = cx(
  'min-w-0 [&_label]:w-full [&_select]:h-10 [&_select]:w-full [&_select]:max-w-none [&_select]:rounded-lg [&_select]:border-white/10 [&_select]:bg-white/5',
  '[&_select]:text-on-navy [&_select:hover]:border-white/30 [&_select]:focus-visible:ring-on-navy/60',
);

/**
 * Internal application shell (08 §4.1, ADR-109 architecture; ConBase-style frame since 2026-12): full-height brand-navy sidebar (logo, workspace
 * switcher, menu search, grouped collapsible menu – active item solid primary as ConBase – collapsible to a 72 px icon rail), solid white top
 * bar (command palette Ctrl/⌘ K, help, AI assistant, notifications, theme, profile menu), automatic breadcrumb, content width by page type;
 * phones get a bottom tab bar and a navy menu drawer from the left.
 */
export function InternalShell() {
  const { t, i18n } = useTranslation();
  const nav = useNavigate();
  const { pathname } = useLocation();
  const me = useAuthStore((s) => s.me);
  const permissions = me?.permissions ?? [];
  const { mode, toggle } = useTheme();
  const setAssistantOpen = useAiContextStore((s) => s.setOpen);
  const phone = useMediaQuery(PHONE_QUERY);
  const tablet = useMediaQuery(TABLET_QUERY);
  // Business configuration (ADR-112): modules the tenant turned off are hidden from the menu (UI only; the API still serves their data).
  const disabledModules = useDisabledModules().data?.disabledModules;
  const groups = useMemo(() => filterNavigationByModules(visibleNavigation(permissions), disabledModules ?? []), [permissions, disabledModules]);

  // Sidebar: icon rail (stored choice, else rail on tablets) and open groups (stored; the group of the current page is always open).
  const [railChoice, setRailChoice] = useState<boolean | null>(() => storedRail());
  const rail = !phone && (railChoice ?? tablet);
  const toggleRail = useCallback(() => {
    setRailChoice(() => { const next = !rail; writeRail(next); return next; });
  }, [rail]);
  const [openGroups, setOpenGroups] = useState<Set<string>>(() => {
    try { return new Set(JSON.parse(localStorage.getItem(MENU_KEY) ?? '["nav.overview"]') as string[]); } catch { return new Set(['nav.overview']); }
  });
  const toggleGroup = (label: string) => setOpenGroups((prev) => {
    const next = new Set(prev);
    if (next.has(label)) next.delete(label); else next.add(label);
    try { localStorage.setItem(MENU_KEY, JSON.stringify([...next])); } catch { /* ignore */ }
    return next;
  });
  const [query, setQuery] = useState('');
  const isCurrent = (to: string) => (to === '/app' ? pathname === '/app' : pathname === to || pathname.startsWith(`${to}/`));
  const toSidebar = (gs: NavGroup[]): SidebarGroup[] =>
    gs.map((g) => ({ id: g.label, label: t(g.label), icon: g.icon, items: g.items.map((i) => ({ to: i.to, label: t(i.label), icon: i.icon })) }));
  const shown = toSidebar(searchNavigation(groups, query, (k) => t(k)));

  // Phone menu sheet and command palette.
  const [sheet, setSheet] = useState(false);
  const closeSheet = useCallback(() => setSheet(false), []);
  const [palette, setPalette] = useState(false);
  const [paletteQuery, setPaletteQuery] = useState('');
  const openPalette = useCallback(() => { setPaletteQuery(''); setPalette(true); }, []);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setPalette((open) => { if (!open) setPaletteQuery(''); return !open; });
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  // Route change: close the overlays and move focus to the content (screen readers announce the new page).
  const main = useRef<HTMLElement>(null);
  const first = useRef(true);
  useEffect(() => {
    setSheet(false);
    setQuery('');
    if (first.current) { first.current = false; return; }
    main.current?.focus({ preventScroll: true });
  }, [pathname]);

  const signOut = useCallback(async () => {
    await logout();
    nav('/auth/login', { replace: true });
  }, [nav]);

  // Command palette: menu destinations (same accent-insensitive search as the menu) + existing quick actions the user may use.
  const actionDefs: Record<QuickActionKey, Omit<PaletteEntry, 'id'>> = {
    assistant: { label: t('shell2.action.assistant'), icon: LcAssistant, run: () => setAssistantOpen(true) },
    help: { label: t('shell2.action.help'), icon: LcHelp, run: () => nav(`${helpBase(pathname)}/${guideFor(pathname)}`) },
    security: { label: t('auth.security'), icon: LcSecurity, run: () => nav('/app/security') },
    changePassword: { label: t('auth.changePassword'), icon: LcKey, run: () => nav('/auth/change-password') },
    theme: { label: t(mode === 'dark' ? 'shell2.action.light' : 'shell2.action.dark'), icon: mode === 'dark' ? LcSun : LcMoon, run: toggle },
    rail: { label: t(rail ? 'shell2.railExpand' : 'shell2.railCollapse'), icon: rail ? LcRailExpand : LcRailCollapse, run: toggleRail },
    logout: { label: t('auth.logout'), icon: LcLogout, run: () => void signOut() },
  };
  const q = fold(paletteQuery.trim());
  const sections: PaletteSection[] = [
    {
      id: 'actions',
      label: t('shell2.quickActions'),
      entries: quickActionKeys(permissions, { canRail: !phone }).map((k) => ({ id: k, ...actionDefs[k] })).filter((e) => !q || fold(e.label).includes(q)),
    },
    {
      id: 'destinations',
      label: t('shell2.destinations'),
      entries: searchNavigation(groups, paletteQuery, (k) => t(k)).flatMap((g) =>
        g.items.map((i) => ({ id: i.to, label: t(i.label), hint: t(g.label), icon: i.icon, run: () => nav(i.to) }))),
    },
  ];
  // While typing, destinations come first (the usual intent); without a query the quick actions lead.
  if (q) sections.reverse();

  // Phone tab bar: only destinations the user can open.
  const tabDefs: Record<MobileTabKey, MobileTab> = {
    home: { key: 'home', label: t('shell2.tab.home'), icon: LcOverview, to: '/app', end: true },
    map: { key: 'map', label: t('shell2.tab.map'), icon: LcMap, to: '/app/map' },
    approvals: { key: 'approvals', label: t('shell2.tab.approvals'), icon: LcApproval, to: '/app/approvals' },
    notifications: {
      key: 'notifications', label: t('notify.title'), icon: LcBell,
      slot: (
        // The bell keeps its own logic; its panel opens above the tab bar, full width. Negative margin cancels the button padding so the label
        // lines up with the other tabs (QA).
        <span className="flex [&>.relative]:static [&_[role=dialog]]:bottom-full [&_[role=dialog]]:left-2 [&_[role=dialog]]:right-2 [&_[role=dialog]]:top-auto [&_[role=dialog]]:mb-2 [&_[role=dialog]]:mt-0 [&_[role=dialog]]:w-auto [&_[role=dialog]]:rounded-xl [&_button>svg]:h-5 [&_button>svg]:w-5 [&>.relative>button]:-my-1.5">
          <NotificationBell />
        </span>
      ),
    },
    menu: { key: 'menu', label: t('shell.menu'), icon: LcMenu, onClick: () => setSheet((s) => !s), expanded: sheet },
  };

  const crumbs = breadcrumbFor(pathname, (k) => t(k));
  const width = contentWidth(pathname);

  // On navy (sidebar, drawer) the logo is the white lock-up; on the white phone top bar it is the mark alone.
  const brand = (compact: boolean, onNavy = true) => (
    <Link to="/app" aria-label={t('app.name')}
      className={cx('flex h-10 items-center rounded-lg outline-none focus-visible:ring-2', onNavy ? 'focus-visible:ring-on-navy/80' : 'focus-visible:ring-primary/60')}>
      {compact ? <LogoMark className="h-8 w-8" /> : <Logo compact tone={onNavy ? 'light' : 'dark'} />}
    </Link>
  );
  const workspace = (onNavy: boolean) => (
    <div className={onNavy ? workspaceNavyCls : workspaceCls}>
      <p className={cx('mb-1 text-[11px] font-semibold uppercase tracking-wider', onNavy ? 'text-on-navy/60' : 'font-medium normal-case tracking-normal text-ink-subtle')}>
        {t('shell2.workspace')}</p>
      <LegalEntitySwitcher />
    </div>
  );

  return (
    <div className="flex min-h-screen bg-canvas text-ink">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-2 focus:top-2 focus:z-[70] focus:rounded-lg focus:bg-surface focus:p-2 focus:shadow-lg">
        {t('shell.skip')}
      </a>

      {!phone && (
        <SidebarFrame
          tone="navy"
          rail={rail}
          label={t('shell.menu')}
          className="sticky top-0 z-30 h-screen shrink-0 motion-safe:transition-[width] motion-safe:duration-base"
          header={rail ? brand(true) : <>{brand(false)}{workspace(true)}</>}
          search={rail ? undefined : <SidebarSearch tone="navy" value={query} onChange={setQuery} placeholder={t('nav.search')} />}
          footer={
            <button type="button" onClick={toggleRail} aria-pressed={rail} aria-label={t(rail ? 'shell2.railExpand' : 'shell2.railCollapse')}
              title={t(rail ? 'shell2.railExpand' : 'shell2.railCollapse')}
              className={cx('flex h-10 items-center gap-2 rounded-lg text-sm text-on-navy/75 outline-none hover:bg-white/10 hover:text-on-navy focus-visible:ring-2 focus-visible:ring-on-navy/80',
                rail ? 'w-10 justify-center' : 'w-full justify-center px-2.5')}>
              {rail ? <LcRailExpand className="h-4 w-4" aria-hidden /> : <LcRailCollapse className="h-4 w-4" aria-hidden />}
              {!rail && t('shell2.railCollapse')}
            </button>
          }
        >
          {rail
            ? <SidebarRail tone="navy" groups={toSidebar(groups)} isCurrent={isCurrent} />
            : <SidebarNav tone="navy" groups={shown} isCurrent={isCurrent} openGroups={openGroups} onToggleGroup={toggleGroup} searching={query.trim().length > 0} empty={t('nav.noMatch')} />}
        </SidebarFrame>
      )}

      <div className="flex min-w-0 flex-1 flex-col">
        <TopbarFrame>
          {phone && brand(true, false)}
          {rail && <div className="w-44 min-w-0 shrink-0 lg:w-56 [&_p]:sr-only">{workspace(false)}</div>}
          <TopbarSearchButton label={t('shell2.search')} shortcut={SHORTCUT} onClick={openPalette}
            className={cx(phone ? 'ml-auto w-10 justify-center px-0 [&>span]:sr-only' : 'w-full max-w-md')} />
          <div className={cx(topbarToolsCls, phone ? '' : 'ml-auto')}>
            {/* ADR-121: process diagram + guide of the current screen; hidden when the catalogue has none. */}
            <ProcessGuideButton />
            <HelpLink />
            <AssistantPanel />
            {!phone && <NotificationBell />}
            {/* Light / dark / system (ADR-108); the command palette keeps the quick toggle. */}
            <LanguageSwitcher className="mx-1 hidden sm:inline-flex" />
            <ThemeMenu iconOnly className="hidden sm:inline-flex" />
            <UserMenu
              label={t('shell2.account')}
              title={t('shell2.account')}
              subtitle={me ? t('shell2.userId', { id: me.userId }) : undefined}
              icon={LcUser}
              entries={[
                { key: 'security', label: t('auth.security'), icon: LcSecurity, to: '/app/security' },
                // ADR-128: approve a computer's QR sign-in with this (signed-in) phone
                { key: 'qrScan', label: t('auth.qrScan.menu'), icon: ScanQrCode, to: '/app/qr-scan' },
                { key: 'password', label: t('auth.changePassword'), icon: LcKey, to: '/auth/change-password' },
                ...(phone ? [{ key: 'lang', label: i18n.language === 'en' ? 'Tiếng Việt' : 'English', icon: LcMap, onSelect: () => setLanguage(i18n.language === 'en' ? 'vi' : 'en') }] : []),
                { key: 'logout', label: t('auth.logout'), icon: LcLogout, onSelect: () => void signOut(), danger: true },
              ]}
            />
          </div>
        </TopbarFrame>

        <main id="main" ref={main} tabIndex={-1} className={cx('min-w-0 flex-1 outline-none', phone && width !== 'bleed' && 'pb-24')}>
          {width === 'bleed' ? <Outlet /> : (
            <div className={cx('mx-auto w-full px-4 py-4 sm:px-6 sm:py-6 lg:px-8', width === 'narrow' ? 'max-w-4xl' : 'max-w-[1600px]')}>
              {crumbs.length > 1 && <div className="mb-3"><Breadcrumb items={crumbs} label={t('shell2.breadcrumb')} /></div>}
              <Outlet />
            </div>
          )}
        </main>
      </div>

      {phone && <MobileTabBar label={t('shell2.tabBar')} tabs={mobileTabKeys(permissions).map((k) => tabDefs[k])} />}
      {phone && sheet && (
        <MenuSheet title={t('shell2.allFunctions')} closeLabel={t('app.close')} onClose={closeSheet} brand={brand(false)}>
          <div className="mb-3">{workspace(true)}</div>
          <div className="mb-3"><SidebarSearch tone="navy" value={query} onChange={setQuery} placeholder={t('nav.search')} /></div>
          <nav aria-label={t('shell.menu')}>
            <SidebarNav tone="navy" groups={shown} isCurrent={isCurrent} openGroups={openGroups} onToggleGroup={toggleGroup} searching={query.trim().length > 0}
              empty={t('nav.noMatch')} onNavigate={closeSheet} />
          </nav>
        </MenuSheet>
      )}

      <CommandPalette open={palette} onClose={() => setPalette(false)} query={paletteQuery} onQueryChange={setPaletteQuery} sections={sections}
        title={t('shell2.paletteTitle')} placeholder={t('shell2.palettePlaceholder')} empty={t('shell2.paletteEmpty')} footer={t('shell2.paletteFooter')} />
      <StepUpDialog />
    </div>
  );
}

/**
 * Phone menu: a navy drawer from the left over a scrim (ConBase-style frame); Esc, the close button or a tap on the scrim closes it; focus starts
 * on the close button.
 */
function MenuSheet({ title, closeLabel, onClose, children, brand }: { title: string; closeLabel: string; onClose: () => void; children: React.ReactNode;
  brand?: React.ReactNode }) {
  const close = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    close.current?.focus();
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [onClose]);
  return (
    <div className="fixed inset-0 z-40">
      <div aria-hidden className="absolute inset-0 bg-overlay/45 motion-safe:animate-fade-in" onClick={onClose} />
      <div role="dialog" aria-modal="true" aria-label={title}
        className="absolute inset-y-0 left-0 flex w-[86%] max-w-xs flex-col bg-navy text-on-navy shadow-overlay [color-scheme:dark] motion-safe:animate-slide-in-left">
        <div className="flex h-14 shrink-0 items-center justify-between gap-2 border-b border-white/10 px-3">
          {brand ?? <span />}
          <h2 className="sr-only">{title}</h2>
          <button ref={close} type="button" onClick={onClose} aria-label={closeLabel}
            className="flex h-11 w-11 items-center justify-center rounded-lg text-on-navy/75 outline-none hover:bg-white/10 hover:text-on-navy focus-visible:ring-2 focus-visible:ring-on-navy/80">
            <X className="h-5 w-5" aria-hidden />
          </button>
        </div>
        <div className="scrollbar-thin min-h-0 flex-1 overflow-y-auto overscroll-contain p-3 pb-[calc(1rem+env(safe-area-inset-bottom))]">{children}</div>
      </div>
    </div>
  );
}
