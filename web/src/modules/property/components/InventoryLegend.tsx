import { useTranslation } from 'react-i18next';
import { cx, focusRing } from '../../../design-system';
import { legendEntries, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatNumber } from '../../../platform/format';

/**
 * Legend of the inventory lens: every status of the dimension (catalogue order) with its colour, icon, label and count. Each entry is a
 * toggle that filters the grid to that status (several can be on); statuses no unit has are shown dimmed and cannot be toggled.
 * `compact` (one line above the grid): no heading, statuses no unit has are left out (unless selected), `trailing` text at the end.
 */
export function InventoryLegend({ dimension, counts, active, onToggle, compact, trailing }: {
  dimension: string; counts: Record<string, number>; active: ReadonlySet<string>; onToggle: (code: string) => void; compact?: boolean; trailing?: string;
}) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const entries = legendEntries(catalog, dimension, counts).filter((e) => !compact || e.count > 0 || active.has(e.code));
  const list = (
    <ul className={cx('flex flex-wrap', compact ? 'gap-1' : 'gap-1.5')} aria-label={t('property.legend')} title={compact ? t('property.legendHint') : undefined}>
      {entries.map((e) => {
        const on = active.has(e.code);
        const empty = e.count === 0;
        return (
          <li key={e.code}>
            <button type="button" aria-pressed={on} disabled={empty && !on} onClick={() => onToggle(e.code)}
              aria-label={t('property.legendEntry', { label: e.label, count: e.count })}
              className={cx('inline-flex items-center gap-1.5 rounded-md border transition-colors duration-fast ease-standard', focusRing,
                compact ? 'px-1 py-0.5' : 'px-1.5 py-1',
                on ? 'border-primary bg-primary-soft' : 'border-transparent hover:bg-surface-2', empty && 'opacity-50')}>
              <StatusBadge dimension={dimension} code={e.code} />
              <span className="num text-caption text-ink-muted">{formatNumber(e.count)}</span>
            </button>
          </li>
        );
      })}
    </ul>
  );
  if (compact) return (
    <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
      {list}
      {trailing && <span className="ml-auto text-footnote text-ink-subtle">{trailing}</span>}
    </div>
  );
  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex items-baseline gap-2">
        <h2 className="text-caption font-medium text-ink">{t('property.legend')}</h2>
        <span className="text-footnote text-ink-muted">{t('property.legendHint')}</span>
      </div>
      {list}
    </div>
  );
}
