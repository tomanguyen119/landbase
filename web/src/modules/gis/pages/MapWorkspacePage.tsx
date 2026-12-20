import { useQuery } from '@tanstack/react-query';
import { AlertTriangle, Info, X } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { cx, Loading } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';
import { LayerPanel } from '../components/LayerPanel';
import { LocateControl, LocationPanel } from '../components/LocateControl';
import { MapCanvas } from '../components/MapCanvas';
import { MapLegend } from '../components/MapLegend';
import { MapToolbar } from '../components/MapToolbar';
import { ParcelInfoPanel } from '../components/ParcelInfoPanel';
import { FeaturesPanel, InfoPanel, MeasurePanel, PointPanel, SearchResults } from '../components/SidePanels';
import { StatusBar } from '../components/StatusBar';
import { loadMapConfig } from '../data/mapConfig';
import { loadSources, totalRejected, type SourceLoad } from '../data/loader';
import { layerGroups, permittedSources, SPATIAL_SOURCES } from '../data/registry';
import type { Feature, SpatialSource } from '../data/types';
import type { Hit, MapEngine, ViewState } from '../engine/types';
import { looksLikeCoordinates, parseLatLonPair } from '../geo/coords';
import { locate, zoomForAccuracy, type MyLocation } from '../geo/locate';
import type { LonLat } from '../geo/measure';
import { featuresInPolygon, isSketchTool, measure, sketchFeatures, type Tool } from '../state/sketch';

/** Default camera when /map-config.json sets none: the whole of Viet Nam. A camera position, not data. */
const DEFAULT_VIEW = { center: [106.0, 16.0] as [number, number], zoom: 4.6 };
const NO_PERMISSIONS: string[] = [];

type Panel =
  | { kind: 'parcel'; id: number; hasGeometry: boolean }
  | { kind: 'search'; q: string }
  | { kind: 'point'; lon: number; lat: number }
  | { kind: 'features'; hits: Hit[] }
  | { kind: 'measure' }
  | { kind: 'location' }
  | null;

/**
 * GIS workspace /app/map (ADR-110): layer panel, map canvas, information panel, toolbar and status bar. Layers come only from registered
 * spatial sources the user may see (none today – CR-UI-001); parcel search, coordinates, measuring and the parcel information panel work now.
 * `sources` exists for tests only; production always uses SPATIAL_SOURCES.
 */
export function MapWorkspacePage({ sources: sourcesOverride }: { sources?: readonly SpatialSource[] } = {}) {
  const { t } = useTranslation();
  const permissions = useAuthStore((s) => s.me?.permissions) ?? NO_PERMISSIONS;
  const le = useLegalEntityStore((s) => s.current);
  const allSources = sourcesOverride ?? SPATIAL_SOURCES;
  const sources = useMemo(() => permittedSources(allSources, permissions), [allSources, permissions]);
  const groups = useMemo(() => layerGroups(allSources, permissions), [allSources, permissions]);
  const config = useQuery({ queryKey: ['gis', 'map-config'], queryFn: ({ signal }) => loadMapConfig(fetch, signal), staleTime: Infinity, retry: false });

  const rootRef = useRef<HTMLDivElement>(null);
  const [engine, setEngine] = useState<MapEngine | null>(null);
  const [basemapId, setBasemapId] = useState<string | null | undefined>(undefined);
  const [layersOpen, setLayersOpen] = useState(() => typeof window === 'undefined' || window.innerWidth >= 1024);
  const [visible, setVisible] = useState<Record<string, boolean>>({});
  const [loads, setLoads] = useState<Record<string, SourceLoad>>({});
  const [loadingData, setLoadingData] = useState(false);
  const [view, setView] = useState<ViewState | null>(null);
  const [pointer, setPointer] = useState<[number, number] | null>(null);
  const [tool, setTool] = useState<Tool>('pan');
  const [points, setPoints] = useState<LonLat[]>([]);
  const [finished, setFinished] = useState(false);
  const [selection, setSelection] = useState<Hit[]>([]);
  const [searchParams] = useSearchParams();
  // /app/map?parcel=<code> (link from the parcel register): open the parcel search for that code.
  const [panel, setPanel] = useState<Panel>(() => { const q = searchParams.get('parcel')?.trim(); return q ? { kind: 'search', q } : null; });
  const [notice, setNotice] = useState<string | null>(null);
  const [exporting, setExporting] = useState(false);
  const [myLocation, setMyLocation] = useState<MyLocation | null>(null);
  const [locating, setLocating] = useState(false);
  const featuresRef = useRef<Record<string, Feature[]>>({});

  const basemaps = config.data?.basemaps ?? [];
  const activeBasemapId = basemapId === undefined ? (basemaps[0]?.id ?? null) : basemapId;
  const basemap = basemaps.find((b) => b.id === activeBasemapId) ?? null;

  // Engine events → React state.
  useEffect(() => {
    if (!engine) return;
    const offs = [
      engine.on('pointermove', (e) => setPointer(e.lngLat)),
      engine.on('pointerleave', () => setPointer(null)),
      engine.on('view', setView),
      engine.on('error', () => setNotice(t('gis.notices.tileError'))),
    ];
    return () => offs.forEach((off) => off());
  }, [engine, t]);

  // Bbox loading of the permitted, visible sources; the previous round is aborted when the view moves again.
  const loadRound = useRef<AbortController | null>(null);
  const reload = useCallback(async (v: ViewState) => {
    if (!engine) return;
    const active = sources.filter((s) => visible[s.id] ?? true);
    loadRound.current?.abort();
    if (active.length === 0) return;
    const ac = new AbortController();
    loadRound.current = ac;
    setLoadingData(true);
    const result = await loadSources(active, v.bounds, v.zoom, ac.signal);
    if (ac.signal.aborted) return;
    setLoadingData(false);
    const next: Record<string, SourceLoad> = {};
    for (const r of result) {
      next[r.sourceId] = r;
      const s = active.find((x) => x.id === r.sourceId)!;
      if (r.status === 'OK') {
        featuresRef.current[s.id] = r.features;
        engine.setData(s.id, { type: 'FeatureCollection', features: r.features }, s.geometry, s.idProperty);
      }
    }
    setLoads((x) => ({ ...x, ...next }));
  }, [engine, sources, visible]);

  useEffect(() => {
    if (!engine || sources.length === 0) return;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const off = engine.on('moveend', (v) => {
      clearTimeout(timer);
      timer = setTimeout(() => void reload(v), 250);
    });
    void reload(engine.getView());
    return () => {
      off();
      clearTimeout(timer);
      loadRound.current?.abort();
    };
    // The legal entity changes what the server returns: reload.
  }, [engine, sources, reload, le]);

  const rejected = totalRejected(Object.values(loads));

  // Drawing overlay and measurement (nothing is saved).
  const sketch = useMemo(() => sketchFeatures(tool, points, finished ? null : pointer, finished), [tool, points, pointer, finished]);
  useEffect(() => { engine?.setSketch(sketch); }, [engine, sketch]);
  useEffect(() => { engine?.setDrawingMode(isSketchTool(tool) && !finished); }, [engine, tool, finished]);
  const result = measure(tool, finished || !pointer ? points : [...points, pointer]);

  const inside = useMemo(() => {
    if (tool !== 'drawPolygon' || !finished) return null;
    return sources.reduce((n, s) => n + featuresInPolygon(featuresRef.current[s.id] ?? [], points, s.idProperty).length, 0);
  }, [tool, finished, points, sources]);

  // Selection → feature-state.
  useEffect(() => {
    if (!engine) return;
    for (const s of sources) engine.setSelection(s.id, selection.filter((h) => h.sourceId === s.id).map((h) => h.id));
  }, [engine, selection, sources]);

  const openHits = useCallback((hits: Hit[]) => {
    if (hits.length === 0) return setPanel(null);
    const first = hits[0]!;
    const src = sources.find((s) => s.id === first.sourceId);
    const id = Number(first.properties[src?.idProperty ?? ''] ?? first.id);
    if (hits.length === 1 && src?.entityType === 'land.Parcel' && Number.isInteger(id)) setPanel({ kind: 'parcel', id, hasGeometry: true });
    else setPanel({ kind: 'features', hits });
  }, [sources]);

  // Clicks: the active tool decides.
  useEffect(() => {
    if (!engine) return;
    const offClick = engine.on('click', (e) => {
      if (isSketchTool(tool)) {
        if (finished) { setPoints([e.lngLat]); setFinished(false); } else setPoints((p) => [...p, e.lngLat]);
        setPanel({ kind: 'measure' });
        return;
      }
      if (tool === 'pan') return;
      const hit = engine.hitTest(e.point)[0];
      const multi = tool === 'multiselect' || e.shiftKey;
      let next: Hit[];
      if (!multi) next = hit ? [hit] : [];
      else {
        next = [...selection];
        if (hit) {
          const i = next.findIndex((x) => x.sourceId === hit.sourceId && x.id === hit.id);
          if (i >= 0) next.splice(i, 1); else next.push(hit);
        }
      }
      setSelection(next);
      openHits(next);
    });
    const offDbl = engine.on('dblclick', () => { if (isSketchTool(tool) && !finished) setFinished(true); });
    return () => { offClick(); offDbl(); };
  }, [engine, tool, finished, openHits, selection]);

  const finish = () => setFinished(true);
  const undo = () => { setFinished(false); setPoints((p) => p.slice(0, -1)); };
  const clearSketch = () => { setPoints([]); setFinished(false); };

  // Keyboard: Enter finishes, Backspace removes the last vertex, Escape cancels the drawing (not while typing in a field).
  useEffect(() => {
    if (!isSketchTool(tool)) return;
    const onKey = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)) return;
      if (e.key === 'Enter') setFinished(true);
      else if (e.key === 'Backspace') { e.preventDefault(); setFinished(false); setPoints((p) => p.slice(0, -1)); }
      else if (e.key === 'Escape') { setPoints([]); setFinished(false); }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [tool]);

  const chooseTool = (next: Tool) => {
    setTool(next);
    clearSketch();
    if (isSketchTool(next)) setPanel({ kind: 'measure' });
    else if (panel?.kind === 'measure') setPanel(null);
  };

  const goTo = (lon: number, lat: number) => {
    engine?.setMarker([lon, lat]);
    engine?.flyTo([lon, lat]);
    setPanel({ kind: 'point', lon, lat });
  };
  // "Vị trí của tôi": the browser is asked only now (user gesture); the position is drawn locally and never sent to the server.
  const locateMe = async () => {
    setLocating(true);
    const r = await locate();
    setLocating(false);
    if (!r.ok) {
      setNotice(t(`gis.locate.errors.${r.reason}`));
      return;
    }
    const loc: MyLocation = { lon: r.lon, lat: r.lat, accuracy: r.accuracy, timestamp: r.timestamp };
    setMyLocation(loc);
    setNotice(null);
    engine?.setLocation?.({ lngLat: [loc.lon, loc.lat], accuracyM: loc.accuracy });
    engine?.flyTo([loc.lon, loc.lat], zoomForAccuracy(loc.accuracy));
    setPanel({ kind: 'location' });
  };
  const hideLocation = () => {
    setMyLocation(null);
    engine?.setLocation?.(null);
    setPanel(null);
  };

  const search = (q: string) => {
    if (looksLikeCoordinates(q)) {
      const p = parseLatLonPair(q);
      if (p.ok) return goTo(p.lon, p.lat);
    }
    setPanel({ kind: 'search', q });
  };

  const fullscreen = () => {
    const el = rootRef.current;
    if (!el) return;
    if (document.fullscreenElement) void document.exitFullscreen();
    else if (el.requestFullscreen) el.requestFullscreen().catch(() => setNotice(t('gis.notices.fullscreen')));
    else setNotice(t('gis.notices.fullscreen'));
  };

  const exportPng = async () => {
    if (!engine) return;
    setExporting(true);
    try {
      const footer = [basemap?.attribution, 'WGS 84 (EPSG:4326)', `LandCore ${new Date().toLocaleString('vi-VN')}`].filter(Boolean).join(' · ');
      const blob = await engine.exportPng(footer);
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `landcore-ban-do-${new Date().toISOString().slice(0, 19).replace(/[:T]/g, '-')}.png`;
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch {
      setNotice(t('gis.notices.exportFailed'));
    } finally {
      setExporting(false);
    }
  };

  const panelTitle = !panel ? '' : panel.kind === 'parcel' ? t('gis.panel.parcel') : panel.kind === 'search' ? t('gis.panel.search')
    : panel.kind === 'point' ? t('gis.panel.point') : panel.kind === 'location' ? t('gis.locate.title') : panel.kind === 'features' ? t('gis.panel.features', { count: panel.hits.length })
      : t(`gis.tools.${tool}`);

  return (
    <div ref={rootRef} className="flex h-[calc(100dvh-3rem-4.5rem-env(safe-area-inset-bottom))] min-h-[28rem] flex-col overflow-hidden bg-canvas sm:h-[calc(100dvh-3rem)]" data-testid="gis-workspace">
      <div className="border-b border-line bg-surface px-3 py-2">
        <h1 className="font-display text-base font-semibold">{t('gis.title')}</h1>
        <p className="truncate text-xs text-ink-muted">{t('gis.description')}</p>
      </div>
      <MapToolbar tool={tool} onTool={chooseTool} onZoom={(d) => engine?.zoomBy(d)} onSearch={search} onToggleLayers={() => setLayersOpen(!layersOpen)}
        layersOpen={layersOpen} onFullscreen={fullscreen} onExport={() => void exportPng()} exporting={exporting} mapReady={!!engine} />
      <div className="relative flex min-h-0 flex-1">
        {layersOpen && (
          <nav aria-label={t('gis.layers.panel')}
            className="absolute inset-y-0 left-0 z-20 flex w-72 max-w-[85vw] flex-col border-r border-line bg-surface shadow-lg lg:static lg:shadow-none">
            <div className="min-h-0 flex-1">
              <LayerPanel groups={groups} visible={visible} loads={loads} loading={loadingData} basemaps={basemaps} basemapId={activeBasemapId}
                onBasemap={setBasemapId} configProblems={config.data?.problems.length ?? 0}
                onToggle={(id, on) => { setVisible((v) => ({ ...v, [id]: on })); engine?.setVisible(id, on); }} />
            </div>
            <div className="border-t border-line"><MapLegend sources={sources} visible={visible} /></div>
          </nav>
        )}
        <div className="relative min-w-0 flex-1">
          {config.isPending ? <Loading label={t('gis.loadingConfig')} /> : (
            <MapCanvas initialView={config.data?.initialView ?? DEFAULT_VIEW} basemap={basemap} onReady={setEngine} />
          )}
          <div className="pointer-events-none absolute left-3 right-14 top-3 z-10 flex flex-col items-start gap-2">
            {!basemap && !config.isPending && (
              <p className="pointer-events-auto flex max-w-md items-start gap-2 rounded-lg border border-line bg-surface/90 p-2 text-xs text-ink-muted shadow-sm backdrop-blur" data-testid="gis-neutral-note">
                <Info className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />{t('gis.basemap.neutralNote')}
              </p>
            )}
            {rejected > 0 && (
              <p role="status" className="pointer-events-auto flex max-w-md items-start gap-2 rounded-lg border border-warning/50 bg-warning-soft p-2 text-xs text-warning-fg shadow-sm" data-testid="gis-rejected">
                <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />{t('gis.notices.rejected', { count: rejected })}
              </p>
            )}
            {notice && (
              <p role="alert" className="pointer-events-auto flex max-w-md items-start gap-2 rounded-lg border border-danger/40 bg-danger-soft p-2 text-xs text-danger-fg shadow-sm">
                <span className="flex-1">{notice}</span>
                <button type="button" aria-label={t('gis.panel.close')} onClick={() => setNotice(null)}><X className="h-3.5 w-3.5" aria-hidden /></button>
              </p>
            )}
          </div>
          <div className="pointer-events-none absolute bottom-3 right-3 z-10">
            <LocateControl onLocate={() => void locateMe()} locating={locating} active={!!myLocation} />
          </div>
        </div>
        {panel && (
          <div className={cx('absolute inset-x-0 bottom-0 z-30 max-h-[70%] overflow-hidden rounded-t-xl border-t border-line shadow-xl',
            'sm:inset-x-auto sm:bottom-auto sm:right-0 sm:top-0 sm:h-full sm:max-h-none sm:w-96 sm:rounded-none sm:border-l sm:border-t-0 xl:static xl:shadow-none')}>
            <InfoPanel title={panelTitle} onClose={() => { setPanel(null); if (panel.kind === 'point') engine?.setMarker(null); }}>
              {panel.kind === 'parcel' && <ParcelInfoPanel parcelId={panel.id} hasGeometry={panel.hasGeometry} />}
              {panel.kind === 'search' && <SearchResults q={panel.q} onOpen={(id) => setPanel({ kind: 'parcel', id, hasGeometry: false })} onCoordinates={goTo} />}
              {panel.kind === 'point' && <PointPanel lon={panel.lon} lat={panel.lat} />}
              {panel.kind === 'location' && myLocation && <LocationPanel location={myLocation} onHide={hideLocation} />}
              {panel.kind === 'features' && <FeaturesPanel hits={panel.hits} />}
              {panel.kind === 'measure' && <MeasurePanel tool={tool} result={result} finished={finished} inside={inside} onFinish={finish} onUndo={undo} onClear={clearSketch} />}
            </InfoPanel>
          </div>
        )}
      </div>
      <StatusBar pointer={pointer} center={view?.center ?? null} zoom={view?.zoom ?? null} />
    </div>
  );
}
