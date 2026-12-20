import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../../../design-system';
import { parseAngle, type AngleResult } from '../geo/coords';

/**
 * Coordinate input (ADR-110): latitude and longitude in WGS 84 degrees, decimal (21,0285) or D°M'S" (21°01'42,6"N). Values are checked for
 * format and range; projected coordinates such as VN-2000 metres are refused, not converted.
 */
export function CoordinateInput({ onSubmit }: { onSubmit: (lon: number, lat: number) => void }) {
  const { t } = useTranslation();
  const id = useId();
  const [lat, setLat] = useState('');
  const [lon, setLon] = useState('');
  const [touched, setTouched] = useState(false);
  const pLat = parseAngle(lat, 'lat');
  const pLon = parseAngle(lon, 'lon');
  const err = (r: AngleResult) => (!touched || r.ok ? null : t(`gis.coords.errors.${r.error}`));
  const latErr = err(pLat);
  const lonErr = err(pLon);
  return (
    <form className="flex flex-col gap-2 text-sm" noValidate onSubmit={(e) => {
      e.preventDefault();
      setTouched(true);
      if (pLat.ok && pLon.ok) onSubmit(pLon.value, pLat.value);
    }}>
      <p className="text-xs text-ink-muted">{t('gis.coords.hint')}</p>
      {([['lat', lat, setLat, latErr], ['lon', lon, setLon, lonErr]] as const).map(([axis, value, set, error]) => (
        <label key={axis} className="flex flex-col gap-1">
          <span className="text-xs font-medium">{t(`gis.coords.${axis}`)}</span>
          <input className="rounded-md border border-line-strong bg-surface px-2 py-1 font-mono tabular-nums focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
            value={value} onChange={(e) => set(e.target.value)} placeholder={t(`gis.coords.${axis}Placeholder`)} inputMode="text"
            aria-invalid={!!error} aria-describedby={error ? `${id}-${axis}` : undefined} />
          {error && <span id={`${id}-${axis}`} className="text-xs text-danger-fg">{error}</span>}
        </label>
      ))}
      <Button type="submit" variant="primary">{t('gis.coords.go')}</Button>
    </form>
  );
}
