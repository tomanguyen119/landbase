import { Loader2, LocateFixed, ShieldCheck } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system';
import { formatDegrees, formatDms } from '../geo/coords';
import { formatAccuracy, type MyLocation } from '../geo/locate';

/**
 * Floating "Vị trí của tôi" button over the map (44 px touch target). The browser is asked for the position only when it is pressed;
 * `active` marks that the position is shown.
 */
export function LocateControl({ onLocate, locating, active, disabled }: { onLocate: () => void; locating: boolean; active: boolean; disabled?: boolean }) {
  const { t } = useTranslation();
  const label = locating ? t('gis.locate.locating') : t('gis.locate.button');
  return (
    <button type="button" onClick={onLocate} disabled={disabled || locating} aria-label={label} title={label} aria-pressed={active} aria-busy={locating || undefined}
      data-testid="gis-locate"
      className={cx('pointer-events-auto inline-flex h-11 w-11 items-center justify-center rounded-full border border-line bg-surface/90 shadow-card backdrop-blur',
        'transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary disabled:cursor-not-allowed disabled:opacity-60',
        active ? 'text-primary' : 'text-ink-muted hover:text-ink')}>
      {locating ? <Loader2 className="h-5 w-5 motion-safe:animate-spin" aria-hidden /> : <LocateFixed className="h-5 w-5" aria-hidden />}
    </button>
  );
}

/** The position just read: coordinates (WGS 84, as the browser gives them), accuracy, time, and the privacy note. */
export function LocationPanel({ location, onHide }: { location: MyLocation; onHide: () => void }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-3 p-4 text-sm" data-testid="gis-location-panel">
      <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 tabular-nums">
        <dt className="text-ink-muted">{t('gis.status.lat')}</dt><dd>{formatDegrees(location.lat)} · {formatDms(location.lat, 'lat')}</dd>
        <dt className="text-ink-muted">{t('gis.status.lon')}</dt><dd>{formatDegrees(location.lon)} · {formatDms(location.lon, 'lon')}</dd>
        <dt className="text-ink-muted">{t('gis.locate.accuracy')}</dt><dd data-testid="gis-location-accuracy">{formatAccuracy(location.accuracy)}</dd>
        <dt className="text-ink-muted">{t('gis.locate.readAt')}</dt><dd>{new Date(location.timestamp).toLocaleTimeString('vi-VN')}</dd>
        <dt className="text-ink-muted">{t('gis.point.crs')}</dt><dd>WGS 84 (EPSG:4326)</dd>
      </dl>
      {location.accuracy > 100 && <p className="rounded-md bg-warning-soft p-2 text-xs text-warning-fg">{t('gis.locate.lowAccuracy')}</p>}
      <p className="flex items-start gap-1.5 rounded-md bg-info-soft p-2 text-xs text-info-fg">
        <ShieldCheck className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />{t('gis.locate.privacy')}
      </p>
      <p className="text-xs text-ink-muted">{t('gis.locate.disclaimer')}</p>
      <div>
        <button type="button" onClick={onHide}
          className="min-h-11 rounded-md border border-line-strong px-3 py-1.5 text-sm hover:bg-surface-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
          {t('gis.locate.hide')}
        </button>
      </div>
    </div>
  );
}
