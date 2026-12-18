import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useVendorOrders } from '../api';
import { Badge } from './shared';

/** Purchase orders the developer has issued to my company (ADR-046) with my answer (ADR-075); open one to confirm / decline or invoice it. */
export function VendorOrdersPage() {
  const { t } = useTranslation();
  const q = useVendorOrders();
  return (
    <>
      <PageHeader title={t('vendorPortal.orders')} />
      <Card>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
          ? <EmptyState>{t('vendorPortal.noOrders')}</EmptyState> : (
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('vendorPortal.orderNo')}</th><th>{t('vendorPortal.orderDate')}</th><th>{t('vendorPortal.expectedDate')}</th>
                <th className="text-right">{t('vendorPortal.total')}</th><th>{t('pur.statusLabel')}</th><th>{t('vendorPortal.response')}</th>
              </tr></thead>
              <tbody>
                {q.data.map((o) => (
                  <tr key={o.id} className="border-t border-line">
                    <td className="font-mono"><Link className="text-primary hover:underline" to={`/vendor/orders/${o.id}`}>{o.orderNo}</Link></td>
                    <td>{formatDate(o.orderDate)}</td><td>{formatDate(o.expectedDate)}</td><td className="text-right">{formatVnd(o.totalAmount)}</td>
                    <td>{t(`pur.status.${o.status}`, { defaultValue: o.status })}</td>
                    <td>{o.vendorResponse ? <Badge code={o.vendorResponse} label={t(`vendorPortal.responseStatus.${o.vendorResponse}`)} />
                      : o.status === 'ISSUED' ? <span className="text-xs text-warning">{t('vendorPortal.awaitingResponse')}</span> : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </Card>
    </>
  );
}
