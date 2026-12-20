import type { ReactNode } from 'react';
import { cx } from '../../../design-system';

/** One labelled amount; `value` is already formatted by the caller (platform/format) – nothing is computed here. */
export type MoneyRow = { key: string; label: ReactNode; value: ReactNode; strong?: boolean; full?: ReactNode };

/**
 * Label / amount pairs: labels left, amounts right-aligned in tabular figures, the total row emphasised with a hairline above.
 * `full` rows (notes, warnings) span the whole width. Candidate for promotion to the design system (wave-2 report a14).
 */
export function MoneyList({ rows, className, columns = 1 }: { rows: MoneyRow[]; className?: string; columns?: 1 | 2 }) {
  return (
    <dl className={cx('grid gap-x-4 gap-y-1 text-sm', columns === 2 ? 'grid-cols-2 sm:grid-cols-4' : 'grid-cols-2', className)}>
      {rows.map((r) => (r.full !== undefined ? (
        <dd key={r.key} className="col-span-full">{r.full}</dd>
      ) : (
        <div key={r.key} className={cx('contents', r.strong && '[&>*]:border-t [&>*]:border-line [&>*]:pt-1')}>
          <dt className={r.strong ? 'font-semibold text-ink' : 'text-ink-muted'}>{r.label}</dt>
          <dd className={cx('num whitespace-nowrap text-right', r.strong ? 'font-semibold text-ink' : 'text-ink')}>{r.value}</dd>
        </div>
      )))}
    </dl>
  );
}
