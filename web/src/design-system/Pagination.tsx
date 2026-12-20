import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { formatNumber } from '../platform/format';
import { cx, focusRing } from './utils';

/** Page numbers to show: always first and last, the current page ±1, "…" for gaps. */
export function pageList(page: number, pages: number): Array<number | 'gap'> {
  if (pages <= 7) return Array.from({ length: pages }, (_, i) => i + 1);
  const out: Array<number | 'gap'> = [1];
  const from = Math.max(2, page - 1), to = Math.min(pages - 1, page + 1);
  if (from > 2) out.push('gap');
  for (let i = from; i <= to; i++) out.push(i);
  if (to < pages - 1) out.push('gap');
  out.push(pages);
  return out;
}

/** Pagination (1-based): "1–20 / 245", previous / next, page numbers with aria-current, optional page size. */
export function Pagination({ page, pageSize, total, onPageChange, onPageSizeChange, pageSizes = [20, 50, 100], className }: {
  page: number; pageSize: number; total: number; onPageChange: (page: number) => void;
  onPageSizeChange?: (size: number) => void; pageSizes?: number[]; className?: string;
}) {
  const { t } = useTranslation();
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const from = total === 0 ? 0 : (page - 1) * pageSize + 1;
  const to = Math.min(total, page * pageSize);
  const btn = cx('inline-flex h-8 min-w-8 items-center justify-center rounded-sm px-2 text-sm transition-colors duration-fast disabled:opacity-40', focusRing);
  return (
    <nav aria-label={t('ds.pagination.label')} className={cx('flex flex-wrap items-center justify-between gap-2 text-sm', className)}>
      <span className="num text-caption text-ink-muted">
        {t('ds.pagination.range', { from: formatNumber(from), to: formatNumber(to), total: formatNumber(total) })}
      </span>
      <div className="flex items-center gap-1">
        {onPageSizeChange && (
          <label className="mr-2 flex items-center gap-1 text-caption text-ink-muted">
            {t('ds.pagination.pageSize')}
            <select value={pageSize} onChange={(e) => onPageSizeChange(Number(e.target.value))}
              className="rounded-sm border border-line-strong bg-surface px-1 py-0.5 text-caption text-ink">
              {pageSizes.map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
          </label>
        )}
        <button type="button" className={cx(btn, 'text-ink-muted hover:bg-surface-2')} disabled={page <= 1} onClick={() => onPageChange(page - 1)}
          aria-label={t('ds.pagination.prev')}>
          <ChevronLeft className="h-4 w-4" aria-hidden />
        </button>
        {pageList(page, pages).map((p, i) =>
          p === 'gap' ? <span key={`g${i}`} aria-hidden className="px-1 text-ink-subtle">…</span> : (
            <button key={p} type="button" onClick={() => onPageChange(p)} aria-current={p === page ? 'page' : undefined}
              aria-label={t('ds.pagination.page', { page: p })}
              className={cx(btn, 'num', p === page ? 'bg-primary-soft font-semibold text-primary-dark' : 'text-ink hover:bg-surface-2')}>
              {p}
            </button>
          ))}
        <button type="button" className={cx(btn, 'text-ink-muted hover:bg-surface-2')} disabled={page >= pages} onClick={() => onPageChange(page + 1)}
          aria-label={t('ds.pagination.next')}>
          <ChevronRight className="h-4 w-4" aria-hidden />
        </button>
      </div>
    </nav>
  );
}
