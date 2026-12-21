import { Compass, DoorOpen, Eye, History, Layers, ScrollText, X } from 'lucide-react';
import { type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ButtonLink, ErrorState, IconButton, Skeleton } from '../../../design-system';
import { LcFloorPlan } from '../../../design-system/icons';
import { PropertyStatusStrip, statusOf } from '../../../domain-ui/PropertyStatusStrip';
import { useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatDateTime, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { Slot } from '../../../platform/extensions/slots';
import { useActivePrice, useProperty, usePropertyTypeName, useStatusHistory } from '../api';
import { roomsLabel } from './model';

/**
 * Detail of the unit picked on the board (ui 2026-12), beside the floor plan / list: code and status, building and floor, rooms, both areas,
 * the active price (total, before VAT and per m² before VAT – only with prop.pricelist.view), door and view, every status dimension, then
 * "Xem chi tiết" and "Giữ chỗ" (only for an AVAILABLE unit and a user who may hold; the server still checks availability). A deposit is taken on
 * the transaction that follows a hold, so it is not offered here.
 */
export function UnitPanel({ id, dimension, building, project, wing, projectId, onClose, className }: {
  id: number; dimension: string; building?: string; project?: string; wing?: string; projectId?: number; onClose: () => void; className?: string;
}) {
  const { t } = useTranslation();
  const typeName = usePropertyTypeName();
  const q = useProperty(id);
  const canSeePrice = useCan('prop.pricelist.view');
  const price = useActivePrice(id, canSeePrice);
  const history = useStatusHistory(id);
  const catalog = useStatusCatalog();
  const dimName = (d: string) => catalog.data?.dimensions.find((x) => x.code === d)?.name ?? d;
  const p = q.data;
  const fact = (icon: ReactNode, label: string, value: ReactNode) => (
    <div className="flex items-center gap-2.5 py-2 text-sm">
      <span aria-hidden className="text-ink-subtle [&>svg]:h-4 [&>svg]:w-4">{icon}</span>
      <dt className="text-ink-muted">{label}</dt>
      <dd className="ml-auto text-right font-medium text-ink">{value}</dd>
    </div>
  );
  return (
    <aside aria-label={p?.propertyCode ?? t('property.detail')} className={`flex flex-col gap-4 rounded-xl border border-line bg-surface p-4 shadow-card ${className ?? ''}`}>
      <div className="flex items-start gap-2">
        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-center gap-2">
            <h2 className="num font-display text-xl font-semibold tracking-tight text-ink">{p?.propertyCode ?? '…'}</h2>
            {p && <StatusBadge dimension={dimension} code={statusOf(p.statuses, dimension)} />}
          </div>
          {p && (
            <p className="mt-0.5 text-caption text-ink-muted">
              {[project, building, p.floorNo ? `${t('property.floor')} ${p.floorNo}` : '', wing].filter(Boolean).join(' · ')}
            </p>
          )}
        </div>
        <IconButton label={t('app.close')} icon={<X />} size="sm" onClick={onClose} />
      </div>
      {q.isPending ? <Skeleton lines={6} /> : q.isError ? <ErrorState error={q.error} /> : p && (
        <>
          <div className="flex items-center gap-3 rounded-lg bg-surface-2/70 p-3">
            <span aria-hidden className="flex h-12 w-12 shrink-0 items-center justify-center rounded-lg bg-primary-soft text-primary [&>svg]:h-6 [&>svg]:w-6"><LcFloorPlan /></span>
            <div className="min-w-0 text-sm">
              <div className="font-semibold text-ink">{typeName(p.propertyTypeCode)}{roomsLabel(p) ? ` · ${roomsLabel(p)}` : ''}</div>
              <dl className="num mt-0.5 grid grid-cols-[auto_auto] gap-x-3 text-caption">
                <dt className="text-ink-muted">{t('property.grossArea')}</dt><dd className="text-right font-medium text-ink">{formatArea(p.grossAreaM2)}</dd>
                <dt className="text-ink-muted">{t('property.netArea')}</dt><dd className="text-right font-medium text-ink">{formatArea(p.netAreaM2)}</dd>
              </dl>
            </div>
          </div>
          {canSeePrice && (
            <div className="rounded-lg border border-line px-3 py-2.5">
              {price.isPending ? <Skeleton lines={2} /> : price.data ? (
                <>
                  <div className="flex items-baseline justify-between gap-2">
                    <span className="text-caption font-medium text-ink-muted">{t('price.totalPrice')}</span>
                    <span className="num font-display text-2xl font-semibold tracking-tight text-primary">{formatVnd(price.data.totalPrice)}</span>
                  </div>
                  <div className="num mt-1 flex justify-between text-caption text-ink-muted">
                    <span>{t('price.priceExVat')}</span><span className="text-ink">{formatVnd(price.data.priceExVat)}</span>
                  </div>
                  {price.data.unitPriceExVat !== null && (
                    <div className="num flex justify-between text-caption text-ink-muted">
                      <span>{t('price.unitPriceExVat')}</span>
                      <span className="text-ink">{t('property.panel.perM2', { value: formatNumber(Math.round(price.data.unitPriceExVat / 1e5) / 10) })}</span>
                    </div>
                  )}
                  <div className="mt-1 text-footnote text-ink-subtle">{t('property.panel.priceSource', { code: price.data.priceListCode, v: price.data.versionNo })}</div>
                </>
              ) : <p className="text-caption text-ink-muted">{t('property.panel.noPrice')}</p>}
            </div>
          )}
          <dl className="divide-y divide-line">
            {fact(<DoorOpen />, t('property.direction'), p.direction ? t(`property.directions.${p.direction}`, { defaultValue: p.direction }) : '—')}
            {fact(<Eye />, t('property.viewDescription'), p.viewDescription ?? '—')}
            {fact(<Compass />, t('property.panel.unitNo'), p.unitNo ?? '—')}
            {wing && fact(<Layers />, t('property.panel.wing'), wing)}
            {fact(<ScrollText />, t('property.panel.policy'),
              <ButtonLink variant="ghost" to={projectId ? `/app/sales-policies?projectId=${projectId}` : '/app/sales-policies'}>{t('property.panel.policyLink')}</ButtonLink>)}
          </dl>
          {p.lockReason && <div className="rounded-md border border-line bg-surface-2 p-2 text-caption"><span className="font-medium">{t('property.lockReason')}:</span> {p.lockReason}</div>}
          <PropertyStatusStrip statuses={p.statuses} compact />
          <section aria-label={t('property.panel.history')} className="flex flex-col gap-1.5">
            <h3 className="flex items-center gap-1.5 text-caption font-semibold uppercase tracking-wide text-ink-muted"><History className="h-3.5 w-3.5" aria-hidden />{t('property.panel.history')}</h3>
            {history.isPending ? <Skeleton lines={2} /> : history.isError ? <p className="text-caption text-ink-muted">{t('property.panel.historyError')}</p>
              : !history.data?.length ? <p className="text-caption text-ink-muted">{t('property.panel.noHistory')}</p> : (
                <ol className="flex flex-col gap-1 border-l border-line pl-3">
                  {history.data.slice(0, 5).map((h) => (
                    <li key={h.id} className="text-caption">
                      <span className="font-medium text-ink">{dimName(h.dimension)}: </span>
                      <StatusBadge dimension={h.dimension} code={h.fromStatus} compact /> → <StatusBadge dimension={h.dimension} code={h.toStatus} compact />
                      <div className="num text-footnote text-ink-subtle">{formatDateTime(h.effectiveAt)}{h.reason ? ` · ${h.reason}` : ''}</div>
                    </li>
                  ))}
                </ol>
              )}
          </section>
          <div className="mt-auto flex flex-col gap-2">
            <ButtonLink variant="primary" to={`/app/properties/${id}`} className="w-full justify-center">{t('property.openDetail')}</ButtonLink>
            <Slot name="property.unit.actions" props={{ propertyId: id, propertyCode: p.propertyCode, salesStatus: p.statuses.sales }} />
          </div>
        </>
      )}
    </aside>
  );
}
