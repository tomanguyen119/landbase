import { MoreHorizontal, type LucideIcon } from 'lucide-react';
import { isValidElement, useCallback, useEffect, useId, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

export type MenuItem = {
  /** A lucide icon component, or an already rendered icon element. */
  key: string; label: ReactNode; onSelect: () => void; icon?: LucideIcon | ReactNode; danger?: boolean; disabled?: boolean;
  /** Thin rule above this item (groups destructive actions at the bottom). */
  separated?: boolean;
};

/**
 * Overflow ("kebab") menu: one quiet icon button instead of a row of outlined buttons. The list opens in a fixed layer under the button (so a
 * scrolling table card never clips it), keeps focus inside: ↑ / ↓ / Home / End move, Enter / Space choose, Escape / Tab / a click outside
 * close and return focus to the button. Renders nothing when no item is given (the row then shows no empty control).
 */
export function OverflowMenu({ items, label: labelProp, trigger, align = 'end', variant = 'quiet' }: { items: (MenuItem | false | null | undefined)[];
  label?: string; trigger?: ReactNode; align?: 'start' | 'end';
  /** quiet: bare icon (table rows, lists); button: outlined like a secondary Button (page headers, beside other buttons). */
  variant?: 'quiet' | 'button' }) {
  const { t } = useTranslation();
  const label = labelProp ?? t('app.moreActions');
  const list = items.filter((x): x is MenuItem => !!x);
  const [open, setOpen] = useState(false);
  const [pos, setPos] = useState<{ top: number; left?: number; right?: number; up: boolean }>({ top: 0, up: false });
  const btn = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  const id = useId();

  const close = useCallback((focus = true) => { setOpen(false); if (focus) btn.current?.focus(); }, []);
  const place = useCallback(() => {
    const r = btn.current?.getBoundingClientRect();
    if (!r) return;
    const up = window.innerHeight - r.bottom < 40 * Math.min(list.length, 6) + 16 && r.top > window.innerHeight / 2;
    setPos({ top: up ? r.top - 4 : r.bottom + 4, up, ...(align === 'end' ? { right: window.innerWidth - r.right } : { left: r.left }) });
  }, [align, list.length]);

  useLayoutEffect(() => { if (open) place(); }, [open, place]);
  useEffect(() => {
    if (!open) return;
    const items = () => [...(menu.current?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]:not(:disabled)') ?? [])];
    items()[0]?.focus();
    const onDown = (e: PointerEvent) => {
      if (!menu.current?.contains(e.target as Node) && !btn.current?.contains(e.target as Node)) close(false);
    };
    const onKey = (e: KeyboardEvent) => {
      const all = items();
      const i = all.indexOf(document.activeElement as HTMLButtonElement);
      if (e.key === 'Escape') { e.preventDefault(); close(); }
      else if (e.key === 'Tab') close(false);
      else if (e.key === 'ArrowDown') { e.preventDefault(); all[(i + 1) % all.length]?.focus(); }
      else if (e.key === 'ArrowUp') { e.preventDefault(); all[(i - 1 + all.length) % all.length]?.focus(); }
      else if (e.key === 'Home') { e.preventDefault(); all[0]?.focus(); }
      else if (e.key === 'End') { e.preventDefault(); all[all.length - 1]?.focus(); }
    };
    const onMove = () => place();
    document.addEventListener('pointerdown', onDown);
    document.addEventListener('keydown', onKey);
    window.addEventListener('scroll', onMove, true);
    window.addEventListener('resize', onMove);
    return () => {
      document.removeEventListener('pointerdown', onDown);
      document.removeEventListener('keydown', onKey);
      window.removeEventListener('scroll', onMove, true);
      window.removeEventListener('resize', onMove);
    };
  }, [open, close, place]);

  if (list.length === 0) return null;
  return (
    <>
      <button ref={btn} type="button" aria-label={label} title={label} aria-haspopup="menu" aria-expanded={open} aria-controls={open ? id : undefined}
        className={cx('inline-flex items-center justify-center gap-1.5 rounded-lg transition-colors duration-150',
          variant === 'button'
            ? 'h-9 min-w-9 border border-line-strong bg-surface px-2 text-ink shadow-[0_1px_1px_0_rgb(11_31_59/0.04)] hover:bg-surface-2 dark:shadow-none'
            : 'h-8 min-w-8 px-1.5 text-ink-subtle hover:bg-surface-2 hover:text-ink',
          'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus', open && 'bg-surface-2 text-ink')}
        onClick={() => setOpen((v) => !v)}>
        {trigger ?? <MoreHorizontal className="h-4 w-4" aria-hidden />}
      </button>
      {open && (
        <div ref={menu} id={id} role="menu" aria-label={label}
          className="fixed z-50 min-w-48 rounded-xl border border-line bg-surface p-1 text-sm shadow-[0_12px_32px_-8px_rgb(11_31_59/0.25)] dark:shadow-[0_12px_32px_-8px_rgb(0_0_0/0.6)]"
          style={{ top: pos.top, left: pos.left, right: pos.right, transform: pos.up ? 'translateY(-100%)' : undefined }}>
          {list.map((it) => (
            <div key={it.key}>
              {it.separated && <div role="separator" className="my-1 h-px bg-line" />}
              <button type="button" role="menuitem" disabled={it.disabled}
                className={cx('flex w-full items-center gap-2.5 whitespace-nowrap rounded-lg px-2.5 py-2 text-left outline-none transition-colors duration-100',
                  'disabled:cursor-not-allowed disabled:opacity-50',
                  it.danger ? 'text-danger-fg hover:bg-danger-soft focus-visible:bg-danger-soft' : 'text-ink hover:bg-surface-2 focus-visible:bg-surface-2')}
                onClick={() => { close(); it.onSelect(); }}>
                {isValidElement(it.icon) ? it.icon : it.icon ? (() => { const Icon = it.icon as LucideIcon;
                  return <Icon className={cx('h-4 w-4 shrink-0', it.danger ? 'text-danger-fg' : 'text-ink-subtle')} aria-hidden />; })() : null}
                {it.label}
              </button>
            </div>
          ))}
        </div>
      )}
    </>
  );
}
