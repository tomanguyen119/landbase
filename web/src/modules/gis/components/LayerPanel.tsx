import { Layers, MapPinOff } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system';
import type { Basemap } from '../data/mapConfig';
import type { SourceLoad } from '../data/loader';
import type { LayerGroup, SpatialSource } from '../data/types';

type Props = {
  groups: { group: LayerGroup; sources: SpatialSource[] }[];
  visible: Record<string, boolean>;
  onToggle: (sourceId: string, visible: boolean) => void;
  loads: Record<string, SourceLoad | undefined>;
  loading: boolean;
  basemaps: Basemap[];
  basemapId: string | null;
  onBasemap: (id: string | null) => void;
  configProblems: number;
};

/**
 * Layer control (ADR-110): only layers backed by a registered spatial source AND permitted to the user. With none, an honest empty state –
 * no sample layers are ever shown.
 */
export function LayerPanel({ groups, visible, onToggle, loads, loading, basemaps, basemapId, onBasemap, configProblems }: Props) {
  const { t } = useTranslation();
  return (
    <div className="flex h-full flex-col gap-4 overflow-y-auto p-3 text-sm">
      <section aria-labelledby="gis-basemap-title">
        <h2 id="gis-basemap-title" className="mb-2 text-xs font-semibold uppercase tracking-wide text-ink-muted">{t('gis.basemap.title')}</h2>
        {basemaps.length === 0 ? (
          <p className="rounded-md bg-surface-2 p-2 text-xs text-ink-muted">{t('gis.basemap.none')}</p>
        ) : (
          <div role="radiogroup" aria-labelledby="gis-basemap-title" className="flex flex-col gap-1">
            {[null, ...basemaps].map((b) => {
              const id = b?.id ?? null;
              const on = id === basemapId;
              return (
                <button key={id ?? 'none'} type="button" role="radio" aria-checked={on} onClick={() => onBasemap(id)}
                  className={cx('flex items-center justify-between rounded-md px-2 py-1.5 text-left focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary',
                    on ? 'bg-primary-soft font-medium text-primary-dark' : 'hover:bg-surface-2')}>
                  <span>{b ? b.name : t('gis.basemap.neutral')}</span>
                  {b && <span className="text-xs text-ink-muted">{t(`gis.basemap.kinds.${b.kind}`)}</span>}
                </button>
              );
            })}
          </div>
        )}
        {configProblems > 0 && <p className="mt-1 text-xs text-warning-fg">{t('gis.basemap.problems', { count: configProblems })}</p>}
      </section>

      <section aria-labelledby="gis-layers-title" className="min-h-0">
        <h2 id="gis-layers-title" className="mb-2 flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-ink-muted">
          <Layers className="h-3.5 w-3.5" aria-hidden />{t('gis.layers.title')}
        </h2>
        {groups.length === 0 ? (
          <div className="flex flex-col items-start gap-2 rounded-md border border-dashed border-line-strong p-3 text-xs text-ink-muted" data-testid="gis-no-layers">
            <MapPinOff className="h-5 w-5" aria-hidden />
            <p className="font-medium text-ink">{t('gis.layers.emptyTitle')}</p>
            <p>{t('gis.layers.emptyBody')}</p>
            <p>{t('gis.layers.emptyCr')}</p>
          </div>
        ) : (
          <div className="flex flex-col gap-3">
            {groups.map((g) => (
              <fieldset key={g.group}>
                <legend className="mb-1 text-xs font-medium text-ink-muted">{t(`gis.groups.${g.group}`)}</legend>
                {g.sources.map((s) => {
                  const load = loads[s.id];
                  return (
                    <label key={s.id} className="flex items-start gap-2 rounded-md px-1 py-1 hover:bg-surface-2">
                      <input type="checkbox" className="mt-0.5" checked={visible[s.id] ?? true} onChange={(e) => onToggle(s.id, e.target.checked)} />
                      <span className="min-w-0 flex-1">
                        <span className="block">{t(s.titleKey)}</span>
                        <span className="block text-xs text-ink-muted" aria-live="polite">
                          {loading && !load ? t('gis.layers.loading')
                            : load?.status === 'ZOOM_IN' ? t('gis.layers.zoomIn', { zoom: load.minZoom })
                              : load?.status === 'ERROR' ? t('gis.layers.error')
                                : load?.status === 'OK' ? (load.truncated ? t('gis.layers.truncated', { count: load.features.length }) : t('gis.layers.count', { count: load.features.length }))
                                  : null}
                        </span>
                      </span>
                    </label>
                  );
                })}
              </fieldset>
            ))}
          </div>
        )}
      </section>
    </div>
  );
}
