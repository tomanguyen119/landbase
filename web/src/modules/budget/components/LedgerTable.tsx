import { Fragment, type KeyboardEvent, type MouseEvent, type ReactNode } from 'react';
import { cx, EmptyState, focusRing } from '../../../design-system';

/**
 * Dense accounting table (wave 2, module-local – proposed for promotion to the design system).
 * Modules may not import each other (architecture.test.ts), so finance, accounting, budget, asset and procurement each hold an identical copy;
 * LedgerTable.test.tsx (accounting) keeps the copies byte-identical until the component moves to design-system/.
 * DataTable covers lists; books need more: grouped headers (Nợ / Có under "Đầu kỳ", "Phát sinh", "Cuối kỳ"), an opening-balance row, a totals
 * row in <tfoot>, an optional detail row under a line, and editable cells. Numbers are right-aligned in tabular figures (`num`); rows are
 * never re-sorted (a book keeps its order). Clickable rows are keyboard reachable (Tab, Enter), as in DataTable.
 */
export type LedgerColumn<T> = {
  key: string;
  header: ReactNode;
  cell: (row: T, index: number) => ReactNode;
  /** Money, quantities, counts: right-aligned tabular figures. */
  numeric?: boolean;
  width?: string;
  className?: string;
};

/** A summary row (opening balance, totals): cells by column key; missing keys stay empty. */
export type LedgerSummary = { key: string; cells: Record<string, ReactNode>; tone?: 'muted' | 'strong' };

/** A header group spanning several columns (rendered as an extra header row). `span` counts columns. */
export type LedgerGroup = { key: string; label: ReactNode; span: number };

export type LedgerTableProps<T> = {
  columns: LedgerColumn<T>[];
  rows: T[];
  rowKey: (row: T, index: number) => string | number;
  /** Names the table for screen readers (visually hidden). */
  caption: string;
  groups?: LedgerGroup[];
  /** Rows before the data (e.g. opening balance), in <tbody>. */
  leading?: LedgerSummary[];
  /** Rows after the data (totals, closing balance), in <tfoot>. */
  totals?: LedgerSummary[];
  onRowClick?: (row: T) => void;
  rowLabel?: (row: T) => string;
  selectedKey?: string | number | null;
  /** Full-width content under a row (e.g. candidates to match). */
  detail?: (row: T) => ReactNode;
  rowClassName?: (row: T) => string | undefined;
  empty?: ReactNode;
  density?: 'compact' | 'regular';
  className?: string;
};

export function LedgerTable<T>(p: LedgerTableProps<T>) {
  const pad = (p.density ?? 'compact') === 'compact' ? 'px-3 py-1.5' : 'px-3 py-2';
  const align = (c: LedgerColumn<T>) => (c.numeric ? 'num whitespace-nowrap text-right' : 'text-left');
  const activate = (row: T, e: MouseEvent | KeyboardEvent) => {
    if (!p.onRowClick) return;
    const target = e.target as HTMLElement;
    if (target !== e.currentTarget && target.closest('a, button, input, select, textarea, label, [role="button"], [role="combobox"]')) return;
    p.onRowClick(row);
  };
  const summary = (s: LedgerSummary, n: number, foot: boolean) => (
    <tr key={s.key} className={s.tone === 'muted' ? 'text-ink-muted' : 'font-semibold text-ink'}>
      {p.columns.map((c) => (
        <td key={c.key} className={cx(pad, align(c), (foot || n > 0) && 'border-t', foot ? 'border-line-strong' : 'border-line',
          s.tone !== 'muted' && 'bg-surface-2/60')}>{s.cells[c.key] ?? null}</td>
      ))}
    </tr>
  );
  const lead = p.leading?.length ?? 0;
  return (
    <div className={cx('w-full overflow-x-auto scrollbar-thin', p.className)}>
      <table className="lc-table w-full border-separate border-spacing-0 text-sm">
        <caption className="sr-only">{p.caption}</caption>
        <thead>
          {p.groups && (
            <tr>
              {p.groups.map((g) => (
                <th key={g.key} scope="colgroup" colSpan={g.span}
                  className={cx('border-b border-line bg-surface text-caption font-medium text-ink-muted', pad, g.span > 1 ? 'text-center' : 'text-left')}>
                  {g.label}
                </th>
              ))}
            </tr>
          )}
          <tr>
            {p.columns.map((c) => (
              <th key={c.key} scope="col" style={c.width ? { width: c.width } : undefined}
                className={cx('sticky top-0 z-10 border-b border-line bg-surface/95 text-caption font-medium text-ink-muted backdrop-blur', pad,
                  c.numeric ? 'text-right' : 'text-left')}>
                {c.header}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {p.leading?.map((s, n) => summary(s, n, false))}
          {p.rows.length === 0 && (
            <tr><td colSpan={p.columns.length} className="p-0"><EmptyState size="sm">{p.empty}</EmptyState></td></tr>
          )}
          {p.rows.map((row, i) => {
            const key = p.rowKey(row, i);
            const selected = p.selectedKey !== undefined && p.selectedKey !== null && p.selectedKey === key;
            const extra = p.detail?.(row);
            return (
              <Fragment key={key}>
                <tr aria-current={selected || undefined} aria-label={p.onRowClick && p.rowLabel ? p.rowLabel(row) : undefined}
                  tabIndex={p.onRowClick ? 0 : undefined}
                  onClick={p.onRowClick ? (e) => activate(row, e) : undefined}
                  onKeyDown={p.onRowClick ? (e) => { if (e.key === 'Enter' && e.target === e.currentTarget) { e.preventDefault(); activate(row, e); } } : undefined}
                  className={cx('transition-colors duration-fast',
                    p.onRowClick && cx('cursor-pointer hover:bg-surface-2 focus-visible:bg-surface-2', focusRing, 'focus-visible:-outline-offset-2'),
                    selected && 'bg-primary-soft hover:bg-primary-soft', p.rowClassName?.(row))}>
                  {p.columns.map((c) => (
                    <td key={c.key} className={cx(pad, align(c), (i > 0 || lead > 0) && 'border-t border-line', 'align-middle', c.className)}>{c.cell(row, i)}</td>
                  ))}
                </tr>
                {extra && <tr><td colSpan={p.columns.length} className="border-t border-line bg-surface-2 p-3 text-caption">{extra}</td></tr>}
              </Fragment>
            );
          })}
        </tbody>
        {p.totals && p.totals.length > 0 && <tfoot>{p.totals.map((s, n) => summary(s, n, true))}</tfoot>}
      </table>
    </div>
  );
}
