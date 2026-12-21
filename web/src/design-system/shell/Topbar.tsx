import { Search } from 'lucide-react';
import type { IconComponent } from '../icons/createLcIcon';
import { forwardRef, useEffect, useId, useRef, useState, type ButtonHTMLAttributes, type ReactNode } from 'react';
import { Link } from 'react-router';
import { cx } from '../index';

/**
 * Top bar, sticky, 56 px (ConBase-style frame, 2026-12): "surface" – the solid white header of the internal app beside the navy sidebar
 * (dark mode: the surface token); "navy" – the brand bar of the external portals (white text, gold accents). Children are laid out in a row.
 */
export function TopbarFrame({ children, className, tone = 'surface' }: { children: ReactNode; className?: string; tone?: 'surface' | 'navy' }) {
  return (
    <header data-tone={tone} className={cx(
      'sticky top-0 z-30 flex h-14 shrink-0 items-center gap-2 border-b px-3 sm:gap-3 sm:px-4',
      tone === 'navy' ? 'border-white/10 bg-navy text-on-navy [color-scheme:dark]' : 'border-line bg-surface text-ink',
      className,
    )}>
      {children}
    </header>
  );
}

/**
 * Restyles the existing header widgets (help, assistant, notifications – written for the former navy bar with hover:bg-white/10) for the
 * light bar without editing them: a descendant hover rule wins over their own hover class.
 */
export const topbarToolsCls = 'flex shrink-0 items-center gap-0.5 text-ink-muted [&_a:hover]:bg-surface-2 [&_a:hover]:text-ink [&_button:hover]:bg-surface-2 [&_button:hover]:text-ink [&_a]:rounded-lg [&_button]:rounded-lg';
/** The same widgets on the navy portal bar: they were written for navy, so only the resting colour and the theme menu need help. */
export const topbarToolsNavyCls = 'flex shrink-0 items-center gap-0.5 text-on-navy/80 [&_a]:text-on-navy/80 [&_svg]:text-current [&_a:hover]:bg-white/10 [&_a:hover]:text-on-navy [&_button:hover]:bg-white/10 [&_button:hover]:text-on-navy [&_button]:text-on-navy/80 [&_a]:rounded-lg [&_button]:rounded-lg';

/** Square icon button of the top bar; label is required (aria-label + tooltip). */
export const TopbarButton = forwardRef<HTMLButtonElement, ButtonHTMLAttributes<HTMLButtonElement> & { icon: IconComponent; label: string }>(
  function TopbarButton({ icon: Icon, label, className, ...rest }, ref) {
    return (
      <button ref={ref} type="button" aria-label={label} title={label} {...rest}
        className={cx('flex h-9 w-9 items-center justify-center rounded-lg text-ink-muted outline-none hover:bg-surface-2 hover:text-ink focus-visible:ring-2 focus-visible:ring-primary/60', className)}>
        <Icon className="h-4 w-4" aria-hidden />
      </button>
    );
  },
);

/** The search field look-alike that opens the command palette (shows the shortcut). */
export function TopbarSearchButton({ label, shortcut, onClick, className }: { label: string; shortcut: string; onClick: () => void; className?: string }) {
  return (
    <button type="button" onClick={onClick} aria-keyshortcuts="Control+K Meta+K"
      className={cx('flex h-10 min-w-0 items-center gap-2 rounded-lg border border-line bg-canvas px-3 text-sm text-ink-muted outline-none motion-safe:transition-colors hover:border-line-strong hover:bg-surface hover:text-ink focus-visible:ring-2 focus-visible:ring-focus/40', className)}>
      <Search className="h-4 w-4 shrink-0" aria-hidden />
      <span className="min-w-0 flex-1 truncate text-left">{label}</span>
      <kbd className="hidden shrink-0 rounded border border-line bg-surface px-1 text-[10px] font-medium md:inline">{shortcut}</kbd>
    </button>
  );
}
export type UserMenuEntry = { key: string; label: string; icon: IconComponent; to?: string; onSelect?: () => void; danger?: boolean };

/** Profile menu (menu button pattern): Enter / Space / ↓ opens and focuses the first entry, ↑ / ↓ move, Esc closes and returns focus. */
export function UserMenu({ label, title, subtitle, icon: Icon, entries }: { label: string; title: string; subtitle?: string; icon: IconComponent; entries: UserMenuEntry[] }) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  const id = useId();
  const items = () => [...(menu.current?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? [])];

  useEffect(() => {
    if (!open) return;
    items()[0]?.focus();
    const onDown = (e: MouseEvent) => {
      const t = e.target as Node;
      if (!menu.current?.contains(t) && !button.current?.contains(t)) setOpen(false);
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [open]);

  const onKeyDown = (e: React.KeyboardEvent) => {
    const list = items();
    const i = list.indexOf(document.activeElement as HTMLElement);
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); setOpen(false); button.current?.focus(); }
    else if (e.key === 'ArrowDown') { e.preventDefault(); list[(i + 1) % list.length]?.focus(); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); list[(i - 1 + list.length) % list.length]?.focus(); }
    else if (e.key === 'Tab') setOpen(false);
  };
  const itemCls = (danger?: boolean) => cx('flex w-full items-center gap-2.5 rounded-lg px-2.5 py-2 text-left text-sm outline-none hover:bg-surface-2 focus:bg-surface-2',
    danger ? 'text-danger-fg dark:text-danger' : 'text-ink');

  return (
    <div className="relative">
      <button ref={button} type="button" aria-haspopup="menu" aria-expanded={open} aria-controls={open ? id : undefined} aria-label={label} title={label}
        onClick={() => setOpen((o) => !o)}
        onKeyDown={(e) => { if (e.key === 'ArrowDown') { e.preventDefault(); setOpen(true); } }}
        className="flex h-9 w-9 items-center justify-center rounded-full bg-primary-soft text-primary-dark outline-none hover:ring-2 hover:ring-primary/20 focus-visible:ring-2 focus-visible:ring-primary/60 dark:text-ink">
        <Icon className="h-4 w-4" aria-hidden />
      </button>
      {open && (
        <div ref={menu} id={id} role="menu" aria-label={label} onKeyDown={onKeyDown}
          className="absolute right-0 z-50 mt-2 w-64 rounded-xl border border-line bg-surface p-1.5 text-ink shadow-xl">
          <div className="border-b border-line px-2.5 pb-2 pt-1.5" role="none">
            <p className="truncate text-sm font-medium">{title}</p>
            {subtitle && <p className="truncate text-xs text-ink-muted">{subtitle}</p>}
          </div>
          <div className="pt-1" role="none">
            {entries.map((en) => en.to ? (
              <Link key={en.key} role="menuitem" tabIndex={-1} to={en.to} onClick={() => setOpen(false)} className={itemCls(en.danger)}>
                <en.icon className="h-4 w-4 shrink-0" aria-hidden />{en.label}
              </Link>
            ) : (
              <button key={en.key} role="menuitem" tabIndex={-1} type="button" onClick={() => { setOpen(false); en.onSelect?.(); }} className={itemCls(en.danger)}>
                <en.icon className="h-4 w-4 shrink-0" aria-hidden />{en.label}
              </button>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}
