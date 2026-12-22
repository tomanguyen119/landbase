import { navigation, visibleNavigation, type NavGroup, type NavItem } from './navigation';

/** A breadcrumb step (see design-system/shell/Breadcrumb). */
export type Crumb = { label: string; to?: string };

const trim = (pathname: string) => pathname.replace(/\/+$/, '') || '/';

/** Detail pages whose URL is not under their menu entry: the menu entry they belong to. */
export const PARENTS: ReadonlyArray<readonly [string, string]> = [
  ['/app/price-list-versions', '/app/price-lists'],
  ['/app/agency-contracts', '/app/agency'],
  ['/app/handover-items', '/app/handover-plans'],
  ['/app/pur/orders', '/app/pur/requests'],
];
/** Detail pages with their own title (instead of the generic "Chi tiết"). */
const DETAIL_LABELS: ReadonlyArray<readonly [string, string]> = [
  ['/app/admin/ai/eval', 'aiEval.title'],
  ['/app/admin/security', 'admin.security.title'],
];
/** Shell pages outside the menu. */
const STANDALONE: ReadonlyArray<readonly [string, string]> = [
  ['/app/security', 'auth.security'],
  ['/app/qr-scan', 'auth.qrScan.title'],
  ['/app/help', 'help.title'],
  ['/app/notifications', 'notify.title'],
];

const under = (path: string, to: string) => path === to || (to !== '/app' && path.startsWith(`${to}/`));

/** The menu entry of a path: the longest menu `to` equal to or above it ("/app" only matches itself). */
export function findNavItem(pathname: string, groups: NavGroup[] = navigation): { group: NavGroup; item: NavItem } | null {
  const path = trim(pathname);
  let best: { group: NavGroup; item: NavItem } | null = null;
  for (const group of groups)
    for (const item of group.items)
      if (under(path, item.to) && (!best || item.to.length > best.item.to.length)) best = { group, item };
  return best;
}

/**
 * Breadcrumb derived from the route and the menu (ADR-109): group › menu entry › detail. The group has no link (it is not a page); the
 * last step is the current page. Paths outside the menu give a single step (security, help) or nothing.
 */
export function breadcrumbFor(pathname: string, translate: (key: string) => string, groups: NavGroup[] = navigation): Crumb[] {
  const path = trim(pathname);
  let hit = findNavItem(path, groups);
  let detail = hit !== null && hit.item.to !== path;
  if (!hit) {
    const parent = PARENTS.find(([prefix]) => path === prefix || path.startsWith(`${prefix}/`));
    if (parent) {
      hit = findNavItem(parent[1], groups);
      detail = true;
    }
  }
  if (!hit) {
    const page = STANDALONE.find(([prefix]) => under(path, prefix));
    return page ? [{ label: translate(page[1]) }] : [];
  }
  const groupLabel = translate(hit.group.label), itemLabel = translate(hit.item.label);
  // A menu entry named like its group (the administration home "Quản trị hệ thống") would read "X › X": keep only the entry, which links.
  const crumbs: Crumb[] = groupLabel === itemLabel ? [{ label: itemLabel, to: hit.item.to }]
    : [{ label: groupLabel }, { label: itemLabel, to: hit.item.to }];
  if (detail) {
    const own = DETAIL_LABELS.find(([prefix]) => under(path, prefix));
    crumbs.push({ label: translate(own ? own[1] : 'shell2.detail') });
  }
  delete crumbs[crumbs.length - 1]!.to;
  return crumbs;
}

/** Content width of a route: the map is full-bleed, reading pages are narrow, everything else (tables, forms) is wide. */
export type ContentWidth = 'bleed' | 'narrow' | 'wide';
export function contentWidth(pathname: string): ContentWidth {
  const path = trim(pathname);
  if (under(path, '/app/map')) return 'bleed';
  if (under(path, '/app/security') || under(path, '/app/help') || under(path, '/app/qr-scan')) return 'narrow';
  return 'wide';
}

/** Collapsed icon rail preference (localStorage). Without a stored choice: rail on tablets, expanded on desktops. */
export const RAIL_KEY = 'landcore-sidebar-rail';
/** The stored choice, or null when the user never chose (the caller falls back to the screen size). */
export function storedRail(): boolean | null {
  try {
    const v = localStorage.getItem(RAIL_KEY);
    return v === null ? null : v === '1';
  } catch {
    return null;
  }
}
export function writeRail(rail: boolean) {
  try { localStorage.setItem(RAIL_KEY, rail ? '1' : '0'); } catch { /* private mode: keep it for this visit only */ }
}

/** The phone tab bar (< 640 px): overview, map (when the user has it), approvals, notifications, menu – only what the user can open. */
export type MobileTabKey = 'home' | 'map' | 'approvals' | 'notifications' | 'menu';
export function mobileTabKeys(permissions: readonly string[]): MobileTabKey[] {
  const allowed = new Set(visibleNavigation(permissions).flatMap((g) => g.items.map((i) => i.to)));
  const keys: MobileTabKey[] = [];
  if (allowed.has('/app')) keys.push('home');
  if (allowed.has('/app/map')) keys.push('map');
  if (allowed.has('/app/approvals')) keys.push('approvals');
  keys.push('notifications', 'menu');
  return keys;
}

/** Quick actions of the command palette: only actions that already exist (routes / panels of the shell), filtered by permission. */
export type QuickActionKey = 'assistant' | 'help' | 'security' | 'changePassword' | 'theme' | 'rail' | 'logout';
export function quickActionKeys(permissions: readonly string[], opts: { canRail: boolean }): QuickActionKey[] {
  const keys: QuickActionKey[] = [];
  if (permissions.includes('ai.assistant.use')) keys.push('assistant');
  keys.push('help', 'security', 'changePassword', 'theme');
  if (opts.canRail) keys.push('rail');
  keys.push('logout');
  return keys;
}
