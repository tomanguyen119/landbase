import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Card, DataTable, EmptyState, ErrorState, Loading, PageHeader, Switch, type DataColumn } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { type AgencyContract, type AgencyUnit, sortUnits, useAgencyContracts, useAgencyUnits } from '../api';

/** Agency portal home (ADR-044): my distribution contracts and the units allocated to me with their sales status. Read only. */
export function AgencyHomePage() {
  const { t } = useTranslation();
  const contracts = useAgencyContracts();
  const units = useAgencyUnits();
  const [onlyAvailable, setOnlyAvailable] = useState(false);
  if (contracts.isPending) return <Loading />;
  if (contracts.isError) return <ErrorState error={contracts.error} onRetry={() => void contracts.refetch()} />;
  const contractCols: DataColumn<AgencyContract>[] = [
    { key: 'no', header: t('agencyPortal.contractNo'), cell: (c) => <span className="font-mono">{c.contractNo}</span> },
    { key: 'validity', header: t('agencyPortal.validity'), cell: (c) => <span className="num whitespace-nowrap">{formatDate(c.validFrom)} – {formatDate(c.validTo)}</span> },
    { key: 'holds', header: t('agencyPortal.maxHolds'), numeric: true, cell: (c) => c.maxActiveHolds ?? '–' },
    { key: 'status', header: t('col.statusLabel'), cell: (c) => c.inForce
      ? <Badge tone="success">{t('agencyPortal.inForce')}</Badge> : <Badge>{t(`agy.status.${c.status}`, { defaultValue: c.status })}</Badge> },
  ];
  const unitCols: DataColumn<AgencyUnit>[] = [
    { key: 'unit', header: t('portal.unit'), cell: (u) => <span className="font-medium">{u.propertyCode}</span> },
    { key: 'status', header: t('col.statusLabel'), cell: (u) => (
      <Badge tone={u.available ? 'success' : 'neutral'}>{t(`agencyPortal.salesStatus.${u.salesStatus}`, { defaultValue: t('agencyPortal.notAvailable') })}</Badge>
    ) },
    { key: 'contract', header: t('agencyPortal.contractNo'), cell: (u) => <span className="font-mono">{u.contractNo}</span> },
    { key: 'exclusive', header: t('agencyPortal.exclusive'), align: 'center', cell: (u) => (u.isExclusive ? '✓' : '') },
  ];
  return (
    <>
      <PageHeader title={t('agencyPortal.home')} />
      <div className="grid gap-4">
        <Card title={t('agencyPortal.contracts')} padding="none">
          {contracts.data.length === 0 ? <EmptyState size="sm">{t('agencyPortal.noContracts')}</EmptyState>
            : <DataTable caption={t('agencyPortal.contracts')} columns={contractCols} rows={contracts.data} rowKey={(c) => c.id} />}
        </Card>
        <Card title={t('agencyPortal.units')} description={t('agencyPortal.unitsHint')} padding="none"
          actions={<Switch size="sm" label={t('agencyPortal.onlyAvailable')} checked={onlyAvailable} onChange={setOnlyAvailable} />}>
          <DataTable caption={t('agencyPortal.units')} columns={unitCols} rows={units.data ? sortUnits(units.data, onlyAvailable) : []} rowKey={(u) => u.propertyId}
            loading={units.isPending} error={units.isError ? units.error : undefined} empty={t('agencyPortal.noUnits')} />
        </Card>
      </div>
    </>
  );
}
