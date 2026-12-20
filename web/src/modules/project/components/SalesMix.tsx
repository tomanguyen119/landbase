import { useTranslation } from 'react-i18next';
import { palette } from '../../../design-system/tokens';
import { ErrorState, Skeleton } from '../../../design-system';
import { resolveStatusMeta, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatNumber } from '../../../platform/format';
import { useTheme } from '../../../platform/theme';
import { countByStatus, useProjectSalesMix } from '../api';

/**
 * Units of the project by current sales status, from the inventory summary (bảng hàng). A stacked bar in the status palette colours plus the
 * same numbers as a list (the bar is decorative – the list carries the data). No "sold %" is computed: which statuses count as sold is a
 * business definition the product has not fixed.
 */
export function SalesMix({ projectId }: { projectId: number }) {
  const { t } = useTranslation();
  const q = useProjectSalesMix(projectId, true);
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  if (q.isPending) return <Skeleton lines={3} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const rows = countByStatus(q.data);
  const total = rows.reduce((a, r) => a + r.count, 0);
  if (total === 0) return <p className="text-sm text-ink-muted">{t('project.noUnits')}</p>;
  return (
    <div className="flex flex-col gap-3">
      <div className="flex items-baseline justify-between gap-2">
        <span className="text-caption text-ink-muted">{t('project.salesMix')}</span>
        <span className="num text-title-sm text-ink">{t('project.unitsTotal', { count: total, n: formatNumber(total) })}</span>
      </div>
      <div aria-hidden className="flex h-2.5 w-full overflow-hidden rounded-full bg-surface-2">
        {rows.map((r) => {
          const meta = resolveStatusMeta(catalog, 'SALES', r.status);
          return <span key={r.status} className="h-full" style={{ width: `${(r.count / total) * 100}%`, backgroundColor: palette[meta.token][mode].border }} />;
        })}
      </div>
      <ul className="grid grid-cols-1 gap-1.5 sm:grid-cols-2">
        {rows.map((r) => (
          <li key={r.status} className="flex items-center justify-between gap-2">
            <StatusBadge dimension="SALES" code={r.status} />
            <span className="num text-sm text-ink">{formatNumber(r.count)}</span>
          </li>
        ))}
      </ul>
      <p className="text-footnote text-ink-muted">{t('project.salesMixHint')}</p>
    </div>
  );
}
