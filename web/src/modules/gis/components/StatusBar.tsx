import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { formatDegrees, formatDms } from '../geo/coords';
import { metersPerPixel, scaleBar } from '../geo/scale';

/** Bottom bar (ADR-110): pointer position in WGS 84 longitude / latitude with an explicit CRS label, zoom and a scale bar. */
export function StatusBar({ pointer, center, zoom }: { pointer: [number, number] | null; center: [number, number] | null; zoom: number | null }) {
  const { t } = useTranslation();
  const [dms, setDms] = useState(false);
  const bar = center && zoom !== null ? scaleBar(metersPerPixel(center[1], zoom), 110) : null;
  const fmt = (v: number, axis: 'lat' | 'lon') => (dms ? formatDms(v, axis) : formatDegrees(v));
  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-1 border-t border-line bg-surface/90 px-3 py-1.5 text-xs text-ink-muted backdrop-blur" data-testid="gis-status">
      <span className="font-medium text-ink" title={t('gis.status.crsHint')}>WGS 84 (EPSG:4326)</span>
      <span className="tabular-nums" aria-live="off">
        {pointer ? <>{t('gis.status.lon')} <span className="text-ink">{fmt(pointer[0], 'lon')}</span> · {t('gis.status.lat')} <span className="text-ink">{fmt(pointer[1], 'lat')}</span></>
          : t('gis.status.noPointer')}
      </span>
      <button type="button" className="rounded px-1 underline-offset-2 hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
        aria-pressed={dms} onClick={() => setDms(!dms)}>{dms ? t('gis.status.showDecimal') : t('gis.status.showDms')}</button>
      {zoom !== null && <span className="tabular-nums">{t('gis.status.zoom', { zoom: zoom.toLocaleString('vi-VN', { maximumFractionDigits: 1 }) })}</span>}
      {bar && bar.px > 0 && (
        <span className="ml-auto flex items-center gap-2" aria-label={t('gis.status.scale', { label: bar.label })}>
          <span aria-hidden className="h-1.5 border-x-2 border-b-2 border-ink-muted" style={{ width: bar.px }} />
          <span className="tabular-nums">{bar.label}</span>
        </span>
      )}
    </div>
  );
}
