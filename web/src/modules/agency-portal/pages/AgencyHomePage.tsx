import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Card, DataTable, EmptyState, ErrorState, KeyFigures, Loading, MobileCardList, PageHeader, Switch, cx, type DataColumn,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { SalesStagePill, TonePill } from '../../../domain-ui/StatusPills';
import { formatDate, formatNumber } from '../../../platform/format';
import { type AgencyContract, type AgencyUnit, sortUnits, useAgencyContracts, useAgencyUnits } from '../api';

const pct = (part: number, whole: number) => `${((part / whole) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %`;

/** Agency portal home (ADR-044): my distribution contracts and the units allocated to me with their sales status. Read only. */
export function AgencyHomePage() {
  const { t } = useTranslation();
  const contracts = useAgencyContracts();
  const units = useAgencyUnits();
  const [onlyAvailable, setOnlyAvailable] = useState(false);
  // phones: contracts as cards and the cart as tiles grouped by contract (ui-polish 2026-12); DataTable from md up
  const narrow = useMediaQuery('(max-width: 767px)');
  if (contracts.isPending) return <Loading />;
  if (contracts.isError) return <ErrorState error={contracts.error} onRetry={() => void contracts.refetch()} />;
  const all = units.data ?? [];
  const available = all.filter((u) => u.available).length;
  const taken = all.filter((u) => ['HOLD', 'BOOKED', 'DEPOSITED', 'CONTRACT_SIGNED'].includes(u.salesStatus)).length;
  const inForce = contracts.data.filter((c) => c.inForce);
  const lastEnd = inForce.map((c) => c.validTo).sort().at(-1);
  const shown = sortUnits(all, onlyAvailable);
  const groups = [...new Set(all.map((u) => u.contractNo))]
    .map((no) => ({ no, units: shown.filter((u) => u.contractNo === no), total: all.filter((u) => u.contractNo === no).length }));
  const unitPill = (u: AgencyUnit) => (
    <SalesStagePill status={t(`agencyPortal.salesStatus.${u.salesStatus}`, { defaultValue: '' }) ? u.salesStatus : ''}>
      {t(`agencyPortal.salesStatus.${u.salesStatus}`, { defaultValue: t('agencyPortal.notAvailable') })}</SalesStagePill>
  );
  const contractPill = (c: AgencyContract) => (c.inForce ? <TonePill tone="success">{t('agencyPortal.inForce')}</TonePill>
    : <TonePill>{t(`agy.status.${c.status}`, { defaultValue: c.status })}</TonePill>);
  const contractCols: DataColumn<AgencyContract>[] = [
    { key: 'no', header: t('agencyPortal.contractNo'), cell: (c) => <span className="font-mono">{c.contractNo}</span> },
    { key: 'validity', header: t('agencyPortal.validity'), cell: (c) => <span className="num whitespace-nowrap">{formatDate(c.validFrom)} – {formatDate(c.validTo)}</span> },
    { key: 'holds', header: t('agencyPortal.maxHolds'), numeric: true, cell: (c) => c.maxActiveHolds ?? '–' },
    { key: 'status', header: t('col.statusLabel'), cell: contractPill },
  ];
  const unitCols: DataColumn<AgencyUnit>[] = [
    { key: 'unit', header: t('portal.unit'), cell: (u) => <span className="num font-medium">{u.propertyCode}</span> },
    { key: 'status', header: t('col.statusLabel'), cell: unitPill },
    { key: 'contract', header: t('agencyPortal.contractNo'), cell: (u) => <span className="font-mono">{u.contractNo}</span> },
    { key: 'exclusive', header: t('agencyPortal.exclusive'), align: 'center', cell: (u) => (u.isExclusive ? '✓' : '') },
  ];
  return (
    <>
      <PageHeader title={t('agencyPortal.home')} />
      <KeyFigures items={[
        { label: t('agencyPortal.kpiContracts'), value: formatNumber(inForce.length),
          hint: lastEnd ? t('agencyPortal.kpiContractsHint', { date: formatDate(lastEnd) }) : undefined },
        { label: t('agencyPortal.kpiUnits'), value: units.data ? formatNumber(all.length) : '…', emphasis: true,
          hint: units.data ? t('agencyPortal.kpiUnitsHint', { count: groups.length }) : undefined },
        { label: t('agencyPortal.kpiAvailable'), value: units.data ? formatNumber(available) : '…',
          hint: all.length > 0 ? t('agencyPortal.kpiAvailableHint', { pct: pct(available, all.length) }) : undefined },
        { label: t('agencyPortal.kpiSold'), value: units.data ? formatNumber(taken) : '…',
          hint: all.length > 0 ? t('agencyPortal.kpiAvailableHint', { pct: pct(taken, all.length) }) : undefined },
      ]} />
      <div className="grid gap-4">
        <Card title={t('agencyPortal.contracts')} padding="none">
          {contracts.data.length === 0 ? <EmptyState size="sm">{t('agencyPortal.noContracts')}</EmptyState>
            : narrow ? (
              <MobileCardList items={contracts.data.map((c) => ({
                key: c.id, title: c.contractNo, subtitle: `${formatDate(c.validFrom)} – ${formatDate(c.validTo)}`, trailing: contractPill(c),
              }))} />
            ) : <DataTable caption={t('agencyPortal.contracts')} columns={contractCols} rows={contracts.data} rowKey={(c) => c.id} />}
        </Card>
        <Card title={t('agencyPortal.units')} description={t('agencyPortal.unitsHint')} padding="none"
          actions={<Switch size="sm" label={t('agencyPortal.onlyAvailable')} checked={onlyAvailable} onChange={setOnlyAvailable} />}>
          {narrow ? (
            units.isPending ? <Loading /> : units.isError ? <div className="p-4"><ErrorState error={units.error} /></div>
              : units.data.length === 0 ? <EmptyState size="sm">{t('agencyPortal.noUnits')}</EmptyState> : (
                // the cart as tiles grouped by contract (one header per contract instead of the contract number on every row)
                <div className="flex flex-col gap-5 p-4">
                  {groups.filter((g) => g.units.length > 0).map((g) => (
                    <section key={g.no} aria-label={g.no}>
                      {groups.length > 1 && (
                        <h3 className="mb-2 flex items-baseline gap-2 text-sm font-semibold text-ink">
                          <span className="font-mono">{g.no}</span>
                          <span className="text-xs font-normal text-ink-muted">{t('agencyPortal.groupCount', { count: g.total })}</span>
                        </h3>
                      )}
                      <ul className="grid grid-cols-2 gap-2 sm:grid-cols-3">
                        {g.units.map((u) => (
                          <li key={u.propertyId} className={cx('flex min-w-0 flex-col gap-1.5 rounded-lg border border-line bg-surface px-3 py-2.5', !u.available && 'bg-surface-2/60')}>
                            <span className="flex items-center justify-between gap-1">
                              <span className="num truncate text-sm font-medium text-ink">{u.propertyCode}</span>
                              {u.isExclusive && <span className="shrink-0 text-caption font-medium text-info-fg" title={t('agencyPortal.exclusive')}>{t('agencyPortal.exclusiveTag')}</span>}
                            </span>
                            <span>{unitPill(u)}</span>
                          </li>
                        ))}
                      </ul>
                    </section>
                  ))}
                </div>
              )
          ) : (
            <DataTable caption={t('agencyPortal.units')} columns={unitCols} rows={shown} rowKey={(u) => u.propertyId}
              loading={units.isPending} error={units.isError ? units.error : undefined} empty={t('agencyPortal.noUnits')} />
          )}
        </Card>
      </div>
    </>
  );
}
