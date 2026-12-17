import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Card } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useItems } from '../api';
import { HdoStatus } from './shared';

/** Handover attempts of a deal, on the transaction page (slot sales.transaction.detail). Units are added from an approved handover plan. */
export function HandoverCard({ transactionId, status }: { transactionId: number; isActive: boolean; status?: string }) {
  const { t } = useTranslation();
  const canView = useCan('hdo.plan.view');
  const q = useItems({ transactionId }, canView && (status === 'CONTRACT_SIGNED' || status === 'HANDED_OVER'));
  if (!canView || !(status === 'CONTRACT_SIGNED' || status === 'HANDED_OVER')) return null;
  return (
    <Card className="mt-4" title={t('hdo.card.title')}>
      {!q.data || q.data.items.length === 0 ? <p className="text-sm text-ink-muted">{t('hdo.card.none')}</p> : (
        <ul className="text-sm">
          {q.data.items.map((i) => (
            <li key={i.id} className="flex flex-wrap items-center gap-2 border-t border-line py-1 first:border-t-0">
              <Link className="text-primary underline-offset-2 hover:underline" to={`/app/handover-items/${i.id}`}>{i.planNo} · {t('hdo.item.attempt', { n: i.attemptNo })}</Link>
              <HdoStatus status={i.status} t={t} />
              {i.actualHandoverAt && formatDateTime(i.actualHandoverAt)}
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
