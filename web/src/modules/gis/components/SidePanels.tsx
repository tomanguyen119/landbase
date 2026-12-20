import { ChevronRight, Info, X } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ErrorState, Loading } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { useParcelSearch } from '../data/parcelApi';
import { formatDegrees, formatDms } from '../geo/coords';
import { formatAreaM2, formatDistance } from '../geo/measure';
import type { Hit } from '../engine/types';
import type { Measurement, Tool } from '../state/sketch';
import { CoordinateInput } from './CoordinateInput';

/** Right-hand information panel (ADR-110): non-modal, the map stays usable; Escape or the close button closes it. */
export function InfoPanel({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const { t } = useTranslation();
  return (
    <aside aria-label={title} className="flex h-full min-h-0 flex-col bg-surface" data-testid="gis-info-panel"
      onKeyDown={(e) => { if (e.key === 'Escape') onClose(); }}>
      <div className="flex items-center gap-2 border-b border-line px-4 py-2.5">
        <h2 className="min-w-0 flex-1 truncate text-sm font-semibold">{title}</h2>
        <button type="button" className="rounded p-1 text-ink-muted hover:bg-surface-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
          aria-label={t('gis.panel.close')} onClick={onClose}><X className="h-4 w-4" aria-hidden /></button>
      </div>
      <div className="min-h-0 flex-1 overflow-y-auto">{children}</div>
    </aside>
  );
}

/** Parcel register search – works today, without geometry. */
export function SearchResults({ q, onOpen, onCoordinates }: { q: string; onOpen: (id: number) => void; onCoordinates: (lon: number, lat: number) => void }) {
  const { t } = useTranslation();
  const can = useCan('land.parcel.view');
  const s = useParcelSearch(q);
  return (
    <div className="flex flex-col gap-4 p-4 text-sm">
      <section aria-labelledby="gis-search-parcels">
        <h3 id="gis-search-parcels" className="mb-2 text-xs font-semibold uppercase tracking-wide text-ink-muted">{t('gis.search.parcels')}</h3>
        {!can ? <p className="text-ink-muted">{t('gis.search.noPermission')}</p>
          : q.trim().length < 2 ? <p className="text-ink-muted">{t('gis.search.tooShort')}</p>
            : s.isPending ? <Loading /> : s.isError ? <ErrorState error={s.error} onRetry={() => void s.refetch()} />
              : s.data.length === 0 ? <p className="text-ink-muted">{t('gis.search.none', { q })}</p> : (
                <ul className="flex flex-col divide-y divide-line">
                  {s.data.slice(0, 50).map((p) => (
                    <li key={p.id}>
                      <button type="button" onClick={() => onOpen(p.id)}
                        className="flex w-full items-center gap-2 py-2 text-left hover:bg-surface-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
                        <span className="min-w-0 flex-1">
                          <span className="block font-mono text-xs text-ink-muted">{p.parcelCode}</span>
                          <span className="block truncate">{p.parcelName}</span>
                          <span className="block truncate text-xs text-ink-muted">{[p.address, p.ward, p.province].filter(Boolean).join(', ')}</span>
                        </span>
                        <span className="text-xs tabular-nums text-ink-muted">{formatAreaM2(p.areaM2)}</span>
                        <ChevronRight className="h-4 w-4 text-ink-subtle" aria-hidden />
                      </button>
                    </li>
                  ))}
                </ul>
              )}
        {s.data && s.data.length > 50 && <p className="mt-1 text-xs text-ink-muted">{t('gis.search.more', { count: s.data.length - 50 })}</p>}
        <p className="mt-2 text-xs text-ink-subtle">{t('gis.search.addressNote')}</p>
      </section>
      <section aria-labelledby="gis-search-coords">
        <h3 id="gis-search-coords" className="mb-2 text-xs font-semibold uppercase tracking-wide text-ink-muted">{t('gis.search.coordinates')}</h3>
        <CoordinateInput onSubmit={onCoordinates} />
      </section>
    </div>
  );
}

export function PointPanel({ lon, lat }: { lon: number; lat: number }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-2 p-4 text-sm">
      <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 tabular-nums">
        <dt className="text-ink-muted">{t('gis.status.lat')}</dt><dd>{formatDegrees(lat)} · {formatDms(lat, 'lat')}</dd>
        <dt className="text-ink-muted">{t('gis.status.lon')}</dt><dd>{formatDegrees(lon)} · {formatDms(lon, 'lon')}</dd>
        <dt className="text-ink-muted">{t('gis.point.crs')}</dt><dd>WGS 84 (EPSG:4326)</dd>
      </dl>
      <p className="text-xs text-ink-muted">{t('gis.point.note')}</p>
    </div>
  );
}

/** Live measurement / drawing result. Nothing drawn is saved. */
export function MeasurePanel({ tool, result, finished, inside, onFinish, onUndo, onClear }: {
  tool: Tool; result: Measurement | null; finished: boolean; inside: number | null; onFinish: () => void; onUndo: () => void; onClear: () => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-3 p-4 text-sm">
      <p className="text-xs text-ink-muted">{t(`gis.measure.help.${tool === 'measureDistance' ? 'distance' : 'area'}`)}</p>
      {result === null ? <p className="text-ink-muted">{t('gis.measure.empty')}</p> : result.kind === 'distance' ? (
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
          <dt className="text-ink-muted">{t('gis.measure.length')}</dt><dd className="text-lg font-semibold tabular-nums" data-testid="gis-measure-value">{formatDistance(result.meters)}</dd>
          <dt className="text-ink-muted">{t('gis.measure.segments')}</dt><dd className="tabular-nums">{result.segments}</dd>
        </dl>
      ) : (
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
          <dt className="text-ink-muted">{t('gis.measure.area')}</dt><dd className="text-lg font-semibold tabular-nums" data-testid="gis-measure-value">{formatAreaM2(result.squareMeters)}</dd>
          <dt className="text-ink-muted">{t('gis.measure.areaM2')}</dt><dd className="tabular-nums">{Math.round(result.squareMeters).toLocaleString('vi-VN')} m²</dd>
          <dt className="text-ink-muted">{t('gis.measure.perimeter')}</dt><dd className="tabular-nums">{formatDistance(result.perimeter)}</dd>
        </dl>
      )}
      {tool === 'drawPolygon' && finished && inside !== null && <p>{t('gis.measure.inside', { count: inside })}</p>}
      <div className="flex flex-wrap gap-2">
        {!finished && <button type="button" className="rounded-md bg-primary px-3 py-1.5 text-sm font-medium text-white dark:text-navy" onClick={onFinish}>{t('gis.measure.finish')}</button>}
        <button type="button" className="rounded-md border border-line-strong px-3 py-1.5 text-sm" onClick={onUndo}>{t('gis.measure.undo')}</button>
        <button type="button" className="rounded-md border border-line-strong px-3 py-1.5 text-sm" onClick={onClear}>{t('gis.measure.clear')}</button>
      </div>
      <p className="flex items-start gap-1.5 rounded-md bg-info-soft p-2 text-xs text-info-fg">
        <Info className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />{t('gis.measure.disclaimer')}
      </p>
    </div>
  );
}

/** Features picked on the map that have no dedicated panel: their raw properties, labelled as source data. */
export function FeaturesPanel({ hits }: { hits: Hit[] }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-3 p-4 text-sm">
      {hits.map((h) => (
        <section key={`${h.sourceId}:${h.id}`} className="rounded-md border border-line p-2">
          <p className="text-xs text-ink-muted">{t('gis.features.source', { source: h.sourceId, id: String(h.id) })}</p>
          <dl className="mt-1 grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5 text-xs">
            {Object.entries(h.properties).slice(0, 30).map(([k, v]) => (
              <div key={k} className="contents"><dt className="font-mono text-ink-muted">{k}</dt><dd className="break-words">{String(v)}</dd></div>
            ))}
          </dl>
        </section>
      ))}
    </div>
  );
}
