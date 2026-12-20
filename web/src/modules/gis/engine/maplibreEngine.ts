import { Map as MlMap, NavigationControl, setWorkerUrl, type GeoJSONSource, type MapMouseEvent, type StyleSpecification } from 'maplibre-gl';
import 'maplibre-gl/dist/maplibre-gl.css';
// The worker is served as a same-origin file (no blob: URL), so the strict CSP (script-src 'self') needs no worker-src exception.
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url';
import type { Basemap } from '../data/mapConfig';
import type { FeatureCollection, GeometryKind } from '../data/types';
import { locationFeatures } from '../geo/locate';
import type { EngineEvents, EngineOptions, Hit, MapEngine, MapTheme, ViewState } from './types';

setWorkerUrl(new URL(workerUrl, window.location.href).href);

type DataLayer = { data: FeatureCollection; kind: GeometryKind; idProperty: string; visible: boolean; selected: (string | number)[] };
const EMPTY: FeatureCollection = { type: 'FeatureCollection', features: [] };
const SKETCH = 'gis-sketch';
const MARKER = 'gis-marker';
const LOCATION = 'gis-location';
const ATTRIBUTION = 'gis-attribution';
const layerIds = (id: string, kind: GeometryKind) =>
  kind === 'polygon' ? [`${id}-fill`, `${id}-line`] : kind === 'line' ? [`${id}-line`] : [`${id}-cluster`, `${id}-point`];

/** Style for the basemap only: a neutral background, plus the configured raster tiles. Vector basemaps load their own style URL. */
function baseStyle(basemap: Basemap | null, theme: MapTheme): StyleSpecification | string {
  if (basemap?.type === 'vector' && basemap.style) return basemap.style;
  const style: StyleSpecification = { version: 8, sources: {}, layers: [{ id: 'gis-background', type: 'background', paint: { 'background-color': theme.canvas } }] };
  if (basemap?.type === 'raster' && basemap.tiles) {
    style.sources.basemap = { type: 'raster', tiles: basemap.tiles, tileSize: basemap.tileSize, maxzoom: basemap.maxZoom };
    style.layers.push({ id: 'gis-basemap', type: 'raster', source: 'basemap' });
  }
  return style;
}

export function createMaplibreEngine(container: HTMLElement, options: EngineOptions): MapEngine {
  let theme = options.theme;
  let basemap = options.basemap;
  const layers = new Map<string, DataLayer>();
  let sketch: FeatureCollection = EMPTY;
  let marker: [number, number] | null = null;
  let location: { lngLat: [number, number]; accuracyM: number } | null = null;
  const listeners = new Map<keyof EngineEvents, Set<(p: unknown) => void>>();
  const emit = <K extends keyof EngineEvents>(e: K, p: EngineEvents[K]) => listeners.get(e)?.forEach((cb) => cb(p));

  const map = new MlMap({
    container,
    style: baseStyle(basemap, theme),
    center: options.initialView.center,
    zoom: options.initialView.zoom,
    maxZoom: basemap?.maxZoom ?? 22,
    attributionControl: { compact: true },
    canvasContextAttributes: { preserveDrawingBuffer: true },
    // Keyboard panning / zooming stays on (accessibility); rotation is not needed for land records.
    dragRotate: false,
    pitchWithRotate: false,
    touchPitch: false,
  });
  map.getCanvas().setAttribute('aria-label', options.ariaLabel);
  map.addControl(new NavigationControl({ showCompass: false, showZoom: false }), 'top-right');

  const view = (): ViewState => {
    const c = map.getCenter();
    const b = map.getBounds();
    return { center: [c.lng, c.lat], zoom: map.getZoom(), bearing: map.getBearing(), bounds: [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()] };
  };

  const ready = () => map.isStyleLoaded();

  function addOverlay() {
    if (!ready()) return;
    // Our own layers on top of whatever the basemap style contains.
    if (!map.getSource(ATTRIBUTION) && basemap) {
      map.addSource(ATTRIBUTION, { type: 'geojson', data: EMPTY, attribution: basemap.attribution });
      map.addLayer({ id: ATTRIBUTION, type: 'circle', source: ATTRIBUTION, paint: { 'circle-opacity': 0, 'circle-radius': 0 } });
    }
    for (const [id, l] of layers) addDataLayer(id, l);
    if (!map.getSource(SKETCH)) {
      map.addSource(SKETCH, { type: 'geojson', data: sketch as never });
      map.addLayer({ id: `${SKETCH}-fill`, type: 'fill', source: SKETCH, filter: ['==', ['geometry-type'], 'Polygon'],
        paint: { 'fill-color': theme.warning, 'fill-opacity': 0.18 } });
      map.addLayer({ id: `${SKETCH}-line`, type: 'line', source: SKETCH, filter: ['!=', ['geometry-type'], 'Point'],
        paint: { 'line-color': theme.warning, 'line-width': 2, 'line-dasharray': [2, 1] } });
      map.addLayer({ id: `${SKETCH}-point`, type: 'circle', source: SKETCH, filter: ['==', ['geometry-type'], 'Point'],
        paint: { 'circle-color': theme.surface, 'circle-stroke-color': theme.warning, 'circle-stroke-width': 2, 'circle-radius': 4 } });
    }
    if (!map.getSource(LOCATION)) {
      // The device position (drawn only, never sent anywhere): a translucent accuracy circle and a dot with a halo.
      map.addSource(LOCATION, { type: 'geojson', data: locationFeatures(location) as never });
      map.addLayer({ id: `${LOCATION}-accuracy`, type: 'fill', source: LOCATION, filter: ['==', ['get', 'kind'], 'accuracy'],
        paint: { 'fill-color': theme.primary, 'fill-opacity': 0.12, 'fill-outline-color': theme.primary } });
      map.addLayer({ id: `${LOCATION}-dot`, type: 'circle', source: LOCATION, filter: ['==', ['get', 'kind'], 'position'],
        paint: { 'circle-color': theme.primary, 'circle-radius': 6, 'circle-stroke-color': theme.surface, 'circle-stroke-width': 3 } });
    }
    if (!map.getSource(MARKER)) {
      map.addSource(MARKER, { type: 'geojson', data: markerData() as never });
      map.addLayer({ id: MARKER, type: 'circle', source: MARKER,
        paint: { 'circle-color': theme.primary, 'circle-radius': 7, 'circle-stroke-color': theme.surface, 'circle-stroke-width': 3 } });
    }
  }

  const markerData = (): FeatureCollection => (marker
    ? { type: 'FeatureCollection', features: [{ type: 'Feature', geometry: { type: 'Point', coordinates: marker }, properties: {} }] } : EMPTY);

  function addDataLayer(id: string, l: DataLayer) {
    if (!ready()) return;
    if (!map.getSource(id)) {
      map.addSource(id, l.kind === 'point'
        ? { type: 'geojson', data: l.data as never, promoteId: l.idProperty, cluster: true, clusterRadius: 40, clusterMaxZoom: 15 }
        : { type: 'geojson', data: l.data as never, promoteId: l.idProperty, tolerance: 0.5, buffer: 64 });
      const visibility = l.visible ? 'visible' : 'none';
      const selected = ['boolean', ['feature-state', 'selected'], false];
      if (l.kind === 'polygon') {
        map.addLayer({ id: `${id}-fill`, type: 'fill', source: id, layout: { visibility },
          paint: { 'fill-color': ['case', selected, theme.primary, theme.accent] as never, 'fill-opacity': ['case', selected, 0.45, 0.2] as never } }, beforeOverlay());
        map.addLayer({ id: `${id}-line`, type: 'line', source: id, layout: { visibility },
          paint: { 'line-color': ['case', selected, theme.primary, theme.accent] as never, 'line-width': ['case', selected, 3, 1.2] as never } }, beforeOverlay());
      } else if (l.kind === 'line') {
        map.addLayer({ id: `${id}-line`, type: 'line', source: id, layout: { visibility },
          paint: { 'line-color': ['case', selected, theme.primary, theme.accent] as never, 'line-width': ['case', selected, 4, 2] as never } }, beforeOverlay());
      } else {
        // Clusters are drawn as circles sized by count (no text labels: no glyph server is required).
        map.addLayer({ id: `${id}-cluster`, type: 'circle', source: id, filter: ['has', 'point_count'], layout: { visibility },
          paint: { 'circle-color': theme.accent, 'circle-opacity': 0.75, 'circle-stroke-color': theme.surface, 'circle-stroke-width': 2,
            'circle-radius': ['step', ['get', 'point_count'], 12, 50, 18, 500, 26, 5000, 34] as never } }, beforeOverlay());
        map.addLayer({ id: `${id}-point`, type: 'circle', source: id, filter: ['!', ['has', 'point_count']], layout: { visibility },
          paint: { 'circle-color': ['case', selected, theme.primary, theme.accent] as never, 'circle-radius': ['case', selected, 7, 5] as never,
            'circle-stroke-color': theme.surface, 'circle-stroke-width': 1.5 } }, beforeOverlay());
      }
    }
    applySelection(id, l);
  }
  const beforeOverlay = () => (map.getLayer(`${SKETCH}-fill`) ? `${SKETCH}-fill` : undefined);

  function applySelection(id: string, l: DataLayer) {
    if (!ready() || !map.getSource(id)) return;
    map.removeFeatureState({ source: id });
    for (const fid of l.selected) map.setFeatureState({ source: id, id: fid }, { selected: true });
  }

  map.on('style.load', addOverlay);
  map.on('error', (e) => emit('error', e.error?.message ?? 'MAP_ERROR'));

  const pointer = (e: MapMouseEvent) => ({ lngLat: [e.lngLat.lng, e.lngLat.lat] as [number, number], point: { x: e.point.x, y: e.point.y },
    shiftKey: !!(e.originalEvent as MouseEvent | undefined)?.shiftKey });
  let raf = 0;
  // Pointer moves are coalesced to one event per animation frame (the page re-renders its coordinate read-out and the sketch on each one).
  let moveRaf = 0;
  let lastMove: ReturnType<typeof pointer> | null = null;
  map.on('mousemove', (e) => {
    lastMove = pointer(e);
    if (moveRaf) return;
    moveRaf = requestAnimationFrame(() => {
      moveRaf = 0;
      if (lastMove) emit('pointermove', lastMove);
      lastMove = null;
    });
  });
  map.on('mouseout', () => {
    // A move still waiting for its frame must not bring the pointer back after it left.
    lastMove = null;
    emit('pointerleave', undefined);
  });
  map.on('click', (e) => {
    // A click on a cluster zooms into it instead of selecting. Only our cluster layers are queried (not every basemap layer).
    const clusterLayers = [...layers.entries()].filter(([, l]) => l.kind === 'point' && l.visible).map(([id]) => `${id}-cluster`).filter((x) => !!map.getLayer(x));
    const cluster = clusterLayers.length ? map.queryRenderedFeatures(e.point, { layers: clusterLayers })[0] : undefined;
    if (cluster && cluster.properties?.cluster_id !== undefined) {
      const src = map.getSource(cluster.source) as GeoJSONSource | undefined;
      void src?.getClusterExpansionZoom(cluster.properties.cluster_id as number).then((z) =>
        map.easeTo({ center: (cluster.geometry as { coordinates: [number, number] }).coordinates, zoom: z }));
      return;
    }
    emit('click', pointer(e));
  });
  map.on('dblclick', (e) => emit('dblclick', pointer(e)));
  map.on('move', () => {
    if (raf) return;
    raf = requestAnimationFrame(() => {
      raf = 0;
      emit('view', view());
    });
  });
  map.on('moveend', () => emit('moveend', view()));
  map.on('load', () => {
    emit('view', view());
    emit('moveend', view());
  });

  const ro = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(() => map.resize()) : null;
  ro?.observe(container);

  const dataLayerIds = () => [...layers.entries()].filter(([, l]) => l.visible).flatMap(([id, l]) => layerIds(id, l.kind)).filter((x) => !!map.getLayer(x));

  return {
    setBasemap(b) {
      basemap = b;
      map.setMaxZoom(b?.maxZoom ?? 22);
      // A new style drops every source; style.load re-adds the overlay and data layers with their selection.
      map.setStyle(baseStyle(b, theme));
    },
    setData(id, data, kind, idProperty) {
      const existing = layers.get(id);
      const l: DataLayer = { data, kind, idProperty, visible: existing?.visible ?? true, selected: existing?.selected ?? [] };
      layers.set(id, l);
      const src = map.getSource(id) as GeoJSONSource | undefined;
      if (src) void src.setData(data as never);
      else addDataLayer(id, l);
    },
    removeData(id) {
      const l = layers.get(id);
      if (!l) return;
      for (const lid of layerIds(id, l.kind)) if (map.getLayer(lid)) map.removeLayer(lid);
      if (map.getSource(id)) map.removeSource(id);
      layers.delete(id);
    },
    setVisible(id, visible) {
      const l = layers.get(id);
      if (!l) return;
      l.visible = visible;
      for (const lid of layerIds(id, l.kind)) if (map.getLayer(lid)) map.setLayoutProperty(lid, 'visibility', visible ? 'visible' : 'none');
    },
    setSelection(id, ids) {
      const l = layers.get(id);
      if (!l) return;
      l.selected = [...ids];
      applySelection(id, l);
    },
    setSketch(data) {
      sketch = data;
      (map.getSource(SKETCH) as GeoJSONSource | undefined)?.setData(data as never);
    },
    setMarker(p) {
      marker = p;
      (map.getSource(MARKER) as GeoJSONSource | undefined)?.setData(markerData() as never);
    },
    setLocation(l) {
      location = l;
      (map.getSource(LOCATION) as GeoJSONSource | undefined)?.setData(locationFeatures(l) as never);
    },
    setDrawingMode(on) {
      if (on) map.doubleClickZoom.disable();
      else map.doubleClickZoom.enable();
      map.getCanvas().style.cursor = on ? 'crosshair' : '';
    },
    hitTest(point): Hit[] {
      const ids = dataLayerIds();
      if (ids.length === 0) return [];
      const seen = new Set<string>();
      return map.queryRenderedFeatures([point.x, point.y], { layers: ids })
        .filter((f) => f.id !== undefined && !f.properties?.cluster)
        .map((f) => ({ sourceId: f.source, id: f.id as string | number, properties: (f.properties ?? {}) as Record<string, unknown> }))
        .filter((h) => {
          const k = `${h.sourceId}:${h.id}`;
          if (seen.has(k)) return false;
          seen.add(k);
          return true;
        });
    },
    getView: view,
    zoomBy(delta) {
      map.easeTo({ zoom: map.getZoom() + delta });
    },
    flyTo(p, zoom) {
      map.flyTo({ center: p, zoom: zoom ?? Math.max(map.getZoom(), 16), essential: false });
    },
    fitBounds(b) {
      map.fitBounds([[b[0], b[1]], [b[2], b[3]]], { padding: 48, maxZoom: 19 });
    },
    setTheme(t) {
      theme = t;
      if (!ready()) return;
      if (map.getLayer('gis-background')) map.setPaintProperty('gis-background', 'background-color', t.canvas);
      // Re-create the overlay with the new colours (cheap: the data stays in memory).
      for (const [id, l] of layers) {
        for (const lid of layerIds(id, l.kind)) if (map.getLayer(lid)) map.removeLayer(lid);
        if (map.getSource(id)) map.removeSource(id);
      }
      for (const lid of [`${SKETCH}-fill`, `${SKETCH}-line`, `${SKETCH}-point`, `${LOCATION}-accuracy`, `${LOCATION}-dot`, MARKER]) if (map.getLayer(lid)) map.removeLayer(lid);
      for (const sid of [SKETCH, LOCATION, MARKER]) if (map.getSource(sid)) map.removeSource(sid);
      addOverlay();
    },
    resize() {
      map.resize();
    },
    async exportPng(footer) {
      const src = map.getCanvas();
      const strip = Math.round(22 * (window.devicePixelRatio || 1));
      const out = document.createElement('canvas');
      out.width = src.width;
      out.height = src.height + strip;
      const ctx = out.getContext('2d');
      if (!ctx) throw new Error('CANVAS_2D_UNAVAILABLE');
      ctx.drawImage(src, 0, 0);
      ctx.fillStyle = theme.surface;
      ctx.fillRect(0, src.height, out.width, strip);
      ctx.fillStyle = theme.ink;
      ctx.font = `${Math.round(strip * 0.55)}px system-ui, sans-serif`;
      ctx.textBaseline = 'middle';
      ctx.fillText(footer, Math.round(strip * 0.4), src.height + strip / 2, out.width - strip);
      return new Promise<Blob>((resolve, reject) => out.toBlob((b) => (b ? resolve(b) : reject(new Error('PNG_EXPORT_FAILED'))), 'image/png'));
    },
    on(event, cb) {
      const set = listeners.get(event) ?? new Set();
      set.add(cb as (p: unknown) => void);
      listeners.set(event, set);
      return () => set.delete(cb as (p: unknown) => void);
    },
    destroy() {
      if (raf) cancelAnimationFrame(raf);
      if (moveRaf) cancelAnimationFrame(moveRaf);
      ro?.disconnect();
      listeners.clear();
      layers.clear();
      // Frees the WebGL context, workers' tiles and DOM listeners.
      map.remove();
    },
  };
}
