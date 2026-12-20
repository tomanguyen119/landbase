import { describe, expect, it } from 'vitest';
import { formatDegrees, formatDms, looksLikeCoordinates, parseAngle, parseLatLonPair } from './coords';
import { EARTH_RADIUS_M, formatAreaM2, formatDistance, haversineDistance, lineLength, polygonArea, ringPerimeter } from './measure';
import { metersPerPixel, scaleBar } from './scale';

const R = EARTH_RADIUS_M;
const deg = Math.PI / 180;

describe('geodesic measurement (WGS 84 lon/lat, spherical model)', () => {
  it('measures known great-circle distances', () => {
    expect(haversineDistance([0, 0], [1, 0])).toBeCloseTo(R * deg, 3); // 111 195,08 m
    expect(haversineDistance([0, 0], [0, 90])).toBeCloseTo((R * Math.PI) / 2, 3); // quarter meridian
    expect(haversineDistance([0, 0], [180, 0])).toBeCloseTo(R * Math.PI, 3); // antipode
    expect(haversineDistance([105.85, 21.03], [105.85, 21.03])).toBe(0);
    // One degree of longitude at 60°N is half of the equator's.
    expect(haversineDistance([0, 60], [1, 60]) / haversineDistance([0, 0], [1, 0])).toBeCloseTo(0.5, 3);
  });
  it('adds polyline segments', () => {
    expect(lineLength([[0, 0], [1, 0], [2, 0]])).toBeCloseTo(2 * R * deg, 3);
    expect(lineLength([[0, 0]])).toBe(0);
  });
  it('computes polygon area exactly for a 1° cell (R² Δλ (sin φ2 − sin φ1))', () => {
    const cell = (lat: number) => polygonArea([[105, lat], [106, lat], [106, lat + 1], [105, lat + 1]]);
    expect(cell(0)).toBeCloseTo(R * R * deg * Math.sin(deg), -2);
    expect(cell(21)).toBeCloseTo(R * R * deg * (Math.sin(22 * deg) - Math.sin(21 * deg)), -2);
    expect(cell(0) / 1e6).toBeCloseTo(12_364, -1); // ≈ 12 364 km²
  });
  it('is independent of orientation and of closing the ring; degenerate rings are 0', () => {
    const ring: [number, number][] = [[105.8, 21], [105.81, 21], [105.81, 21.01], [105.8, 21.01]];
    const a = polygonArea(ring);
    expect(polygonArea([...ring].reverse())).toBeCloseTo(a, 6);
    expect(polygonArea([...ring, ring[0]!])).toBeCloseTo(a, 6);
    expect(polygonArea(ring.slice(0, 2))).toBe(0);
    // ≈ 1,11 km × 1,04 km near Hà Nội
    expect(a / 1e6).toBeGreaterThan(1.1);
    expect(a / 1e6).toBeLessThan(1.2);
  });
  it('a ~100 m square is about one hectare', () => {
    const d = 100 / (R * deg);
    const a = polygonArea([[0, 0], [d, 0], [d, d], [0, d]]);
    expect(a).toBeGreaterThan(9_999);
    expect(a).toBeLessThan(10_001);
    expect(ringPerimeter([[0, 0], [d, 0], [d, d], [0, d]])).toBeCloseTo(400, 1);
  });
  it('formats m / km / m² / ha / km² with vi-VN separators', () => {
    expect(formatDistance(850.46)).toBe('850,5 m');
    expect(formatDistance(12_345.6)).toBe('12,346 km');
    expect(formatDistance(1_234_567)).toBe('1.234,6 km');
    expect(formatAreaM2(950)).toBe('950 m²');
    expect(formatAreaM2(12_345)).toBe('1,2345 ha');
    expect(formatAreaM2(250_000_000)).toBe('250 km²');
    expect(formatDistance(Number.NaN)).toBe('—');
  });
});

describe('coordinate parsing (WGS 84 degrees only)', () => {
  it('parses decimal degrees with dot or comma', () => {
    expect(parseAngle('21.0285', 'lat')).toEqual({ ok: true, value: 21.0285 });
    expect(parseAngle('-105,85', 'lon')).toEqual({ ok: true, value: -105.85 });
    expect(parseAngle('105.85 W', 'lon')).toEqual({ ok: true, value: -105.85 });
  });
  it('parses degrees-minutes-seconds with symbols or spaces', () => {
    const a = parseAngle(`21°01'42.6"N`, 'lat');
    expect(a.ok && a.value).toBeCloseTo(21.0285, 6);
    const b = parseAngle('105 51 15 E', 'lon');
    expect(b.ok && b.value).toBeCloseTo(105.854166, 5);
    const c = parseAngle(`S 8°30'`, 'lat');
    expect(c.ok && c.value).toBeCloseTo(-8.5, 6);
  });
  it('refuses wrong input instead of guessing', () => {
    expect(parseAngle('', 'lat')).toEqual({ ok: false, error: 'EMPTY' });
    expect(parseAngle('abc', 'lat')).toEqual({ ok: false, error: 'FORMAT' });
    expect(parseAngle('91', 'lat')).toEqual({ ok: false, error: 'RANGE' });
    expect(parseAngle('585000', 'lon')).toEqual({ ok: false, error: 'RANGE' }); // VN-2000 easting in metres
    expect(parseAngle(`21°61'`, 'lat')).toEqual({ ok: false, error: 'MINUTES' });
    expect(parseAngle(`21°01'60"`, 'lat')).toEqual({ ok: false, error: 'SECONDS' });
    expect(parseAngle('21 N', 'lon')).toEqual({ ok: false, error: 'HEMISPHERE' });
    expect(parseAngle('21.5 30', 'lat')).toEqual({ ok: false, error: 'FORMAT' });
    expect(parseAngle('-21 S', 'lat')).toEqual({ ok: false, error: 'FORMAT' });
  });
  it('parses a "latitude, longitude" pair in several separators', () => {
    for (const s of ['21.0285, 105.8542', '21,0285, 105,8542', '21.0285;105.8542', '21.0285,105.8542', '21.0285 105.8542', `21°01'42.6"N 105°51'15.1"E`]) {
      const p = parseLatLonPair(s);
      expect(p.ok, s).toBe(true);
      if (p.ok) {
        expect(p.lat).toBeCloseTo(21.0285, 3);
        expect(p.lon).toBeCloseTo(105.8542, 3);
      }
    }
    expect(parseLatLonPair('1180000, 585000')).toEqual({ ok: false, error: 'RANGE' });
    expect(parseLatLonPair('21.0285')).toEqual({ ok: false, error: 'FORMAT' });
    expect(looksLikeCoordinates('21.0285, 105.8542')).toBe(true);
    expect(looksLikeCoordinates('HN-001')).toBe(false);
    expect(looksLikeCoordinates('12 Lý Thái Tổ')).toBe(false);
  });
  it('formats decimal and DMS', () => {
    expect(formatDegrees(105.8542)).toBe('105,854200');
    expect(formatDms(21.0285, 'lat')).toBe(`21°01'42,6"N`);
    expect(formatDms(-105.5, 'lon')).toBe(`105°30'0,0"W`);
  });
});

describe('scale bar', () => {
  it('uses Web Mercator ground resolution and nice lengths', () => {
    expect(metersPerPixel(0, 0)).toBeCloseTo(78_271.517, 2);
    expect(metersPerPixel(60, 10)).toBeCloseTo(metersPerPixel(0, 10) / 2, 6);
    const s = scaleBar(1.2, 120); // 144 m fits → 100 m
    expect(s).toEqual({ px: 83, meters: 100, label: '100 m' });
    expect(scaleBar(30, 120).label).toBe('2 km');
    expect(scaleBar(0).px).toBe(0);
  });
});
