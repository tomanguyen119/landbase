import { describe, expect, it, vi } from 'vitest';
import { validateFeatureCollection } from './crs';
import { loadSources } from './loader';
import { MAX_FEATURES_PER_SOURCE, type Feature, type FeatureCollection, type SpatialSource } from './types';

/**
 * Wave 3 performance (20-PERFORMANCE-REPORT.md): synthetic benchmark of the CRS policy on 100,000 parcels and the loader's cap / abort
 * behaviour. Budgets are loose (shared CI machines); the measured time is printed for the report.
 */
const parcel = (i: number): Feature => {
  const x = 105.5 + (i % 1000) * 0.0005, y = 20.9 + Math.floor(i / 1000) * 0.0005;
  return { type: 'Feature', id: i, properties: { id: i, code: `TĐ-${i}` },
    geometry: { type: 'Polygon', coordinates: [[[x, y], [x + 0.0004, y], [x + 0.0004, y + 0.0004], [x, y + 0.0004], [x, y]]] } };
};
const collection = (n: number): FeatureCollection => ({ type: 'FeatureCollection', features: Array.from({ length: n }, (_, i) => parcel(i)) });
const log = (what: string, ms: number) => console.info(`[perf] ${what}: ${ms.toFixed(1)} ms`);

describe('GIS data performance', () => {
  it('validates 100,000 WGS 84 polygons within the budget and keeps the policy (one bad feature refused)', () => {
    const fc = collection(100_000);
    // one projected (VN-2000 metres) polygon hidden in the middle must still be refused
    fc.features[50_000] = { ...parcel(0), geometry: { type: 'Polygon', coordinates: [[[585_000, 2_325_000], [585_100, 2_325_000], [585_000, 2_325_100], [585_000, 2_325_000]]] } };
    validateFeatureCollection('EPSG:4326', collection(1000)); // warm-up
    const t0 = performance.now();
    const v = validateFeatureCollection('EPSG:4326', fc);
    const ms = performance.now() - t0;
    log('CRS validation of 100,000 polygons (5 positions each)', ms);
    expect(v.features).toHaveLength(99_999);
    expect(v.reasons).toEqual({ OUT_OF_RANGE: 1 });
    expect(ms).toBeLessThan(1500);
  });

  it('caps a source at MAX_FEATURES_PER_SOURCE and reports truncation and the refused count over all features', async () => {
    const fc = collection(MAX_FEATURES_PER_SOURCE + 10);
    fc.features[3] = { ...parcel(3), geometry: null as never };
    const src: SpatialSource = { id: 'p', group: 'PARCEL', titleKey: 'gis.groups.PARCEL', permissions: [], crs: 'EPSG:4326', geometry: 'polygon',
      idProperty: 'id', fetch: async () => fc };
    const t0 = performance.now();
    const [r] = await loadSources([src], [105, 20, 107, 22], 14, new AbortController().signal);
    log(`loadSources ${MAX_FEATURES_PER_SOURCE + 10} features (validate + cap)`, performance.now() - t0);
    expect(r).toMatchObject({ status: 'OK', truncated: true, rejected: 1, reasons: { INVALID_GEOMETRY: 1 } });
    expect(r!.status === 'OK' && r!.features.length).toBe(MAX_FEATURES_PER_SOURCE);
  });

  it('a superseded round does not validate the stale response', async () => {
    const ac = new AbortController();
    const fc = collection(10);
    const spy = vi.fn(async () => { ac.abort(); return fc; }); // the view moved while the request was in flight
    const src: SpatialSource = { id: 'p', group: 'PARCEL', titleKey: 'gis.groups.PARCEL', permissions: [], crs: 'EPSG:4326', geometry: 'polygon',
      idProperty: 'id', fetch: spy };
    const [r] = await loadSources([src], [105, 20, 107, 22], 14, ac.signal);
    expect(spy).toHaveBeenCalledWith([105, 20, 107, 22], 14, ac.signal);
    expect(r!.status).toBe('ERROR');
  });

  it('does not fetch below the source minimum zoom', async () => {
    const spy = vi.fn(async () => collection(1));
    const src: SpatialSource = { id: 'p', group: 'PARCEL', titleKey: 'gis.groups.PARCEL', permissions: [], crs: 'EPSG:4326', geometry: 'polygon',
      idProperty: 'id', minZoom: 14, fetch: spy };
    const [r] = await loadSources([src], [105, 20, 107, 22], 10, new AbortController().signal);
    expect(r).toEqual({ sourceId: 'p', status: 'ZOOM_IN', minZoom: 14 });
    expect(spy).not.toHaveBeenCalled();
  });
});
