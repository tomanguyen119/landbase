import { ChevronDown, Search, type LucideIcon } from 'lucide-react';
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { NavLink } from 'react-router';
import { cx } from '../index';

/** A menu destination, already translated. */
export type SidebarItem = { to: string; label: string; icon: LucideIcon };
/** A menu group, already translated and filtered (permissions, search). id is stable (the i18n key of the group). */
export type SidebarGroup = { id: string; label: string; icon?: LucideIcon; items: SidebarItem[] };

/** Active item: soft primary fill + a 2 px primary bar on the leading edge (token colour, no hex). */
const itemCls = (active: boolean) =>
  cx(
    'flex min-h-9 items-center gap-2.5 rounded-lg px-2.5 py-1.5 text-sm outline-none motion-safe:transition-colors',
    'focus-visible:ring-2 focus-visible:ring-primary/60',
    active ? 'bg-primary-soft font-medium text-primary-dark shadow-[inset_2px_0_0_0_rgb(var(--primary))] dark:text-ink' : 'text-ink hover:bg-surface-2',
  );

/** The menu search box (accent-insensitive search is done by the caller). */
export function SidebarSearch({ value, onChange, placeholder, shortcut }: { value: string; onChange: (v: string) => void; placeholder: string; shortcut?: string }) {
  return (
    <label className="block">
      <span className="sr-only">{placeholder}</span>
      <span className="flex items-center gap-2 rounded-lg border border-line bg-surface-2 px-2.5 py-1.5 focus-within:border-primary focus-within:ring-2 focus-within:ring-primary/20">
        <Search className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
        <input
          type="search"
          value={value}
          onChange={(e) => onChange(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Escape' && value) { e.stopPropagation(); onChange(''); } }}
          placeholder={placeholder}
          className="w-full min-w-0 bg-transparent text-sm text-ink outline-none placeholder:text-ink-subtle"
        />
        {shortcut && <kbd className="hidden shrink-0 rounded border border-line px-1 text-[10px] font-medium text-ink-subtle lg:inline">{shortcut}</kbd>}
      </span>
    </label>
  );
}

/** Expanded menu: collapsible groups; the group of the current page and every group while searching are open. */
export function SidebarNav({ groups, isCurrent, openGroups, onToggleGroup, searching, onNavigate, empty }: {
  groups: SidebarGroup[];
  isCurrent: (to: string) => boolean;
  openGroups: ReadonlySet<string>;
  onToggleGroup: (id: string) => void;
  searching: boolean;
  onNavigate?: () => void;
  empty: string;
}) {
  const base = useId();
  if (groups.length === 0) return <p className="px-2.5 py-2 text-sm text-ink-muted">{empty}</p>;
  return (
    <div className="flex flex-col gap-0.5">
      {groups.map((g, gi) => {
        const expanded = searching || openGroups.has(g.id) || g.items.some((i) => isCurrent(i.to));
        const listId = `${base}-g${gi}`;
        return (
          <div key={g.id}>
            <button
              type="button"
              aria-expanded={expanded}
              aria-controls={listId}
              onClick={() => onToggleGroup(g.id)}
              className="flex w-full items-center justify-between rounded-lg px-2.5 py-1.5 text-left text-xs font-semibold text-ink-subtle outline-none hover:bg-surface-2 hover:text-ink focus-visible:ring-2 focus-visible:ring-primary/60"
            >
              {g.label}
              <ChevronDown className={cx('h-3.5 w-3.5 motion-safe:transition-transform', expanded ? '' : '-rotate-90')} aria-hidden />
            </button>
            {expanded && (
              <ul id={listId} className="mb-2 mt-0.5 flex flex-col gap-0.5">
                {g.items.map((i) => (
                  <li key={i.to}>
                    <NavLink to={i.to} end={i.to === '/app'} onClick={onNavigate} className={({ isActive }) => itemCls(isActive)}>
                      <i.icon className="h-4 w-4 shrink-0 opacity-80" aria-hidden />
                      <span className="min-w-0 truncate">{i.label}</span>
                    </NavLink>
                  </li>
                ))}
              </ul>
            )}
          </div>
        );
      })}
    </div>
  );
}

/**
 * Collapsed icon rail: one button per group with a tooltip; the button opens a flyout with the group's destinations (keyboard: Enter / Space
 * opens and focuses the first link, Esc closes and returns focus). The flyout is position: fixed so the scrolling rail does not clip it.
 */
export function SidebarRail({ groups, isCurrent, onNavigate }: { groups: SidebarGroup[]; isCurrent: (to: string) => boolean; onNavigate?: () => void }) {
  const [open, setOpen] = useState<{ id: string; top: number; left: number } | null>(null);
  const flyout = useRef<HTMLDivElement>(null);
  const buttons = useRef(new Map<string, HTMLButtonElement>());
  const base = useId();

  const close = (focusBack = false) => {
    if (focusBack && open) buttons.current.get(open.id)?.focus();
    setOpen(null);
  };

  useEffect(() => {
    if (!open) return;
    flyout.current?.querySelector<HTMLElement>('a')?.focus();
    const onDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (flyout.current?.contains(target) || buttons.current.get(open.id)?.contains(target)) return;
      setOpen(null);
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.stopPropagation(); buttons.current.get(open.id)?.focus(); setOpen(null); }
    };
    document.addEventListener('mousedown', onDown);
    document.addEventListener('keydown', onKey);
    return () => { document.removeEventListener('mousedown', onDown); document.removeEventListener('keydown', onKey); };
  }, [open]);

  return (
    <ul className="flex flex-col items-center gap-1">
      {groups.map((g, gi) => {
        const Icon = g.icon ?? g.items[0]?.icon ?? ChevronDown;
        const active = g.items.some((i) => isCurrent(i.to));
        const isOpen = open?.id === g.id;
        const flyId = `${base}-f${gi}`;
        return (
          <li key={g.id} className="group/rail relative">
            <button
              ref={(el) => { if (el) buttons.current.set(g.id, el); else buttons.current.delete(g.id); }}
              type="button"
              aria-label={g.label}
              aria-expanded={isOpen}
              aria-controls={isOpen ? flyId : undefined}
              data-active={active || undefined}
              onClick={(e) => {
                if (isOpen) return close();
                const r = e.currentTarget.getBoundingClientRect();
                setOpen({ id: g.id, top: r.top, left: r.right + 8 });
              }}
              className={cx(
                'flex h-10 w-10 items-center justify-center rounded-xl outline-none motion-safe:transition-colors focus-visible:ring-2 focus-visible:ring-primary/60',
                active ? 'bg-primary-soft text-primary-dark dark:text-ink' : 'text-ink-muted hover:bg-surface-2 hover:text-ink',
              )}
            >
              <Icon className="h-5 w-5" aria-hidden />
            </button>
            {!isOpen && (
              <span role="tooltip" className="pointer-events-none absolute left-full top-1/2 z-50 ml-2 hidden -translate-y-1/2 whitespace-nowrap rounded-md bg-ink px-2 py-1 text-xs font-medium text-surface shadow-lg group-hover/rail:block group-focus-within/rail:block">
                {g.label}
              </span>
            )}
            {isOpen && open && (
              <div
                ref={flyout}
                id={flyId}
                role="group"
                aria-label={g.label}
                style={{ top: open.top, left: open.left, maxHeight: `calc(100vh - ${Math.round(open.top)}px - 8px)` }}
                className="fixed z-50 w-64 overflow-y-auto rounded-xl border border-line bg-surface p-1.5 shadow-xl"
              >
                <p className="px-2.5 pb-1 pt-1.5 text-xs font-semibold text-ink-subtle">{g.label}</p>
                <ul className="flex flex-col gap-0.5">
                  {g.items.map((i) => (
                    <li key={i.to}>
                      <NavLink to={i.to} end={i.to === '/app'} onClick={() => { close(); onNavigate?.(); }} className={({ isActive }) => itemCls(isActive)}>
                        <i.icon className="h-4 w-4 shrink-0 opacity-80" aria-hidden />
                        <span className="min-w-0 truncate">{i.label}</span>
                      </NavLink>
                    </li>
                  ))}
                </ul>
              </div>
            )}
          </li>
        );
      })}
    </ul>
  );
}

/** Frame of the sidebar: header (logo, workspace), optional search, scrolling body, footer (collapse toggle). */
export function SidebarFrame({ rail, header, search, footer, children, label, className }: {
  rail: boolean; header: ReactNode; search?: ReactNode; footer?: ReactNode; children: ReactNode; label: string; className?: string;
}) {
  return (
    <nav aria-label={label} className={cx('flex min-h-0 flex-col border-r border-line bg-surface', rail ? 'w-16' : 'w-64', className)}>
      <div className={cx('flex shrink-0 flex-col gap-3 pb-3 pt-3', rail ? 'items-center px-2' : 'px-3')}>{header}</div>
      {search && <div className="shrink-0 px-3 pb-2">{search}</div>}
      <div className={cx('min-h-0 flex-1 overflow-y-auto overscroll-contain pb-3', rail ? 'px-2' : 'px-2')}>{children}</div>
      {footer && <div className={cx('shrink-0 border-t border-line p-2', rail ? 'flex justify-center' : '')}>{footer}</div>}
    </nav>
  );
}
