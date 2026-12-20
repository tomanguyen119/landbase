import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, EmptyState, ErrorState, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { sortUnits, useAgencyContracts, useAgencyUnits } from '../api';

/** Agency portal home (ADR-044): my distribution contracts and the units allocated to me with their sales status. Read only. */
export function AgencyHomePage() {
  const { t } = useTranslation();
  const contracts = useAgencyContracts();
  const units = useAgencyUnits();
  const [onlyAvailable, setOnlyAvailable] = useState(false);
  if (contracts.isPending) return <Loading />;
  if (contracts.isError) return <ErrorState error={contracts.error} onRetry={() => void contracts.refetch()} />;
  return (
    <>
      <PageHeader title={t('agencyPortal.home')} />
      <div className="grid gap-4">
        <Card title={t('agencyPortal.contracts')}>
          {contracts.data.length === 0 ? <EmptyState>{t('agencyPortal.noContracts')}</EmptyState> : (
            <>
            <MobileCardList className="-mx-5 -my-3" items={contracts.data.map((c) => ({
              key: c.id, title: c.contractNo, subtitle: `${formatDate(c.validFrom)} – ${formatDate(c.validTo)}`,
              trailing: <span className="text-xs text-ink-muted">{c.inForce ? t('agencyPortal.inForce') : t(`agy.status.${c.status}`, { defaultValue: c.status })}</span>,
            }))} />
            <table className="hidden md:table w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th>{t('agencyPortal.contractNo')}</th><th>{t('agencyPortal.validity')}</th><th>{t('agencyPortal.maxHolds')}</th><th>{t('col.statusLabel')}</th>
              </tr></thead>
              <tbody>
                {contracts.data.map((c) => (
                  <tr key={c.id} className="border-t border-line">
                    <td className="font-mono">{c.contractNo}</td><td>{formatDate(c.validFrom)} – {formatDate(c.validTo)}</td><td>{c.maxActiveHolds ?? '–'}</td>
                    <td>{c.inForce ? t('agencyPortal.inForce') : t(`agy.status.${c.status}`, { defaultValue: c.status })}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </>
          )}
        </Card>
        <Card title={t('agencyPortal.units')} actions={(
          <label className="flex items-center gap-1 text-sm">
            <input type="checkbox" checked={onlyAvailable} onChange={(e) => setOnlyAvailable(e.target.checked)} />{t('agencyPortal.onlyAvailable')}
          </label>
        )}>
          <p className="mb-2 text-xs text-ink-muted">{t('agencyPortal.unitsHint')}</p>
          {units.isPending ? <Loading /> : units.isError ? <ErrorState error={units.error} /> : units.data.length === 0
            ? <EmptyState>{t('agencyPortal.noUnits')}</EmptyState> : (
              <>
              <MobileCardList className="-mx-5" items={sortUnits(units.data, onlyAvailable).map((u) => ({
                key: `${u.propertyCode}-${u.contractNo}`, title: u.propertyCode, subtitle: u.contractNo,
                trailing: <span className={u.available ? 'text-xs font-medium text-success-fg' : 'text-xs text-ink-muted'}>{t(`agencyPortal.salesStatus.${u.salesStatus}`, { defaultValue: t('agencyPortal.notAvailable') })}</span>,
              }))} />
              <table className="hidden md:table w-full text-sm">
                <thead><tr className="text-left text-ink-muted">
                  <th>{t('portal.unit')}</th><th>{t('col.statusLabel')}</th><th>{t('agencyPortal.contractNo')}</th><th>{t('agencyPortal.exclusive')}</th>
                </tr></thead>
                <tbody>
                  {sortUnits(units.data, onlyAvailable).map((u) => (
                    <tr key={u.propertyId} className="border-t border-line">
                      <td className="font-medium">{u.propertyCode}</td>
                      <td className={u.available ? 'text-success' : 'text-ink-muted'}>{t(`agencyPortal.salesStatus.${u.salesStatus}`, { defaultValue: t('agencyPortal.notAvailable') })}</td>
                      <td className="font-mono">{u.contractNo}</td><td>{u.isExclusive ? '✓' : ''}</td>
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
