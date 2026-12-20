/**
 * Spatial data contract of the GIS workspace (ADR-110). A layer is drawn only when a real SpatialSource is registered for it (data/registry.ts)
 * AND the user holds one of its permissions. Sources hand back raw GeoJSON; the CRS validator (data/crs.ts) decides what may be drawn.
 */
export type Position = number[];
export type Geometry =
  | { type: 'Point'; coordinates: Position }
  | { type: 'MultiPoint'; coordinates: Position[] }
  | { type: 'LineString'; coordinates: Position[] }
  | { type: 'MultiLineString'; coordinates: Position[][] }
  | { type: 'Polygon'; coordinates: Position[][] }
  | { type: 'MultiPolygon'; coordinates: Position[][][] };
export type Feature = { type: 'Feature'; id?: string | number; geometry: Geometry | null; properties: Record<string, unknown> | null };
export type FeatureCollection = { type: 'FeatureCollection'; features: Feature[] };

/** Layer groups of the layer panel, in display order (labels: gis.groups.<code>). */
export const LAYER_GROUPS = ['PARCEL', 'ADMIN_BOUNDARY', 'PLANNING', 'TRANSPORT', 'BUILDING', 'PROJECT', 'INFRASTRUCTURE', 'TERRAIN', 'IMAGERY',
  'THEMATIC'] as const;
export type LayerGroup = (typeof LAYER_GROUPS)[number];

/** [west, south, east, north] in WGS 84 degrees – the current view, sent to the server as the query window. */
export type Bbox = [west: number, south: number, east: number, north: number];

export type GeometryKind = 'polygon' | 'line' | 'point';

export interface SpatialSource {
  /** Unique, stable id (also the MapLibre source id). */
  id: string;
  group: LayerGroup;
  /** i18n key of the layer name. */
  titleKey: string;
  /** Any one of these permissions shows the layer (UX only – the server must check again on every request). */
  permissions: string[];
  /**
   * The coordinate reference system the server DECLARES for the geometry (e.g. "EPSG:4326"). null = not declared: nothing is drawn.
   * The workspace never reprojects: VN-2000 or any other CRS is refused until the backend serves approved WGS 84 geometry.
   */
  crs: string | null;
  geometry: GeometryKind;
  /** Property that identifies a feature (selection state, information panel). */
  idProperty: string;
  /** Record type of a feature for the information panel and the AI context (e.g. "land.Parcel"); absent = generic properties. */
  entityType?: string;
  /** Below this zoom the source is not queried (avoid fetching a whole province). */
  minZoom?: number;
  /** Cap per request (default MAX_FEATURES_PER_SOURCE); more → vector tiles (CR-UI-001). */
  maxFeatures?: number;
  /** Raw response for the view; validated before drawing. */
  fetch(bbox: Bbox, zoom: number, signal: AbortSignal): Promise<unknown>;
}

/** Above this a GeoJSON source becomes heavy in the browser; the backend should then serve vector tiles (CR-UI-001). */
export const MAX_FEATURES_PER_SOURCE = 50_000;
