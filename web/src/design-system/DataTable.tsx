import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react';
import { useLayoutEffect, useMemo, useRef, useState, type KeyboardEvent, type MouseEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { EmptyState, ErrorState, Skeleton } from './Feedback';
import { cx, focusRing } from './utils';

export type SortDir = 'asc' | 'desc';
export type SortState = { key: string; dir: SortDir } | null;
type Primitive = string | number | boolean | Date | null | undefined;

export type DataColumn<T> = {
  key: string;
  header: ReactNode;
  /** Plain-text name when `header` is not a string (sort button label). */
  headerLabel?: string;
  /** Value used for sorting and, without `cell`, for display. */
  value?: (row: T) => Primitive;
  /** Custom cell content. Format numbers with platform/format (formatVnd, formatArea, formatNumber, formatDate). */
  cell?: (row: T) => ReactNode;
  /** Right-aligned, tabular figures: money, areas, counts, coordinates. */
  numeric?: boolean;
  align?: 'left' | 'center' | 'right';
  sortable?: boolean;
  /** CSS width, e.g. "8rem" or "20%". */
  width?: string;
  className?: string;
};

export type DataTableProps<T> = {
  columns: DataColumn<T>[];
  rows: T[];
  rowKey: (row: T, index: number) => string | number;
  /** Table caption: names the table for screen readers (visually hidden unless captionVisible). */
  caption: string;
  captionVisible?: boolean;
  /** Controlled sort (server-side): rows are shown as given. Without it the table sorts locally from `defaultSort`. */
  sort?: SortState;
  onSortChange?: (sort: SortState) => void;
  defaultSort?: SortState;
  onRowClick?: (row: T) => void;
  /** Accessible name of a clickable row (e.g. the parcel code). */
  rowLabel?: (row: T) => string;
  selectedKey?: string | number | null;
  loading?: boolean;
  error?: unknown;
  onRetry?: () => void;
  /** Content of the empty state (default "Chưa có dữ liệu."). */
  empty?: ReactNode;
  density?: 'compact' | 'regular';
  /** Scroll height of the body; the header stays sticky. Needed for windowing. */
  maxHeight?: string;
  /** Render only the visible rows. 'auto' (default) switches on above 500 rows. Rows then have a fixed height and do not wrap. */
  virtualize?: boolean | 'auto';
  className?: string;
};

const VIRTUAL_THRESHOLD = 500;
const OVERSCAN = 8;

function compare(a: Primitive, b: Primitive): number {
  const empty = (v: Primitive) => v === null || v === undefined || v === '';
  if (empty(a) && empty(b)) return 0;
  if (empty(a)) return 1; // empty values last in both directions
  if (empty(b)) return -1;
  if (a instanceof Date && b instanceof Date) return a.getTime() - b.getTime();
  if (typeof a === 'number' && typeof b === 'number') return a - b;
  if (typeof a === 'boolean' && typeof b === 'boolean') return Number(a) - Number(b);
  return String(a).localeCompare(String(b), 'vi', { numeric: true, sensitivity: 'base' });
}

/** Sorts a copy of rows by a column (stable, empty values last). */
export function sortRows<T>(rows: T[], columns: DataColumn<T>[], sort: SortState): T[] {
  if (!sort) return rows;
  const col = columns.find((c) => c.key === sort.key);
  if (!col?.value) return rows;
  const get = col.value;
  const dir = sort.dir === 'asc' ? 1 : -1;
  return rows
    .map((r, i) => [r, i] as const)
    .sort(([a, ia], [b, ib]) => {
      const va = get(a), vb = get(b);
      const emptyA = va === null || va === undefined || va === '', emptyB = vb === null || vb === undefined || vb === '';
      if (emptyA !== emptyB) return emptyA ? 1 : -1;
      return compare(va, vb) * dir || ia - ib;
    })
    .map(([r]) => r);
}

const nextSort = (cur: SortState, key: string): SortState => (cur?.key === key ? { key, dir: cur.dir === 'asc' ? 'desc' : 'asc' } : { key, dir: 'asc' });

const display = (v: Primitive) =>
  v === null || v === undefined || v === '' ? '—' : v instanceof Date ? v.toISOString().slice(0, 10) : typeof v === 'boolean' ? (v ? '✓' : '—') : String(v);

/**
 * Data table (ADR-108): typed columns, sortable headers (aria-sort), sticky header, numbers right-aligned in tabular figures, clickable rows
 * (Enter), loading / error / empty states and simple windowing for long lists – no dependency.
 */
export function DataTable<T>(p: DataTableProps<T>) {
  const { t } = useTranslation();
  const [innerSort, setInnerSort] = useState<SortState>(p.defaultSort ?? null);
  const controlled = p.sort !== undefined;
  const sort = controlled ? p.sort! : innerSort;
  const shown = useMemo(() => (controlled ? p.rows : sortRows(p.rows, p.columns, sort)), [controlled, p.rows, p.columns, sort]);

  const compact = p.density === 'compact';
  const rowHeight = compact ? 32 : 40;
  const virtual = p.virtualize === true || ((p.virtualize ?? 'auto') === 'auto' && shown.length > VIRTUAL_THRESHOLD);
  const maxHeight = p.maxHeight ?? (virtual ? '32rem' : undefined);
  const scroller = useRef<HTMLDivElement>(null);
  const [scrollTop, setScrollTop] = useState(0);
  const [viewport, setViewport] = useState(512);
  useLayoutEffect(() => {
    if (!virtual || !scroller.current) return;
    const h = scroller.current.clientHeight;
    if (h > 0) setViewport(h);
  }, [virtual]);

  let start = 0, end = shown.length;
  if (virtual) {
    start = Math.max(0, Math.floor(scrollTop / rowHeight) - OVERSCAN);
    end = Math.min(shown.length, Math.ceil((scrollTop + viewport) / rowHeight) + OVERSCAN);
  }
  const windowRows = shown.slice(start, end);

  const changeSort = (key: string) => {
    const s = nextSort(sort, key);
    if (!controlled) setInnerSort(s);
    p.onSortChange?.(s);
  };
  const cellPad = compact ? 'px-3 py-1' : 'px-3 py-2';
  const alignOf = (c: DataColumn<T>) => (c.numeric ? 'right' : c.align ?? 'left');
  const alignCls = (c: DataColumn<T>) => ({ left: 'text-left', center: 'text-center', right: 'text-right' })[alignOf(c)];

  const activate = (row: T, e: MouseEvent | KeyboardEvent) => {
    if (!p.onRowClick) return;
    const target = e.target as HTMLElement;
    if (target !== e.currentTarget && target.closest('a, button, input, select, textarea, label, [role="button"]')) return;
    p.onRowClick(row);
  };

  const body = () => {
    if (p.error) return (
      <tr><td colSpan={p.columns.length} className="p-3"><ErrorState error={p.error} onRetry={p.onRetry} /></td></tr>
    );
    if (p.loading && shown.length === 0) return Array.from({ length: 5 }, (_, i) => (
      <tr key={`sk${i}`} className="border-b border-line last:border-0">
        {p.columns.map((c) => <td key={c.key} className={cellPad}><Skeleton className={cx('h-3', c.numeric ? 'ml-auto w-16' : 'w-3/4')} /></td>)}
      </tr>
    ));
    if (shown.length === 0) return (
      <tr><td colSpan={p.columns.length} className="p-0"><EmptyState size="sm">{p.empty ?? t('ds.table.empty')}</EmptyState></td></tr>
    );
    return (
      <>
        {virtual && start > 0 && <tr aria-hidden style={{ height: start * rowHeight }} />}
        {windowRows.map((row, i) => {
          const index = start + i;
          const key = p.rowKey(row, index);
          const selected = p.selectedKey !== undefined && p.selectedKey !== null && p.selectedKey === key;
          return (
            <tr key={key} aria-rowindex={index + 2} aria-current={selected || undefined}
              aria-label={p.onRowClick && p.rowLabel ? p.rowLabel(row) : undefined}
              tabIndex={p.onRowClick ? 0 : undefined}
              onClick={p.onRowClick ? (e) => activate(row, e) : undefined}
              onKeyDown={p.onRowClick ? (e) => { if (e.key === 'Enter' && e.target === e.currentTarget) { e.preventDefault(); activate(row, e); } } : undefined}
              style={virtual ? { height: rowHeight } : undefined}
              className={cx('border-b border-line last:border-0 transition-colors duration-fast',
                p.onRowClick && cx('cursor-pointer hover:bg-surface-2 focus-visible:bg-surface-2', focusRing, 'focus-visible:-outline-offset-2'),
                selected && 'bg-primary-soft hover:bg-primary-soft')}>
              {p.columns.map((c) => (
                <td key={c.key} className={cx(cellPad, alignCls(c), c.numeric && 'num whitespace-nowrap', virtual && 'truncate whitespace-nowrap', 'align-middle', c.className)}>
                  {c.cell ? c.cell(row) : display(c.value?.(row))}
                </td>
              ))}
            </tr>
          );
        })}
        {virtual && end < shown.length && <tr aria-hidden style={{ height: (shown.length - end) * rowHeight }} />}
      </>
    );
  };

  return (
    <div ref={scroller} className={cx('relative w-full overflow-auto scrollbar-thin', p.className)} style={maxHeight ? { maxHeight } : undefined}
      onScroll={virtual ? (e) => setScrollTop(e.currentTarget.scrollTop) : undefined} aria-busy={p.loading || undefined}>
      <table className={cx('lc-table w-full border-separate border-spacing-0 text-sm', virtual && 'table-fixed')} aria-rowcount={shown.length + 1}>
        <caption className={p.captionVisible ? 'px-3 pb-2 text-left text-headline text-ink' : 'sr-only'}>{p.caption}</caption>
        <thead>
          <tr aria-rowindex={1}>
            {p.columns.map((c) => {
              const active = sort?.key === c.key;
              const ariaSort = c.sortable ? (active ? (sort!.dir === 'asc' ? 'ascending' : 'descending') : 'none') : undefined;
              const Icon = active ? (sort!.dir === 'asc' ? ArrowUp : ArrowDown) : ArrowUpDown;
              return (
                <th key={c.key} scope="col" aria-sort={ariaSort} style={c.width ? { width: c.width } : undefined}
                  className={cx('sticky top-0 z-10 border-b border-line bg-surface/95 text-caption font-medium text-ink-muted backdrop-blur', cellPad, alignCls(c))}>
                  {c.sortable ? (
                    <button type="button" onClick={() => changeSort(c.key)}
                      aria-label={t('ds.table.sortBy', { column: c.headerLabel ?? (typeof c.header === 'string' ? c.header : c.key) })}
                      className={cx('inline-flex items-center gap-1 rounded-sm hover:text-ink', focusRing, alignOf(c) === 'right' && 'flex-row-reverse', active && 'text-ink')}>
                      {c.header}
                      <Icon className={cx('h-3 w-3 shrink-0', !active && 'opacity-40')} aria-hidden />
                    </button>
                  ) : c.header}
                </th>
              );
            })}
          </tr>
        </thead>
        <tbody>{body()}</tbody>
      </table>
    </div>
  );
}
