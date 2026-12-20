import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { FeatureCollection } from '../data/types';
import type { MapTheme } from './types';

/**
 * Wave 3 performance: the MapLibre adapter against a fake map (jsdom has no WebGL). Selection is feature-state only (no setData on click),
 * sources are reused across reloads, pointer moves are coalesced per frame, a click queries only our cluster layers, destroy frees everything.
 */
type Handler = (e?: unknown) => void;
class FakeSource {
  setData = vi.fn();
  getClusterExpansionZoom = vi.fn(async () => 14);
}
class FakeMap {
  static last: FakeMap;
  handlers = new Map<string, Handler[]>();
  sources = new Map<string, FakeSource>();
  layers = new Set<string>();
  canvas = document.createElement('canvas');
  setFeatureState = vi.fn();
  removeFeatureState = vi.fn();
  queryRenderedFeatures = vi.fn((): unknown[] => []);
  remove = vi.fn();
  resize = vi.fn();
  doubleClickZoom = { enable: vi.fn(), disable: vi.fn() };
  constructor() { FakeMap.last = this; }
  on(ev: string, h: Handler) { this.handlers.set(ev, [...(this.handlers.get(ev) ?? []), h]); return this; }
  fire(ev: string, e?: unknown) { (this.handlers.get(ev) ?? []).forEach((h) => h(e)); }
  isStyleLoaded() { return true; }
  getCanvas() { return this.canvas; }
  addControl() { return this; }
  addSource(id: string) { this.sources.set(id, new FakeSource()); }
  getSource(id: string) { return this.sources.get(id); }
  removeSource(id: string) { this.sources.delete(id); }
  addLayer(l: { id: string }) { this.layers.add(l.id); }
  getLayer(id: string) { return this.layers.has(id) ? { id } : undefined; }
  removeLayer(id: string) { this.layers.delete(id); }
  setLayoutProperty() {}
  setPaintProperty() {}
  getCenter() { return { lng: 105.8, lat: 21 }; }
  getZoom() { return 14; }
  getBearing() { return 0; }
  getBounds() { return { getWest: () => 105, getSouth: () => 20, getEast: () => 106, getNorth: () => 22 }; }
}
vi.mock('maplibre-gl', () => ({ Map: FakeMap, NavigationControl: class {}, setWorkerUrl: vi.fn() }));
vi.mock('maplibre-gl/dist/maplibre-gl.css', () => ({}));
vi.mock('maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url', () => ({ default: '/assets/maplibre-gl-worker.js' }));

const theme: MapTheme = { canvas: 'c', surface: 's', line: 'l', ink: 'i', accent: 'a', primary: 'p', warning: 'w', danger: 'd' };
const fc = (n: number): FeatureCollection => ({ type: 'FeatureCollection',
  features: Array.from({ length: n }, (_, i) => ({ type: 'Feature', geometry: { type: 'Point', coordinates: [105.8, 21] }, properties: { id: i } })) });
const ev = (x: number) => ({ lngLat: { lng: 105 + x / 1000, lat: 21 }, point: { x, y: 0 }, originalEvent: {} });

let frames: FrameRequestCallback[] = [];
beforeEach(() => {
  frames = [];
  vi.stubGlobal('requestAnimationFrame', (cb: FrameRequestCallback) => frames.push(cb));
  vi.stubGlobal('cancelAnimationFrame', vi.fn());
});
afterEach(() => vi.unstubAllGlobals());
const flushFrames = () => { const f = frames; frames = []; f.forEach((cb) => cb(0)); };

async function engine() {
  const { createMaplibreEngine } = await import('./maplibreEngine');
  const e = createMaplibreEngine(document.createElement('div'), { initialView: { center: [105.8, 21], zoom: 12 }, theme, basemap: null, ariaLabel: 'Bản đồ' });
  FakeMap.last.fire('style.load');
  return { e, map: FakeMap.last };
}

describe('MapLibre engine (fake map)', () => {
  it('reuses the source on reload (setData) and selects through feature-state without touching the data', async () => {
    const { e, map } = await engine();
    e.setData('parcels', fc(3), 'polygon', 'id');
    const src = map.sources.get('parcels')!;
    expect(map.layers.has('parcels-fill')).toBe(true);
    e.setData('parcels', fc(5), 'polygon', 'id'); // next bbox round
    expect(map.sources.get('parcels')).toBe(src);
    expect(src.setData).toHaveBeenCalledTimes(1);
    e.setSelection('parcels', [2]);
    e.setSelection('parcels', [1, 4]);
    expect(src.setData).toHaveBeenCalledTimes(1); // no data reload for a selection
    expect(map.setFeatureState).toHaveBeenLastCalledWith({ source: 'parcels', id: 4 }, { selected: true });
    expect(map.removeFeatureState).toHaveBeenCalledWith({ source: 'parcels' });
  });

  it('coalesces pointer moves to one event per frame and drops a pending move after the pointer leaves', async () => {
    const { e, map } = await engine();
    const moves = vi.fn(), leaves = vi.fn();
    e.on('pointermove', moves);
    e.on('pointerleave', leaves);
    for (let x = 0; x < 20; x++) map.fire('mousemove', ev(x));
    expect(moves).not.toHaveBeenCalled();
    flushFrames();
    expect(moves).toHaveBeenCalledTimes(1);
    expect(moves.mock.calls[0]![0]).toMatchObject({ point: { x: 19, y: 0 } }); // the latest position
    map.fire('mousemove', ev(30));
    map.fire('mouseout');
    flushFrames();
    expect(leaves).toHaveBeenCalledTimes(1);
    expect(moves).toHaveBeenCalledTimes(1);
  });

  it('a click queries only visible cluster layers, and none when there are no point layers', async () => {
    const { e, map } = await engine();
    const clicks = vi.fn();
    e.on('click', clicks);
    e.setData('parcels', fc(1), 'polygon', 'id');
    map.fire('click', ev(1));
    expect(map.queryRenderedFeatures).not.toHaveBeenCalled();
    expect(clicks).toHaveBeenCalledTimes(1);
    e.setData('wells', fc(2), 'point', 'id');
    map.fire('click', ev(2));
    expect(map.queryRenderedFeatures).toHaveBeenLastCalledWith({ x: 2, y: 0 }, { layers: ['wells-cluster'] });
    e.setVisible('wells', false);
    map.queryRenderedFeatures.mockClear();
    map.fire('click', ev(3));
    expect(map.queryRenderedFeatures).not.toHaveBeenCalled();
  });

  it('destroy removes the map, stops listeners and pending frames', async () => {
    const { e, map } = await engine();
    const moves = vi.fn();
    e.on('pointermove', moves);
    map.fire('mousemove', ev(1));
    e.destroy();
    expect(map.remove).toHaveBeenCalledTimes(1);
    expect(cancelAnimationFrame).toHaveBeenCalled();
    flushFrames();
    expect(moves).not.toHaveBeenCalled();
  });
});
