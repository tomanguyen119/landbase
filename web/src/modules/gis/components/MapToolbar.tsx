import { Download, Expand, Hand, Layers, Minus, MousePointer2, MousePointerClick, Pentagon, Plus, Ruler, Search, SquareDashed } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system';
import type { Tool } from '../state/sketch';

type Props = {
  tool: Tool;
  onTool: (t: Tool) => void;
  onZoom: (delta: number) => void;
  onSearch: (q: string) => void;
  onToggleLayers: () => void;
  layersOpen: boolean;
  onFullscreen: () => void;
  onExport: () => void;
  exporting: boolean;
  mapReady: boolean;
};

const TOOLS: { tool: Tool; icon: typeof Hand }[] = [
  { tool: 'pan', icon: Hand }, { tool: 'select', icon: MousePointer2 }, { tool: 'multiselect', icon: MousePointerClick },
  { tool: 'drawPolygon', icon: Pentagon }, { tool: 'measureDistance', icon: Ruler }, { tool: 'measureArea', icon: SquareDashed },
];

/** Floating toolbar (ADR-110). Every button has a Vietnamese label; tool buttons are a toggle group (aria-pressed). */
export function MapToolbar(p: Props) {
  const { t } = useTranslation();
  const [q, setQ] = useState('');
  return (
    <div className="flex flex-wrap items-center gap-2 border-b border-line bg-surface/85 px-3 py-2 backdrop-blur" role="toolbar" aria-label={t('gis.toolbar.label')}>
      <IconButton label={t('gis.toolbar.layers')} pressed={p.layersOpen} onClick={p.onToggleLayers}><Layers className="h-4 w-4" aria-hidden /></IconButton>
      <form role="search" className="flex min-w-[12rem] flex-1 items-center gap-1 rounded-md border border-line-strong bg-surface px-2 focus-within:outline focus-within:outline-2 focus-within:outline-primary sm:max-w-md"
        onSubmit={(e) => { e.preventDefault(); if (q.trim()) p.onSearch(q.trim()); }}>
        <Search className="h-4 w-4 shrink-0 text-ink-muted" aria-hidden />
        <input className="min-w-0 flex-1 bg-transparent py-1.5 text-sm outline-none" placeholder={t('gis.search.placeholder')} aria-label={t('gis.search.label')}
          value={q} onChange={(e) => setQ(e.target.value)} />
      </form>
      <div className="flex items-center gap-0.5 rounded-md border border-line bg-surface p-0.5" role="group" aria-label={t('gis.toolbar.tools')}>
        {TOOLS.map(({ tool, icon: Icon }) => (
          <IconButton key={tool} label={t(`gis.tools.${tool}`)} pressed={p.tool === tool} onClick={() => p.onTool(tool)} disabled={!p.mapReady}>
            <Icon className="h-4 w-4" aria-hidden />
          </IconButton>
        ))}
      </div>
      <div className="flex items-center gap-0.5 rounded-md border border-line bg-surface p-0.5" role="group" aria-label={t('gis.toolbar.view')}>
        <IconButton label={t('gis.toolbar.zoomIn')} onClick={() => p.onZoom(1)} disabled={!p.mapReady}><Plus className="h-4 w-4" aria-hidden /></IconButton>
        <IconButton label={t('gis.toolbar.zoomOut')} onClick={() => p.onZoom(-1)} disabled={!p.mapReady}><Minus className="h-4 w-4" aria-hidden /></IconButton>
        <IconButton label={t('gis.toolbar.fullscreen')} onClick={p.onFullscreen}><Expand className="h-4 w-4" aria-hidden /></IconButton>
        <IconButton label={t('gis.toolbar.export')} onClick={p.onExport} disabled={!p.mapReady || p.exporting}><Download className="h-4 w-4" aria-hidden /></IconButton>
      </div>
    </div>
  );
}

function IconButton({ label, pressed, onClick, disabled, children }: { label: string; pressed?: boolean; onClick: () => void; disabled?: boolean; children: ReactNode }) {
  return (
    <button type="button" aria-label={label} title={label} aria-pressed={pressed} onClick={onClick} disabled={disabled}
      className={cx('inline-flex h-8 w-8 items-center justify-center rounded-md transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-primary disabled:cursor-not-allowed disabled:opacity-50',
        pressed ? 'bg-primary text-white dark:text-navy' : 'text-ink-muted hover:bg-surface-2 hover:text-ink')}>
      {children}
    </button>
  );
}
