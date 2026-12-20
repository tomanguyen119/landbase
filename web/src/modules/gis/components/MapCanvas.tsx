import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Loading } from '../../../design-system';
import { useTheme } from '../../../platform/theme';
import type { Basemap, MapView } from '../data/mapConfig';
import { createMapEngine, hasWebGl, type MapEngine } from '../engine';
import { readMapTheme } from '../engine/theme';

/**
 * Hosts the map engine (ADR-110): created once on mount, destroyed on unmount (frees the WebGL context and workers). The basemap and the
 * colour theme are pushed into the live engine instead of re-creating it.
 */
export function MapCanvas({ initialView, basemap, onReady }: { initialView: MapView; basemap: Basemap | null; onReady: (e: MapEngine | null) => void }) {
  const { t } = useTranslation();
  const ref = useRef<HTMLDivElement>(null);
  const engineRef = useRef<MapEngine | null>(null);
  const [state, setState] = useState<'loading' | 'ready' | 'nowebgl' | 'error'>(() => (hasWebGl() ? 'loading' : 'nowebgl'));
  const mode = useTheme((s) => s.mode);

  useEffect(() => {
    if (state === 'nowebgl' || !ref.current) return;
    let disposed = false;
    createMapEngine(ref.current, { initialView, basemap, theme: readMapTheme(), ariaLabel: t('gis.canvasLabel') })
      .then((e) => {
        if (disposed) return e.destroy();
        engineRef.current = e;
        setState('ready');
        onReady(e);
      })
      .catch(() => !disposed && setState('error'));
    return () => {
      disposed = true;
      engineRef.current?.destroy();
      engineRef.current = null;
      onReady(null);
    };
    // Created once; later changes go through the engine API below.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => { engineRef.current?.setBasemap(basemap); }, [basemap]);
  // The theme class is toggled on <html> before this effect runs, so the CSS variables already hold the new mode's colours.
  useEffect(() => { engineRef.current?.setTheme(readMapTheme()); }, [mode]);

  return (
    <div className="relative h-full w-full">
      {/* maplibre-gl.css sets .maplibregl-map { position: relative } on the container; keep it inside an absolute wrapper and size it with h-full. */}
      <div className="absolute inset-0"><div ref={ref} className="h-full w-full" data-testid="gis-map" /></div>
      {state === 'loading' && <div className="absolute inset-0 flex items-center justify-center"><Loading label={t('gis.loadingMap')} /></div>}
      {(state === 'nowebgl' || state === 'error') && (
        <div role="alert" className="absolute inset-0 flex items-center justify-center p-6 text-center text-sm text-ink-muted">
          {t(state === 'nowebgl' ? 'gis.noWebgl' : 'gis.mapError')}
        </div>
      )}
    </div>
  );
}
