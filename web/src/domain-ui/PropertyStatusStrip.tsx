import { cx } from '../design-system/utils';
import { DIMENSIONS, dimensionIcon, useStatusCatalog } from './propertyStatus';
import { StatusBadge } from './StatusBadge';

export type PropertyStatuses = { sales: string; payment: string; construction: string; handover: string; legal: string; occupancy: string; warranty: string };

export const statusOf = (s: PropertyStatuses, dimension: string): string =>
  ({ SALES: s.sales, PAYMENT: s.payment, CONSTRUCTION: s.construction, HANDOVER: s.handover, LEGAL: s.legal, OCCUPANCY: s.occupancy, WARRANTY: s.warranty })[
    dimension
  ] ?? '';

/** All 7 dimensions of one property (08 §2.2, 10 §4): dimension name from the catalogue, its icon, and the status badge. */
export function PropertyStatusStrip({ statuses, compact }: { statuses: PropertyStatuses; compact?: boolean }) {
  const { data } = useStatusCatalog();
  return (
    // one dimension per row, badge never wraps (ui-polish 2026-12); compact keeps the bordered list
    <dl className={compact ? 'flex flex-col divide-y divide-line rounded-md border border-line' : 'grid grid-cols-1 divide-y divide-line'}>
      {DIMENSIONS.map((d) => {
        const Icon = dimensionIcon[d];
        const name = data?.dimensions.find((x) => x.code === d)?.name ?? d;
        return (
          <div key={d} className={cx('min-w-0', compact
            ? 'flex items-center justify-between gap-2 px-3 py-2'
            : 'flex items-center justify-between gap-3 py-2 first:pt-0 last:pb-0')}>
            <dt className="flex min-w-0 items-center gap-2 text-sm text-ink-muted">
              <Icon className="h-4 w-4 shrink-0" aria-hidden />
              {name}
            </dt>
            <dd className="shrink-0">
              <StatusBadge dimension={d} code={statusOf(statuses, d)} />
            </dd>
          </div>
        );
      })}
    </dl>
  );
}
