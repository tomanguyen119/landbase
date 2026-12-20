import { describe, expect, it, vi } from 'vitest';
import { accuracyRing, destination, failureOf, policyAllows, formatAccuracy, LOCATE_OPTIONS, locate, locationFeatures, zoomForAccuracy } from './locate';
import { haversineDistance } from './measure';

const position = (lon: number, lat: number, accuracy: number) => ({ coords: { longitude: lon, latitude: lat, accuracy }, timestamp: 1_700_000_000_000 }) as GeolocationPosition;
const geoOk = (p: GeolocationPosition) => ({ getCurrentPosition: vi.fn((ok: PositionCallback, _err?: PositionErrorCallback | null, _o?: PositionOptions) => ok(p)) });
const geoFail = (code: number) => ({ getCurrentPosition: vi.fn((_ok: PositionCallback, err?: PositionErrorCallback | null) => err?.({ code } as GeolocationPositionError)) });

describe('locate (Vị trí của tôi)', () => {
  it('returns the WGS 84 position as given, asking once with high accuracy and a timeout', async () => {
    const geo = geoOk(position(105.8542, 21.0285, 12));
    await expect(locate(geo, true)).resolves.toEqual({ ok: true, lon: 105.8542, lat: 21.0285, accuracy: 12, timestamp: 1_700_000_000_000 });
    expect(geo.getCurrentPosition).toHaveBeenCalledTimes(1);
    expect(geo.getCurrentPosition.mock.calls[0]![2]).toEqual(LOCATE_OPTIONS);
    expect(LOCATE_OPTIONS).toMatchObject({ enableHighAccuracy: true, timeout: 15_000 });
  });

  it('maps denied / unavailable / timeout errors', async () => {
    await expect(locate(geoFail(1), true)).resolves.toEqual({ ok: false, reason: 'denied' });
    await expect(locate(geoFail(2), true)).resolves.toEqual({ ok: false, reason: 'unavailable' });
    await expect(locate(geoFail(3), true)).resolves.toEqual({ ok: false, reason: 'timeout' });
    expect(failureOf(99)).toBe('unavailable');
  });

  it('reports unsupported and insecure contexts without calling the API', async () => {
    await expect(locate(undefined, true)).resolves.toEqual({ ok: false, reason: 'unsupported' });
    const geo = geoOk(position(1, 1, 1));
    await expect(locate(geo, false)).resolves.toEqual({ ok: false, reason: 'insecure' });
    expect(geo.getCurrentPosition).not.toHaveBeenCalled();
  });

  it('detects a Permissions-Policy that forbids geolocation (no prompt, its own message)', async () => {
    const geo = geoOk(position(1, 1, 1));
    await expect(locate(geo, true, false)).resolves.toEqual({ ok: false, reason: 'policy' });
    expect(geo.getCurrentPosition).not.toHaveBeenCalled();
    expect(policyAllows({ permissionsPolicy: { allowsFeature: (f: string) => f !== 'geolocation' } })).toBe(false);
    expect(policyAllows({ featurePolicy: { allowsFeature: () => true } })).toBe(true);
    expect(policyAllows({})).toBe(true);
    expect(policyAllows(undefined)).toBe(true);
  });

  it('treats implausible readings and a throwing API as unavailable', async () => {
    await expect(locate(geoOk(position(200, 21, 5)), true)).resolves.toEqual({ ok: false, reason: 'unavailable' });
    await expect(locate(geoOk(position(105, 21, Number.NaN)), true)).resolves.toEqual({ ok: false, reason: 'unavailable' });
    await expect(locate({ getCurrentPosition: () => { throw new Error('x'); } }, true)).resolves.toEqual({ ok: false, reason: 'unavailable' });
  });
});

describe('accuracy circle', () => {
  it('puts every vertex at the accuracy radius from the centre (sphere) and closes the ring', () => {
    const c = [105.8542, 21.0285] as const;
    const ring = accuracyRing(c, 50, 32);
    expect(ring).toHaveLength(33);
    expect(ring[0]).toEqual(ring[32]);
    for (const p of ring) expect(Math.abs(haversineDistance(c, p) - 50)).toBeLessThan(0.01);
    const north = destination(c, 1000, 0);
    expect(north[0]).toBeCloseTo(c[0], 9);
    expect(north[1]).toBeGreaterThan(c[1]);
  });

  it('builds the overlay: accuracy polygon + position point, empty when hidden', () => {
    const fc = locationFeatures({ lngLat: [105.85, 21.03], accuracyM: 30 });
    expect(fc.features.map((f) => f.properties?.kind)).toEqual(['accuracy', 'position']);
    expect(fc.features[1]!.geometry).toEqual({ type: 'Point', coordinates: [105.85, 21.03] });
    expect(locationFeatures(null).features).toEqual([]);
  });

  it('chooses a zoom that fits the circle and formats the accuracy', () => {
    expect(zoomForAccuracy(5)).toBe(18);
    expect(zoomForAccuracy(80)).toBe(16);
    expect(zoomForAccuracy(1e7)).toBe(12);
    expect(formatAccuracy(12.4)).toBe('±12 m');
    expect(formatAccuracy(1450)).toBe('±1,5 km');
  });
});
