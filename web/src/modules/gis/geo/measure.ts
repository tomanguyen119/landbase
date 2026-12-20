/**
 * Geodesic measurement on WGS 84 longitude / latitude (ADR-110). A sphere of the mean Earth radius (IUGG R1 = 6 371 008,8 m) is used: the
 * error against the WGS 84 ellipsoid stays below about 0,5 % – enough to measure on screen, never a substitute for a cadastral survey.
 * Input positions are [longitude, latitude] in degrees, exactly as drawn: nothing is reprojected.
 */
export type LonLat = readonly [lon: number, lat: number];

export const EARTH_RADIUS_M = 6_371_008.8;
const rad = (d: number) => (d * Math.PI) / 180;

/** Great-circle distance (haversine) in metres. */
export function haversineDistance(a: LonLat, b: LonLat): number {
  const dLat = rad(b[1] - a[1]);
  const dLon = rad(b[0] - a[0]);
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(rad(a[1])) * Math.cos(rad(b[1])) * Math.sin(dLon / 2) ** 2;
  return 2 * EARTH_RADIUS_M * Math.asin(Math.min(1, Math.sqrt(h)));
}

/** Length of a polyline in metres (sum of its segments). */
export function lineLength(points: readonly LonLat[]): number {
  let total = 0;
  for (let i = 1; i < points.length; i++) total += haversineDistance(points[i - 1]!, points[i]!);
  return total;
}

/**
 * Area of a simple polygon ring on the sphere, in m² (Chamberlain & Duquette, "Some algorithms for polygons on a sphere", JPL 2007 – the
 * formula OpenLayers and Turf use). The ring may be open or closed; orientation does not matter. Fewer than three distinct points → 0.
 */
export function polygonArea(ring: readonly LonLat[]): number {
  const pts = ring.length > 1 && ring[0]![0] === ring[ring.length - 1]![0] && ring[0]![1] === ring[ring.length - 1]![1] ? ring.slice(0, -1) : ring;
  if (pts.length < 3) return 0;
  let sum = 0;
  for (let i = 0; i < pts.length; i++) {
    const p1 = pts[i]!;
    const p2 = pts[(i + 1) % pts.length]!;
    sum += rad(p2[0] - p1[0]) * (2 + Math.sin(rad(p1[1])) + Math.sin(rad(p2[1])));
  }
  return Math.abs((sum * EARTH_RADIUS_M * EARTH_RADIUS_M) / 2);
}

/** Perimeter of a ring in metres (closed back to the first point). */
export function ringPerimeter(ring: readonly LonLat[]): number {
  if (ring.length < 2) return 0;
  const first = ring[0]!;
  const last = ring[ring.length - 1]!;
  const closed = first[0] === last[0] && first[1] === last[1] ? ring : [...ring, first];
  return lineLength(closed);
}

const fmt = (digits: number) => new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 0, maximumFractionDigits: digits });

/** "850,5 m" below one kilometre, "12,35 km" above (vi-VN separators). */
export function formatDistance(m: number): string {
  if (!Number.isFinite(m)) return '—';
  return m < 1000 ? `${fmt(1).format(m)} m` : `${fmt(m < 100_000 ? 3 : 1).format(m / 1000)} km`;
}

/** "950 m²" below one hectare, "1,2345 ha" up to 100 km², "km²" above. */
export function formatAreaM2(m2: number): string {
  if (!Number.isFinite(m2)) return '—';
  if (m2 < 10_000) return `${fmt(1).format(m2)} m²`;
  if (m2 < 100_000_000) return `${fmt(4).format(m2 / 10_000)} ha`;
  return `${fmt(2).format(m2 / 1_000_000)} km²`;
}
