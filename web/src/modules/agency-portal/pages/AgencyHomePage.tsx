import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, KeyFigures, Loading, MobileCardList, PageHeader } from '../../../design-system';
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
  const anyExclusive = all.some((u) => u.isExclusive);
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
        { label: t('agencyPortal.kpiContracts'), value: formatNumber(contracts.data.filter((c) => c.inForce).length) },
        { label: t('agencyPortal.kpiUnits'), value: units.data ? formatNumber(all.length) : '…', emphasis: true },
        { label: t('agencyPortal.kpiAvailable'), value: units.data ? formatNumber(available) : '…',
          hint: all.length > 0 ? t('agencyPortal.kpiAvailableHint', { pct: `${((available / all.length) * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %` }) : undefined },
        { label: t('agencyPortal.kpiSold'), value: units.data ? formatNumber(taken) : '…' },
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
              <>
              <MobileCardList className="-mx-5" items={sortUnits(units.data, onlyAvailable).map((u) => ({
                key: `${u.propertyCode}-${u.contractNo}`, title: u.propertyCode, subtitle: u.isExclusive ? `${u.contractNo} · ${t('agencyPortal.exclusiveTag')}` : u.contractNo,
                trailing: unitPill(u),
              }))} />
              <table className="hidden md:table w-full text-sm">
                <thead><tr className="text-left text-ink-muted">
                  <th>{t('portal.unit')}</th><th>{t('col.statusLabel')}</th><th>{t('agencyPortal.contractNo')}</th>{anyExclusive && <th>{t('agencyPortal.exclusive')}</th>}
                </tr></thead>
                <tbody>
                  {sortUnits(units.data, onlyAvailable).map((u) => (
                    <tr key={u.propertyId} className="border-t border-line">
                      <td className="font-medium">{u.propertyCode}</td>
                      <td>{unitPill(u)}</td>
                      <td className="font-mono">{u.contractNo}</td>{anyExclusive && <td>{u.isExclusive && <TonePill tone="info">{t('agencyPortal.exclusiveTag')}</TonePill>}</td>}
                    </tr>
                  ))}
                </tbody>
              </table>
              </>
            )}
        </Card>
      </div>
    </>
  );
}
