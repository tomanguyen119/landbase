import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, KeyFigures, Loading, MobileCardList, PageHeader, cx } from '../../../design-system';
import { SalesStagePill, TonePill } from '../../../domain-ui/StatusPills';
import { formatDate, formatNumber } from '../../../platform/format';
import type { AgencyContract, AgencyUnit } from '../api';
import { sortUnits, useAgencyContracts, useAgencyUnits } from '../api';

/** Agency portal home (ADR-044): my distribution contracts and the units allocated to me with their sales status. Read only. */
export function AgencyHomePage() {
  const { t } = useTranslation();
  const contracts = useAgencyContracts();
  const units = useAgencyUnits();
  const [onlyAvailable, setOnlyAvailable] = useState(false);
  if (contracts.isPending) return <Loading />;
  if (contracts.isError) return <ErrorState error={contracts.error} onRetry={() => void contracts.refetch()} />;
  const all = units.data ?? [];
  const available = all.filter((u) => u.available).length;
  const taken = all.filter((u) => ['HOLD', 'BOOKED', 'DEPOSITED', 'CONTRACT_SIGNED'].includes(u.salesStatus)).length;
  const inForce = contracts.data.filter((c) => c.inForce);
  const lastEnd = inForce.map((c) => c.validTo).sort().at(-1);
  // the cart as tiles grouped by contract (one header per contract instead of the contract number on every row)
  const shown = sortUnits(all, onlyAvailable);
  const groups = [...new Set(all.map((u) => u.contractNo))].map((no) => ({ no, units: shown.filter((u) => u.contractNo === no), total: all.filter((u) => u.contractNo === no).length }));
  const unitPill = (u: AgencyUnit) => (
    <SalesStagePill status={t(`agencyPortal.salesStatus.${u.salesStatus}`, { defaultValue: '' }) ? u.salesStatus : ''}>
      {t(`agencyPortal.salesStatus.${u.salesStatus}`, { defaultValue: t('agencyPortal.notAvailable') })}</SalesStagePill>
  );
  const contractPill = (c: AgencyContract) => (c.inForce ? <TonePill tone="success">{t('agencyPortal.inForce')}</TonePill>
    : <TonePill>{t(`agy.status.${c.status}`, { defaultValue: c.status })}</TonePill>);
  return (
    <>
      <PageHeader title={t('agencyPortal.home')} />
      <KeyFigures items={[
        { label: t('agencyPortal.kpiContracts'), value: formatNumber(inForce.length),
          hint: lastEnd ? t('agencyPortal.kpiContractsHint', { date: formatDate(lastEnd) }) : undefined },
        { label: t('agencyPortal.kpiUnits'), value: units.data ? formatNumber(all.length) : '…', emphasis: true,
          hint: units.data ? t('agencyPortal.kpiUnitsHint', { count: groups.length }) : undefined },
        { label: t('agencyPortal.kpiAvailable'), value: units.data ? formatNumber(available) : '…',
          hint: all.length > 0 ? t('agencyPortal.kpiAvailableHint', { pct: `${((available / all.length) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %` }) : undefined },
        { label: t('agencyPortal.kpiSold'), value: units.data ? formatNumber(taken) : '…',
          hint: all.length > 0 ? t('agencyPortal.kpiAvailableHint', { pct: `${((taken / all.length) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %` }) : undefined },
      ]} />
      <div className="grid gap-4">
        <Card title={t('agencyPortal.contracts')}>
          {contracts.data.length === 0 ? <EmptyState>{t('agencyPortal.noContracts')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={contracts.data.map((c) => ({
              key: c.id, title: c.contractNo, subtitle: `${formatDate(c.validFrom)} – ${formatDate(c.validTo)}`,
              trailing: contractPill(c),
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('agencyPortal.contractNo')}</th><th>{t('agencyPortal.validity')}</th><th>{t('agencyPortal.maxHolds')}</th><th>{t('col.statusLabel')}</th>
              </tr></thead>
              <tbody>
                {contracts.data.map((c) => (
                  <tr key={c.id} className="border-t border-line">
                    <td className="font-mono">{c.contractNo}</td><td className="whitespace-nowrap">{formatDate(c.validFrom)} – {formatDate(c.validTo)}</td><td>{c.maxActiveHolds ?? '–'}</td>
                    <td>{contractPill(c)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </>
          )}
        </Card>
        <Card title={t('agencyPortal.units')} actions={(
          <label className="flex items-center gap-1 text-sm">
            <input type="checkbox" className="h-4 w-4 rounded" checked={onlyAvailable} onChange={(e) => setOnlyAvailable(e.target.checked)} />{t('agencyPortal.onlyAvailable')}
          </label>
        )}>
          <p className="mb-2 text-xs text-ink-muted">{t('agencyPortal.unitsHint')}</p>
          {units.isPending ? <Loading /> : units.isError ? <ErrorState error={units.error} /> : units.data.length === 0
            ? <EmptyState>{t('agencyPortal.noUnits')}</EmptyState> : (
              <div className="flex flex-col gap-5">
                {groups.filter((g) => g.units.length > 0).map((g) => (
                  <section key={g.no} aria-label={g.no}>
                    {groups.length > 1 && (
                      <h3 className="mb-2 flex items-baseline gap-2 text-sm font-semibold text-ink">
                        <span className="font-mono">{g.no}</span>
                        <span className="text-xs font-normal text-ink-muted">{t('agencyPortal.groupCount', { count: g.total })}</span>
                      </h3>
                    )}
                    <ul className="grid grid-cols-2 gap-2 sm:grid-cols-3 lg:grid-cols-5 xl:grid-cols-6">
                      {g.units.map((u) => (
                        <li key={u.propertyId} className={cx('flex min-w-0 flex-col gap-1.5 rounded-lg border border-line bg-surface px-3 py-2.5', !u.available && 'bg-surface-2/60')}>
                          <span className="flex items-center justify-between gap-1">
                            <span className="truncate text-sm font-medium tabular-nums text-ink">{u.propertyCode}</span>
                            {u.isExclusive && <span className="shrink-0 text-[11px] font-medium text-info-fg" title={t('agencyPortal.exclusive')}>{t('agencyPortal.exclusiveTag')}</span>}
                          </span>
                          <span>{unitPill(u)}</span>
                        </li>
                      ))}
                    </ul>
                  </section>
                ))}
              </div>
            )}
        </Card>
      </div>
    </>
  );
}
