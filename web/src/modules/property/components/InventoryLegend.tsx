import { useTranslation } from 'react-i18next';
import { cx, focusRing } from '../../../design-system';
import { legendEntries, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatNumber } from '../../../platform/format';

/**
 * Legend of the inventory lens: every status of the dimension (catalogue order) with its colour, icon, label and count. Each entry is a
 * toggle that filters the grid to that status (several can be on); statuses no unit has are shown dimmed and cannot be toggled.
 */
export function InventoryLegend({ dimension, counts, active, onToggle }: {
  dimension: string; counts: Record<string, number>; active: ReadonlySet<string>; onToggle: (code: string) => void;
}) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const entries = legendEntries(catalog, dimension, counts);
  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex items-baseline gap-2">
        <h2 className="text-caption font-medium text-ink">{t('property.legend')}</h2>
        <span className="text-footnote text-ink-muted">{t('property.legendHint')}</span>
      </div>
      <ul className="flex flex-wrap gap-1.5" aria-label={t('property.legend')}>
        {entries.map((e) => {
          const on = active.has(e.code);
          const empty = e.count === 0;
          return (
            <li key={e.code}>
              <button type="button" aria-pressed={on} disabled={empty && !on} onClick={() => onToggle(e.code)}
                aria-label={t('property.legendEntry', { label: e.label, count: e.count })}
                className={cx('inline-flex items-center gap-1.5 rounded-md border px-1.5 py-1 transition-colors duration-fast ease-standard', focusRing,
                  on ? 'border-primary bg-primary-soft' : 'border-transparent hover:bg-surface-2', empty && 'opacity-50')}>
                <StatusBadge dimension={dimension} code={e.code} />
                <span className="num text-caption text-ink-muted">{formatNumber(e.count)}</span>
              </button>
            </li>
          );
        })}
      </ul>
    </div>
  );
}
