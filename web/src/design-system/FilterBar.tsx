import { X } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { formatNumber } from '../platform/format';
import { SearchInput } from './Field';
import { cx, focusRing } from './utils';

export type ActiveFilter = { key: string; label: ReactNode; onRemove: () => void };

/**
 * Filter bar above a list or map: search, filter controls (children), the active filters as removable chips, "Xóa bộ lọc" and the result
 * count. It only renders what the caller passes – filtering itself stays in the page (usually on the server).
 */
export function FilterBar({ search, onSearch, searchLabel, children, active = [], onClearAll, resultCount, actions, className }: {
  search?: string; onSearch?: (q: string) => void; searchLabel?: string;
  children?: ReactNode;
  active?: ActiveFilter[];
  onClearAll?: () => void;
  /** Total matching records (from the server) – shown as "245 kết quả". */
  resultCount?: number | null;
  /** Right-aligned extras (view switch, export). */
  actions?: ReactNode;
  className?: string;
}) {
  const { t } = useTranslation();
  return (
    <div role="search" className={cx('flex flex-col gap-2', className)}>
      <div className="flex flex-wrap items-center gap-2">
        {onSearch && <SearchInput value={search ?? ''} onChange={onSearch} label={searchLabel} className="w-full sm:w-72" />}
        {children}
        <div className="ml-auto flex items-center gap-2">
          {resultCount !== undefined && resultCount !== null && (
            <span className="num text-caption text-ink-muted" aria-live="polite">{t('ds.filter.results', { count: formatNumber(resultCount) })}</span>
          )}
          {actions}
        </div>
      </div>
      {active.length > 0 && (
        <ul className="flex flex-wrap items-center gap-1.5" aria-label={t('ds.filter.active')}>
          {active.map((f) => (
            <li key={f.key} className="inline-flex items-center gap-1 rounded-full border border-line bg-surface py-0.5 pl-2.5 pr-1 text-caption text-ink">
              {f.label}
              <button type="button" onClick={f.onRemove} aria-label={t('ds.filter.remove')}
                className={cx('rounded-full p-0.5 text-ink-subtle hover:bg-surface-2 hover:text-ink', focusRing)}>
                <X className="h-3 w-3" aria-hidden />
              </button>
            </li>
          ))}
          {onClearAll && (
            <li>
              <button type="button" onClick={onClearAll} className={cx('rounded-sm px-1.5 text-caption font-medium text-primary hover:underline', focusRing)}>
                {t('ds.filter.clearAll')}
              </button>
            </li>
          )}
        </ul>
      )}
    </div>
  );
}
