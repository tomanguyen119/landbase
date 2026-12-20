import { useTranslation } from 'react-i18next';
import { EmptyState } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import type { TimelineItem } from '../api';
import { SalStatus } from '../pages/shared';

/**
 * Status history of a transaction, newest last as the server returns it. Every line comes from GET /sal/transactions/{id}/timeline:
 * time, from → to status, reason, who (user id) and the source record – nothing is inferred or added.
 */
export function TransactionTimeline({ items }: { items: TimelineItem[] }) {
  const { t } = useTranslation();
  if (items.length === 0) return <EmptyState size="sm">{t('sal.timeline.empty')}</EmptyState>;
  return (
    <ol className="relative flex flex-col gap-3 border-l border-line pl-4" aria-label={t('sal.transaction.timeline')}>
      {items.map((x) => (
        <li key={x.id} className="relative">
          <span aria-hidden className="absolute -left-[1.3125rem] top-1.5 h-2.5 w-2.5 rounded-full border-2 border-surface bg-primary" />
          <div className="flex flex-wrap items-center gap-1.5 text-sm">
            {x.fromStatus && (
              <>
                <SalStatus status={x.fromStatus} t={t} />
                <span aria-hidden className="text-ink-subtle">→</span>
                <span className="sr-only">{t('sal.timeline.to')}</span>
              </>
            )}
            <SalStatus status={x.toStatus} t={t} />
          </div>
          <div className="mt-0.5 flex flex-wrap gap-x-2 text-caption text-ink-muted">
            <time className="num" dateTime={x.createdAt}>{formatDateTime(x.createdAt)}</time>
            {x.changedBy !== null && <span>{t('sal.timeline.by', { id: x.changedBy })}</span>}
            {x.sourceType && <span>{t('sal.timeline.source', { type: x.sourceType, id: x.sourceId ?? '' })}</span>}
          </div>
          {x.reason && <p className="mt-0.5 text-sm text-ink">{x.reason}</p>}
        </li>
      ))}
    </ol>
  );
}
