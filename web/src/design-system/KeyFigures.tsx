import type { CSSProperties, ReactNode } from 'react';
import { cx } from './utils';

export type KeyFigure = { label: ReactNode; value: ReactNode; hint?: ReactNode; emphasis?: boolean };

/**
 * Key figures under a detail header (ui-polish 2026-12): 2–5 labelled values (amounts, dates, counts) in one hairline card, divided into equal
 * cells; wraps to two columns on phones. Values use tabular figures; `hint` is a short secondary line (e.g. "gồm VAT"). Values come from the
 * caller's data – nothing is estimated here.
 */
export function KeyFigures({ items, className }: { items: KeyFigure[]; className?: string }) {
  return (
    <dl className={cx('mb-4 grid grid-cols-2 gap-px overflow-hidden rounded-lg border border-line bg-line shadow-card sm:[grid-template-columns:repeat(var(--n),minmax(0,1fr))]', className)}
      style={{ '--n': items.length } as CSSProperties}>
      {items.map((it, i) => (
        <div key={i} className={cx('min-w-0 bg-surface px-4 py-3.5 sm:px-5', items.length % 2 === 1 && i === items.length - 1 && 'col-span-2 sm:col-span-1')}>
          <dt className="truncate text-xs font-medium !text-ink-subtle">{it.label}</dt>
          <dd className={cx('num mt-1 break-words font-display font-semibold tracking-tight sm:truncate', it.emphasis ? 'text-base sm:text-xl' : 'text-base sm:text-lg')}>{it.value}</dd>
          {it.hint && <div className="mt-0.5 truncate text-xs text-ink-subtle">{it.hint}</div>}
        </div>
      ))}
    </dl>
  );
}
