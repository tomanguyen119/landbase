import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Badge as DsBadge, Card, DataTable, PageHeader, type DataColumn } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { type VendorOrder, useVendorOrders } from '../api';
import { Badge } from './shared';

/** Purchase orders the developer has issued to my company (ADR-046) with my answer (ADR-075); open one to confirm / decline or invoice it. */
export function VendorOrdersPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const q = useVendorOrders();
  const columns: DataColumn<VendorOrder>[] = [
    { key: 'no', header: t('vendorPortal.orderNo'), cell: (o) => <Link className="font-mono text-primary hover:underline" to={`/vendor/orders/${o.id}`}>{o.orderNo}</Link> },
    { key: 'date', header: t('vendorPortal.orderDate'), cell: (o) => <span className="num whitespace-nowrap">{formatDate(o.orderDate)}</span> },
    { key: 'expected', header: t('vendorPortal.expectedDate'), cell: (o) => <span className="num whitespace-nowrap">{formatDate(o.expectedDate)}</span> },
    { key: 'total', header: t('vendorPortal.total'), numeric: true, cell: (o) => formatVnd(o.totalAmount) },
    { key: 'status', header: t('pur.statusLabel'), value: (o) => t(`pur.status.${o.status}`, { defaultValue: o.status }) },
    { key: 'response', header: t('vendorPortal.response'), cell: (o) => (o.vendorResponse
      ? <Badge code={o.vendorResponse} label={t(`vendorPortal.responseStatus.${o.vendorResponse}`)} />
      : o.status === 'ISSUED' ? <DsBadge tone="warning" dot>{t('vendorPortal.awaitingResponse')}</DsBadge> : '—') },
  ];
  return (
    <>
      <PageHeader title={t('vendorPortal.orders')} />
      <Card padding="none">
        <DataTable caption={t('vendorPortal.orders')} columns={columns} rows={q.data ?? []} rowKey={(o) => o.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('vendorPortal.noOrders')}
          onRowClick={(o) => void navigate(`/vendor/orders/${o.id}`)} rowLabel={(o) => o.orderNo} />
      </Card>
    </>
  );
}
