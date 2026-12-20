import { useTranslation } from 'react-i18next';
import { Card, DataTable, PageHeader, type DataColumn } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { type AgencyDeal, useAgencyDeals } from '../api';

/** Deals sold through my agency (ADR-044): unit, customer name, status. Holds and deposits are still made by the developer's sales staff. */
export function AgencyDealsPage() {
  const { t } = useTranslation();
  const q = useAgencyDeals();
  const columns: DataColumn<AgencyDeal>[] = [
    { key: 'no', header: t('portal.dealNo'), cell: (d) => <span className="font-mono">{d.transactionNo}</span> },
    { key: 'unit', header: t('portal.unit'), value: (d) => d.propertyCode ?? `#${d.propertyId}` },
    { key: 'customer', header: t('agencyPortal.customer'), value: (d) => d.customerName ?? '–' },
    { key: 'status', header: t('col.statusLabel'), value: (d) => t(`sal.status.${d.status}`, { defaultValue: d.status }) },
    { key: 'since', header: t('agencyPortal.since'), cell: (d) => <span className="num whitespace-nowrap">{formatDate(d.statusChangedAt)}</span> },
  ];
  return (
    <>
      <PageHeader title={t('agencyPortal.deals')} />
      <Card padding="none">
        <DataTable caption={t('agencyPortal.deals')} columns={columns} rows={q.data ?? []} rowKey={(d) => d.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('agencyPortal.noDeals')} />
      </Card>
    </>
  );
}
