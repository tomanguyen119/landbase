import { describe, expect, it, vi } from 'vitest';
import { featureBbox, isAcceptedCrs, pointInRing, validateFeatureCollection } from './crs';
import { loadSources, totalRejected } from './loader';
import { loadMapConfig, parseMapConfig } from './mapConfig';
import { GIS_MENU_PERMISSIONS, layerGroups, permittedSources, SPATIAL_SOURCES } from './registry';
import type { Feature, FeatureCollection, SpatialSource } from './types';

const poly = (coords: number[][]): Feature => ({ type: 'Feature', geometry: { type: 'Polygon', coordinates: [coords] }, properties: { id: 1 } });
const fc = (...features: Feature[]): FeatureCollection => ({ type: 'FeatureCollection', features });
const hanoi = poly([[105.8, 21], [105.81, 21], [105.81, 21.01], [105.8, 21]]);
// VN-2000 / TM-3 (kinh tuyến trục 105°45') in metres – must never be drawn as degrees.
const vn2000 = poly([[585_000, 2_325_000], [585_100, 2_325_000], [585_100, 2_325_100], [585_000, 2_325_000]]);

describe('CRS validator (draw only declared WGS 84 within range)', () => {
  it('accepts EPSG:4326 / CRS84 in range', () => {
    expect(isAcceptedCrs('EPSG:4326')).toBe(true);
    expect(isAcceptedCrs('urn:ogc:def:crs:OGC:1.3:CRS84')).toBe(true);
    const v = validateFeatureCollection('EPSG:4326', fc(hanoi));
    expect(v).toEqual({ features: [hanoi], rejected: 0, reasons: {} });
  });
  it('rejects everything when the CRS is missing or not WGS 84 – never reprojects', () => {
    expect(validateFeatureCollection(null, fc(hanoi, hanoi))).toEqual({ features: [], rejected: 2, reasons: { CRS_MISSING: 2 } });
    expect(validateFeatureCollection('EPSG:3405', fc(vn2000))).toEqual({ features: [], rejected: 1, reasons: { CRS_NOT_ACCEPTED: 1 } });
    expect(validateFeatureCollection('EPSG:4756', fc(hanoi)).rejected).toBe(1); // VN-2000 geographic: in range, still refused
    expect(isAcceptedCrs('EPSG:3857')).toBe(false);
  });
  it('rejects projected metres declared as 4326, and a conflicting embedded crs', () => {
    expect(validateFeatureCollection('EPSG:4326', fc(hanoi, vn2000))).toEqual({ features: [hanoi], rejected: 1, reasons: { OUT_OF_RANGE: 1 } });
    const legacy = { ...fc(hanoi), crs: { type: 'name', properties: { name: 'urn:ogc:def:crs:EPSG::3405' } } };
    expect(validateFeatureCollection('EPSG:4326', legacy).reasons).toEqual({ CRS_MISMATCH: 1 });
  });
  it('rejects invalid geometry and non-collections', () => {
    const bad = [{ type: 'Feature', geometry: null, properties: {} }, { type: 'Feature', geometry: { type: 'Polygon', coordinates: [] }, properties: {} },
      { type: 'Feature', geometry: { type: 'Point', coordinates: ['a', 1] }, properties: {} }] as unknown as Feature[];
    const v = validateFeatureCollection('EPSG:4326', fc(...bad));
    expect(v.features).toEqual([]);
    expect(v.reasons).toEqual({ INVALID_GEOMETRY: 2, OUT_OF_RANGE: 1 });
    expect(validateFeatureCollection('EPSG:4326', 'oops')).toEqual({ features: [], rejected: 0, reasons: {} });
  });
  it('bbox and point-in-ring helpers', () => {
    expect(featureBbox(hanoi)).toEqual([105.8, 21, 105.81, 21.01]);
    const ring: [number, number][] = [[0, 0], [2, 0], [2, 2], [0, 2]];
    expect(pointInRing([1, 1], ring)).toBe(true);
    expect(pointInRing([3, 1], ring)).toBe(false);
  });
});

const source = (id: string, perms: string[], extra: Partial<SpatialSource> = {}): SpatialSource => ({
  id, group: 'PARCEL', titleKey: 'gis.groups.PARCEL', permissions: perms, crs: 'EPSG:4326', geometry: 'polygon', idProperty: 'id',
  fetch: async () => fc(hanoi), ...extra,
});

describe('layer registry and visibility', () => {
  it('registers no production source while no spatial API exists', () => {
    expect(SPATIAL_SOURCES).toEqual([]);
    expect(layerGroups(SPATIAL_SOURCES, GIS_MENU_PERMISSIONS)).toEqual([]);
  });
  it('shows a layer only with data AND permission, groups in fixed order', () => {
    const s = [source('parcels', ['land.parcel.view']), source('projects', ['prj.project.view'], { group: 'PROJECT' }),
      source('boundaries', ['land.parcel.view'], { group: 'ADMIN_BOUNDARY' })];
    expect(permittedSources(s, ['prj.project.view']).map((x) => x.id)).toEqual(['projects']);
    expect(layerGroups(s, ['land.parcel.view', 'prj.project.view']).map((g) => g.group)).toEqual(['PARCEL', 'ADMIN_BOUNDARY', 'PROJECT']);
    expect(layerGroups(s, [])).toEqual([]);
  });
});

describe('bbox loader', () => {
  it('skips sources below their zoom, validates, caps and reports errors', async () => {
    const fetchSpy = vi.fn(async () => fc(hanoi, hanoi, vn2000));
    const loads = await loadSources([
      source('a', [], { fetch: fetchSpy, maxFeatures: 1 }),
      source('b', [], { minZoom: 14 }),
      source('c', [], { fetch: async () => { throw new Error('boom'); } }),
    ], [105, 20, 106, 22], 12, new AbortController().signal);
    expect(fetchSpy).toHaveBeenCalledWith([105, 20, 106, 22], 12, expect.any(AbortSignal));
    expect(loads[0]).toMatchObject({ status: 'OK', rejected: 1, truncated: true });
    expect(loads[0]!.status === 'OK' && loads[0]!.features).toHaveLength(1);
    expect(loads[1]).toEqual({ sourceId: 'b', status: 'ZOOM_IN', minZoom: 14 });
    expect(loads[2]!.status).toBe('ERROR');
    expect(totalRejected(loads)).toBe(1);
  });
});

describe('map-config.json', () => {
  const ok = { id: 'street', name: 'Đường phố', kind: 'street', type: 'raster', tiles: ['https://t.example.vn/{z}/{x}/{y}.png'], attribution: '© Nhà cung cấp' };
  it('keeps valid basemaps and the initial view', () => {
    const c = parseMapConfig({ initialView: { center: [105.85, 21.03], zoom: 11 }, basemaps: [ok,
      { id: 'vec', name: 'Vector', type: 'vector', style: '/styles/basic.json', attribution: 'A', maxZoom: 20 }] });
    expect(c.problems).toEqual([]);
    expect(c.initialView).toEqual({ center: [105.85, 21.03], zoom: 11 });
    expect(c.basemaps).toEqual([
      { id: 'street', name: 'Đường phố', kind: 'street', type: 'raster', tiles: ok.tiles, tileSize: 256, attribution: '© Nhà cung cấp', maxZoom: 19 },
      { id: 'vec', name: 'Vector', kind: 'other', type: 'vector', style: '/styles/basic.json', tileSize: 512, attribution: 'A', maxZoom: 20 },
    ]);
  });
  it('drops entries without attribution, with unsafe or incomplete URLs, duplicates and unknown types', () => {
    const c = parseMapConfig({ initialView: { center: [600000, 2300000], zoom: 3 }, basemaps: [
      { ...ok, attribution: '' }, { ...ok, id: 'b', tiles: ['http://t.example.vn/{z}/{x}/{y}.png'] }, { ...ok, id: 'c', tiles: ['https://t.example.vn/tile.png'] },
      { ...ok, id: 'd', tiles: ['javascript:alert(1)/{z}{x}{y}'] }, ok, ok, { ...ok, id: 'e', type: 'wms' }, { ...ok, id: 'BAD ID' }] });
    expect(c.basemaps.map((b) => b.id)).toEqual(['street']);
    expect(c.problems).toEqual(['basemaps[0]: ATTRIBUTION', 'basemaps[1]: TILES', 'basemaps[2]: TILES', 'basemaps[3]: TILES', 'basemaps[5]: DUPLICATE_ID',
      'basemaps[6]: TYPE', 'basemaps[7]: ID', 'INITIAL_VIEW']);
    expect(parseMapConfig([]).problems).toEqual(['NOT_AN_OBJECT']);
  });
  it('treats a missing file or the SPA index.html fallback as "not configured"', async () => {
    const res = (status: number, type: string, body: unknown) => async () => new Response(typeof body === 'string' ? body : JSON.stringify(body), { status, headers: { 'content-type': type } });
    expect(await loadMapConfig(res(404, 'text/plain', 'nf') as typeof fetch)).toMatchObject({ basemaps: [], problems: [] });
    expect(await loadMapConfig(res(200, 'text/html', '<!doctype html>') as typeof fetch)).toMatchObject({ basemaps: [] });
    expect((await loadMapConfig(res(200, 'application/json', { basemaps: [ok] }) as typeof fetch)).basemaps).toHaveLength(1);
    expect(await loadMapConfig((async () => { throw new Error('offline'); }) as typeof fetch)).toMatchObject({ basemaps: [] });
  });
});
