import { useTranslation } from 'react-i18next';
import { Card, DataTable, EmptyState, ErrorState, Loading, MobileCardList, PageHeader, type DataColumn } from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { formatDate } from '../../../platform/format';
import { SalesStagePill } from '../../../domain-ui/StatusPills';
import { type AgencyDeal, useAgencyDeals } from '../api';

/** Deals sold through my agency (ADR-044): unit, customer name, status. Holds and deposits are still made by the developer's sales staff. */
export function AgencyDealsPage() {
  const { t } = useTranslation();
  const q = useAgencyDeals();
  // phones: one card per deal (customer, deal no · unit, stage pill) instead of a table cut off at the edge (ui-polish 2026-12)
  const narrow = useMediaQuery('(max-width: 767px)');
  const stage = (d: AgencyDeal) => <SalesStagePill status={d.status}>{t(`sal.status.${d.status}`, { defaultValue: d.status })}</SalesStagePill>;
  const columns: DataColumn<AgencyDeal>[] = [
    { key: 'no', header: t('portal.dealNo'), cell: (d) => <span className="font-mono">{d.transactionNo}</span> },
    { key: 'unit', header: t('portal.unit'), value: (d) => d.propertyCode ?? `#${d.propertyId}` },
    { key: 'customer', header: t('agencyPortal.customer'), cell: (d) => <span className="font-medium">{d.customerName ?? '–'}</span> },
    { key: 'status', header: t('col.statusLabel'), cell: stage },
    { key: 'since', header: t('agencyPortal.since'), cell: (d) => <span className="num whitespace-nowrap text-ink-muted">{formatDate(d.statusChangedAt)}</span> },
  ];
  return (
    <>
      <PageHeader title={t('agencyPortal.deals')} />
      <Card padding="none">
        {narrow ? (
          q.isPending ? <Loading /> : q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
            : q.data.length === 0 ? <EmptyState>{t('agencyPortal.noDeals')}</EmptyState> : (
              <MobileCardList items={q.data.map((d) => ({
                key: d.id, title: d.customerName ?? d.transactionNo, subtitle: `${d.transactionNo} · ${d.propertyCode ?? `#${d.propertyId}`}`,
                trailing: stage(d), detail: formatDate(d.statusChangedAt),
              }))} />
            )
        ) : (
          <DataTable caption={t('agencyPortal.deals')} columns={columns} rows={q.data ?? []} rowKey={(d) => d.id} loading={q.isPending}
            error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('agencyPortal.noDeals')} />
        )}
      </Card>
    </>
  );
}
