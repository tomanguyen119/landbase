import { Maximize, Minimize, Minus, Plus, Scan } from 'lucide-react';
import { useCallback, useEffect, useState, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { IconButton } from '../../../design-system';

export const ZOOM_STEPS: readonly number[] = [50, 67, 80, 90, 100, 110, 125, 150, 175, 200];
const MIN = 50, MAX = 200;

/** Zoom level (percent) stepping through ZOOM_STEPS; fit returns to 100. */
export function useZoom(initial = 100) {
  const [zoom, setZoom] = useState(initial);
  const step = (dir: 1 | -1) => setZoom((z) => {
    const i = ZOOM_STEPS.findIndex((s) => s >= z);
    const at = i < 0 ? ZOOM_STEPS.length - 1 : i;
    return ZOOM_STEPS[Math.min(ZOOM_STEPS.length - 1, Math.max(0, (ZOOM_STEPS[at] === z ? at : dir > 0 ? at - 1 : at) + dir))] ?? z;
  });
  return { zoom, zoomIn: () => step(1), zoomOut: () => step(-1), fit: () => setZoom(100) };
}

/** Browser fullscreen for one element (no-op where the API is missing, e.g. jsdom). */
export function useFullscreen(ref: RefObject<HTMLElement | null>) {
  const [on, setOn] = useState(false);
  useEffect(() => {
    const sync = () => setOn(!!document.fullscreenElement && document.fullscreenElement === ref.current);
    document.addEventListener('fullscreenchange', sync);
    return () => document.removeEventListener('fullscreenchange', sync);
  }, [ref]);
  const toggle = useCallback(() => {
    if (document.fullscreenElement) void document.exitFullscreen?.();
    else void ref.current?.requestFullscreen?.();
  }, [ref]);
  return { fullscreen: on, toggle };
}

/** − 100 % + · fit · fullscreen, as on the floor plan and the building overview. */
export function ViewerControls({ zoom, zoomIn, zoomOut, fit, fullscreen, onFullscreen }: {
  zoom: number; zoomIn: () => void; zoomOut: () => void; fit?: () => void; fullscreen?: boolean; onFullscreen?: () => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="flex items-center gap-1">
      <div className="flex items-center rounded-lg border border-line bg-surface">
        <IconButton label={t('property.viewer.zoomOut')} icon={<Minus />} size="sm" onClick={zoomOut} disabled={zoom <= MIN} />
        <span className="num w-12 text-center text-caption font-medium text-ink" aria-live="polite">{zoom}%</span>
        <IconButton label={t('property.viewer.zoomIn')} icon={<Plus />} size="sm" onClick={zoomIn} disabled={zoom >= MAX} />
      </div>
      {fit && <IconButton label={t('property.viewer.fit')} icon={<Scan />} size="sm" onClick={fit} />}
      {onFullscreen && (
        <IconButton label={fullscreen ? t('property.viewer.exitFullscreen') : t('property.viewer.fullscreen')} icon={fullscreen ? <Minimize /> : <Maximize />}
          size="sm" onClick={onFullscreen} />
      )}
    </div>
  );
}
