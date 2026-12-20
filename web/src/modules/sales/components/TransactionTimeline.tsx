import { useTranslation } from 'react-i18next';
import { Timeline } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import type { TimelineItem } from '../api';
import { SalStatus } from '../pages/shared';

/**
 * Status history of a transaction, newest last as the server returns it. Every line comes from GET /sal/transactions/{id}/timeline:
 * time, from → to status, reason, who (user id) and the source record – nothing is inferred or added.
 */
export function TransactionTimeline({ items }: { items: TimelineItem[] }) {
  const { t } = useTranslation();
  return (
    <Timeline label={t('sal.transaction.timeline')} empty={t('sal.timeline.empty')} items={items.map((x) => ({
      key: x.id,
      title: (
        <>
          {x.fromStatus && (
            <>
              <SalStatus status={x.fromStatus} t={t} />
              <span aria-hidden className="text-ink-subtle">→</span>
              <span className="sr-only">{t('sal.timeline.to')}</span>
            </>
          )}
          <SalStatus status={x.toStatus} t={t} />
        </>
      ),
      meta: (
        <>
          <time className="num" dateTime={x.createdAt}>{formatDateTime(x.createdAt)}</time>
          {x.changedBy !== null && <span>{t('sal.timeline.by', { id: x.changedBy })}</span>}
          {x.sourceType && <span>{t('sal.timeline.source', { type: x.sourceType, id: x.sourceId ?? '' })}</span>}
        </>
      ),
      body: x.reason || undefined,
    }))} />
  );
}
