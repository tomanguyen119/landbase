import type { FeatureCollection } from '../data/types';
import { EARTH_RADIUS_M, type LonLat } from './measure';

/**
 * "Vị trí của tôi" (wave 2, mobile): the device position from the browser Geolocation API, asked ONLY when the user taps the control.
 * The W3C Geolocation API returns WGS 84 latitude / longitude in degrees and the accuracy radius in metres – the map's own CRS, so nothing
 * is reprojected. The position stays in the browser: it is drawn on the map and never sent to the LandCore server.
 */
export type LocateFailure = 'unsupported' | 'insecure' | 'policy' | 'denied' | 'unavailable' | 'timeout';
export type MyLocation = { lon: number; lat: number; accuracy: number; timestamp: number };
export type LocateResult = ({ ok: true } & MyLocation) | { ok: false; reason: LocateFailure };

/** One fresh fix, high accuracy (GPS on phones), at most 15 s. */
export const LOCATE_OPTIONS: PositionOptions = { enableHighAccuracy: true, timeout: 15_000, maximumAge: 0 };

type GeoLike = Pick<Geolocation, 'getCurrentPosition'>;

const defaultGeo = (): GeoLike | undefined => (typeof navigator !== 'undefined' && 'geolocation' in navigator ? navigator.geolocation : undefined);
const defaultSecure = () => typeof window === 'undefined' || window.isSecureContext !== false;

type PolicyLike = { allowsFeature?: (feature: string) => boolean };
/**
 * False when the server's Permissions-Policy header forbids geolocation (the browser would then answer "denied" without asking, and the
 * user would wrongly think they blocked it). Read where the browser exposes it (Chromium); elsewhere assume allowed.
 */
export function policyAllows(doc: unknown = typeof document === 'undefined' ? undefined : document): boolean {
  const d = doc as { permissionsPolicy?: PolicyLike; featurePolicy?: PolicyLike } | undefined;
  const policy = d?.permissionsPolicy ?? d?.featurePolicy;
  try {
    return typeof policy?.allowsFeature === 'function' ? policy.allowsFeature('geolocation') !== false : true;
  } catch {
    return true;
  }
}

/** GeolocationPositionError codes (1 denied, 2 unavailable, 3 timeout) → our reasons. */
export function failureOf(code: number): LocateFailure {
  return code === 1 ? 'denied' : code === 3 ? 'timeout' : 'unavailable';
}

/** Asks the browser once for the current position. Never rejects; an implausible reading counts as "unavailable". */
export function locate(geo: GeoLike | undefined = defaultGeo(), secure: boolean = defaultSecure(), allowed: boolean = policyAllows()): Promise<LocateResult> {
  if (!secure) return Promise.resolve({ ok: false, reason: 'insecure' });
  if (!geo || typeof geo.getCurrentPosition !== 'function') return Promise.resolve({ ok: false, reason: 'unsupported' });
  if (!allowed) return Promise.resolve({ ok: false, reason: 'policy' });
  return new Promise((resolve) => {
    try {
      geo.getCurrentPosition(
        (p) => {
          const { longitude: lon, latitude: lat, accuracy } = p.coords;
          const valid = Number.isFinite(lon) && Number.isFinite(lat) && Math.abs(lat) <= 90 && Math.abs(lon) <= 180 && Number.isFinite(accuracy) && accuracy >= 0;
          resolve(valid ? { ok: true, lon, lat, accuracy, timestamp: p.timestamp } : { ok: false, reason: 'unavailable' });
        },
        (e) => resolve({ ok: false, reason: failureOf(e?.code ?? 2) }),
        LOCATE_OPTIONS,
      );
    } catch {
      resolve({ ok: false, reason: 'unavailable' });
    }
  });
}

const rad = (d: number) => (d * Math.PI) / 180;
const deg = (r: number) => (r * 180) / Math.PI;

/** The point at a distance (m) and bearing (degrees from north) on the sphere – the standard "destination point" formula. */
export function destination([lon, lat]: LonLat, distanceM: number, bearingDeg: number): [number, number] {
  const d = distanceM / EARTH_RADIUS_M;
  const b = rad(bearingDeg);
  const p1 = rad(lat);
  const l1 = rad(lon);
  const p2 = Math.asin(Math.sin(p1) * Math.cos(d) + Math.cos(p1) * Math.sin(d) * Math.cos(b));
  const l2 = l1 + Math.atan2(Math.sin(b) * Math.sin(d) * Math.cos(p1), Math.cos(d) - Math.sin(p1) * Math.sin(p2));
  return [((deg(l2) + 540) % 360) - 180, deg(p2)];
}

/** Accuracy circle (closed ring, `steps` vertices) around the position, in WGS 84 degrees – a display aid only. */
export function accuracyRing(center: LonLat, radiusM: number, steps = 64): [number, number][] {
  const r = Math.max(0, radiusM);
  const ring: [number, number][] = [];
  for (let i = 0; i < steps; i++) ring.push(destination(center, r, (360 * i) / steps));
  ring.push(ring[0]!);
  return ring;
}

/** The overlay drawn by the engine: the accuracy polygon and the point (kind property tells them apart). */
export function locationFeatures(loc: { lngLat: [number, number]; accuracyM: number } | null): FeatureCollection {
  if (!loc) return { type: 'FeatureCollection', features: [] };
  return {
    type: 'FeatureCollection',
    features: [
      { type: 'Feature', geometry: { type: 'Polygon', coordinates: [accuracyRing(loc.lngLat, loc.accuracyM)] }, properties: { kind: 'accuracy' } },
      { type: 'Feature', geometry: { type: 'Point', coordinates: loc.lngLat }, properties: { kind: 'position' } },
    ],
  };
}

/** A zoom that shows the whole accuracy circle on a phone screen: 18 for ≤ 20 m, one level less per doubling, never below 12. */
export function zoomForAccuracy(accuracyM: number): number {
  if (!Number.isFinite(accuracyM) || accuracyM <= 20) return 18;
  return Math.max(12, Math.round(18 - Math.log2(accuracyM / 20)));
}

/** "±12 m" / "±1,4 km" (vi-VN). */
export function formatAccuracy(m: number): string {
  if (m < 1000) return `±${Math.round(m).toLocaleString('vi-VN')} m`;
  return `±${(m / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} km`;
}
