import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { cx } from './utils';

export type MobileCard = { key: string | number; title: ReactNode; subtitle?: ReactNode; trailing?: ReactNode; leading?: ReactNode;
  detail?: ReactNode; to?: string; onClick?: () => void; selected?: boolean };

/**
 * Phone layout for a list table (ui-polish 2026-12): below md the table is hidden (`hidden md:table`, or the DataTable wrapper `hidden md:block`)
 * and each row becomes a card — title + one secondary line on the left, the status pill (or amount) on the right, an optional detail line below.
 * Rows that link use a real <Link> (middle-click, copy address); rows that select use a button with aria-pressed.
 */
export function MobileCardList({ items, className }: { items: MobileCard[]; className?: string }) {
  return (
    <ul className={cx('divide-y divide-line md:hidden', className)}>
      {items.map((it) => {
        const body = (
          <>
            {it.leading}
            <span className="min-w-0 flex-1">
              <span className="flex items-start justify-between gap-3">
                <span className="min-w-0">
                  <span className="block truncate font-medium text-ink">{it.title}</span>
                  {it.subtitle && <span className="num mt-0.5 block truncate text-xs text-ink-muted">{it.subtitle}</span>}
                </span>
                {it.trailing && <span className="shrink-0 text-right">{it.trailing}</span>}
              </span>
              {it.detail && <span className="num mt-1.5 block text-xs text-ink-muted">{it.detail}</span>}
            </span>
          </>
        );
        const cls = cx('flex min-h-11 w-full items-center gap-3 px-4 py-3 text-left text-sm transition-colors duration-fast active:bg-surface-2',
          'focus-visible:outline focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-focus', it.selected && 'bg-primary-soft');
        return (
          <li key={it.key}>
            {it.to ? <Link to={it.to} className={cls}>{body}</Link>
              : it.onClick ? <button type="button" onClick={it.onClick} aria-pressed={it.selected} className={cls}>{body}</button>
              : <div className={cls}>{body}</div>}
          </li>
        );
      })}
    </ul>
  );
}
