import type { Feature, FeatureCollection, Position } from './types';

/**
 * CRS policy (ADR-110, docs/design/ui-transformation/12-GIS-WORKSPACE.md §4): only geometry whose source DECLARES WGS 84 longitude/latitude
 * (EPSG:4326 / OGC CRS84) and whose every position lies in the valid longitude/latitude range is drawn. Everything else is refused and counted
 * – never reprojected, never guessed. VN-2000 (EPSG:3405…, EPSG:9205…, local meridians) stays off the map until the backend serves geometry
 * converted by an approved procedure (BQ in the ADR).
 */
const ACCEPTED = new Set(['EPSG:4326', 'URN:OGC:DEF:CRS:EPSG::4326', 'URN:OGC:DEF:CRS:OGC:1.3:CRS84', 'URN:OGC:DEF:CRS:OGC::CRS84', 'OGC:CRS84', 'CRS84',
  'HTTP://WWW.OPENGIS.NET/DEF/CRS/EPSG/0/4326', 'HTTP://WWW.OPENGIS.NET/DEF/CRS/OGC/1.3/CRS84']);

export const isAcceptedCrs = (crs: string | null | undefined) => !!crs && ACCEPTED.has(crs.trim().toUpperCase());

export type RejectReason = 'CRS_MISSING' | 'CRS_NOT_ACCEPTED' | 'CRS_MISMATCH' | 'OUT_OF_RANGE' | 'INVALID_GEOMETRY';
export type Validated = { features: Feature[]; rejected: number; reasons: Partial<Record<RejectReason, number>> };

const validPosition = (p: unknown): boolean =>
  Array.isArray(p) && p.length >= 2 && p.slice(0, 2).every((v) => typeof v === 'number' && Number.isFinite(v))
  && Math.abs(p[0] as number) <= 180 && Math.abs(p[1] as number) <= 90;

/** Every position of a geometry; null when the structure is not GeoJSON. */
function positions(g: unknown): unknown[] | null {
  if (!g || typeof g !== 'object') return null;
  const { type, coordinates } = g as { type?: unknown; coordinates?: unknown };
  const depth = ({ Point: 0, MultiPoint: 1, LineString: 1, MultiLineString: 2, Polygon: 2, MultiPolygon: 3 } as Record<string, number>)[String(type)];
  if (depth === undefined) return null;
  let level: unknown[] = [coordinates];
  for (let i = 0; i < depth; i++) {
    if (!level.every(Array.isArray)) return null;
    level = (level as unknown[][]).flat();
  }
  if (level.length === 0) return null;
  return level;
}

/** The legacy GeoJSON 2008 "crs" member of a collection, if any (RFC 7946 removed it; some servers still send it). */
function embeddedCrs(raw: Record<string, unknown>): string | null {
  const crs = raw.crs as { properties?: { name?: unknown } } | undefined;
  return typeof crs?.properties?.name === 'string' ? crs.properties.name : null;
}

export function validateFeatureCollection(declaredCrs: string | null | undefined, raw: unknown): Validated {
  const list = raw && typeof raw === 'object' && Array.isArray((raw as FeatureCollection).features) ? (raw as FeatureCollection).features : [];
  const all = (reason: RejectReason): Validated => ({ features: [], rejected: list.length, reasons: list.length ? { [reason]: list.length } : {} });
  if (!declaredCrs) return all('CRS_MISSING');
  if (!isAcceptedCrs(declaredCrs)) return all('CRS_NOT_ACCEPTED');
  const embedded = raw && typeof raw === 'object' ? embeddedCrs(raw as Record<string, unknown>) : null;
  if (embedded && !isAcceptedCrs(embedded)) return all('CRS_MISMATCH');
  const out: Validated = { features: [], rejected: 0, reasons: {} };
  const reject = (r: RejectReason) => {
    out.rejected++;
    out.reasons[r] = (out.reasons[r] ?? 0) + 1;
  };
  for (const f of list) {
    if (!f || f.type !== 'Feature') { reject('INVALID_GEOMETRY'); continue; }
    const pos = positions(f.geometry);
    if (!pos) { reject('INVALID_GEOMETRY'); continue; }
    if (!pos.every(validPosition)) { reject('OUT_OF_RANGE'); continue; }
    out.features.push(f);
  }
  return out;
}

/** Bounding box of positions (for fit-to-feature); null without geometry. */
export function featureBbox(f: Feature): [number, number, number, number] | null {
  const pos = positions(f.geometry) as Position[] | null;
  if (!pos) return null;
  let [w, s, e, n] = [Infinity, Infinity, -Infinity, -Infinity];
  for (const p of pos) {
    w = Math.min(w, p[0]!); e = Math.max(e, p[0]!); s = Math.min(s, p[1]!); n = Math.max(n, p[1]!);
  }
  return [w, s, e, n];
}

/** A representative point: centre of the bounding box (used for "inside the drawn polygon" queries). */
export function representativePoint(f: Feature): [number, number] | null {
  const b = featureBbox(f);
  return b ? [(b[0] + b[2]) / 2, (b[1] + b[3]) / 2] : null;
}

/** Ray casting point-in-ring on lon/lat (adequate for the small polygons drawn on screen; no antimeridian crossing in Viet Nam). */
export function pointInRing(pt: readonly [number, number], ring: readonly (readonly [number, number])[]): boolean {
  let inside = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const [xi, yi] = ring[i]!;
    const [xj, yj] = ring[j]!;
    if (yi > pt[1] !== yj > pt[1] && pt[0] < ((xj - xi) * (pt[1] - yi)) / (yj - yi) + xi) inside = !inside;
  }
  return inside;
}
