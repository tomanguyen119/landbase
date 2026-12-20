import { useTranslation } from 'react-i18next';
import type { SpatialSource } from '../data/types';

/** Legend (ADR-110): the symbols actually drawn – data layers in the accent colour, the selection in primary, drawings dashed amber. */
export function MapLegend({ sources, visible }: { sources: SpatialSource[]; visible: Record<string, boolean> }) {
  const { t } = useTranslation();
  const shown = sources.filter((s) => visible[s.id] ?? true);
  return (
    <section aria-labelledby="gis-legend-title" className="p-3 text-xs">
      <h2 id="gis-legend-title" className="mb-2 font-semibold uppercase tracking-wide text-ink-muted">{t('gis.legend.title')}</h2>
      <ul className="flex flex-col gap-1.5">
        {shown.map((s) => (
          <li key={s.id} className="flex items-center gap-2">
            <Swatch kind={s.geometry} />{t(s.titleKey)}
          </li>
        ))}
        <li className="flex items-center gap-2"><span aria-hidden className="inline-block h-3 w-4 rounded-sm border-2 border-primary bg-primary/40" />{t('gis.legend.selected')}</li>
        <li className="flex items-center gap-2"><span aria-hidden className="inline-block h-3 w-4 rounded-sm border-2 border-dashed border-warning bg-warning/20" />{t('gis.legend.sketch')}</li>
        <li className="flex items-center gap-2"><span aria-hidden className="inline-block h-3 w-3 rounded-full border-2 border-surface bg-primary ring-1 ring-primary" />{t('gis.legend.marker')}</li>
      </ul>
    </section>
  );
}

function Swatch({ kind }: { kind: SpatialSource['geometry'] }) {
  if (kind === 'point') return <span aria-hidden className="inline-block h-3 w-3 rounded-full bg-teal" />;
  if (kind === 'line') return <span aria-hidden className="inline-block h-0.5 w-4 bg-teal" />;
  return <span aria-hidden className="inline-block h-3 w-4 rounded-sm border border-teal bg-teal/20" />;
}
