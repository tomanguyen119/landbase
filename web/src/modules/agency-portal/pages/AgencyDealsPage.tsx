import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { SalesStagePill } from '../../../domain-ui/StatusPills';
import { useAgencyDeals } from '../api';

/** Deals sold through my agency (ADR-044): unit, customer name, status. Holds and deposits are still made by the developer's sales staff. */
export function AgencyDealsPage() {
  const { t } = useTranslation();
  const q = useAgencyDeals();
  return (
    <>
      <PageHeader title={t('agencyPortal.deals')} />
      <Card>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
          ? <EmptyState>{t('agencyPortal.noDeals')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={q.data.map((d) => ({
              key: d.id, title: d.customerName ?? d.transactionNo, subtitle: `${d.transactionNo} · ${d.propertyCode ?? `#${d.propertyId}`}`,
              trailing: <SalesStagePill status={d.status}>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</SalesStagePill>,
              detail: formatDate(d.statusChangedAt),
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('portal.dealNo')}</th><th>{t('portal.unit')}</th><th>{t('agencyPortal.customer')}</th><th>{t('col.statusLabel')}</th><th>{t('agencyPortal.since')}</th>
              </tr></thead>
              <tbody>
                {q.data.map((d) => (
                  <tr key={d.id} className="border-t border-line">
                    <td className="font-mono">{d.transactionNo}</td><td>{d.propertyCode ?? `#${d.propertyId}`}</td><td className="font-medium">{d.customerName ?? '–'}</td>
                    <td><SalesStagePill status={d.status}>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</SalesStagePill></td>
                    <td className="whitespace-nowrap text-ink-muted">{formatDate(d.statusChangedAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </>
          )}
      </Card>
    </>
  );
}
