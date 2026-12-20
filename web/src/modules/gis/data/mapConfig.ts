/**
 * Runtime map configuration (ADR-110): /map-config.json is placed next to index.html by operations (example: web/public/map-config.example.json).
 * No third-party tile service is built into the app. Each basemap must name its attribution (licence requirement); invalid entries are
 * dropped and reported. Tile hosts must also be added to the CSP (img-src, connect-src) by operations – see the install guides.
 */
export type BasemapKind = 'street' | 'satellite' | 'cadastral' | 'other';
export type Basemap = {
  id: string; name: string; kind: BasemapKind; type: 'raster' | 'vector';
  /** raster: XYZ tile URL templates with {z}/{x}/{y}; vector: one MapLibre style URL. */
  tiles?: string[]; style?: string; tileSize: number; attribution: string; maxZoom: number;
};
export type MapView = { center: [lon: number, lat: number]; zoom: number };
export type MapConfig = { basemaps: Basemap[]; initialView: MapView | null; problems: string[] };

export const EMPTY_MAP_CONFIG: MapConfig = { basemaps: [], initialView: null, problems: [] };
const KINDS: BasemapKind[] = ['street', 'satellite', 'cadastral', 'other'];

/** https://… or a same-origin path; never http:// (mixed content) or javascript:. */
const safeUrl = (u: unknown): u is string => typeof u === 'string' && (/^https:\/\/[^\s]+$/i.test(u) || /^\/[^/\s][^\s]*$/.test(u));
const str = (v: unknown, max: number) => (typeof v === 'string' && v.trim() && v.trim().length <= max ? v.trim() : null);

export function parseMapConfig(raw: unknown): MapConfig {
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) return { ...EMPTY_MAP_CONFIG, problems: ['NOT_AN_OBJECT'] };
  const r = raw as Record<string, unknown>;
  const problems: string[] = [];
  const basemaps: Basemap[] = [];
  const list = Array.isArray(r.basemaps) ? r.basemaps : [];
  if (r.basemaps !== undefined && !Array.isArray(r.basemaps)) problems.push('BASEMAPS_NOT_A_LIST');
  list.forEach((b: unknown, i) => {
    const e = (b && typeof b === 'object' ? b : {}) as Record<string, unknown>;
    const id = typeof e.id === 'string' && /^[a-z0-9][a-z0-9_-]{0,39}$/.test(e.id) ? e.id : null;
    const name = str(e.name, 60);
    const attribution = str(e.attribution, 300);
    const where = `basemaps[${i}]`;
    if (!id) return void problems.push(`${where}: ID`);
    if (basemaps.some((x) => x.id === id)) return void problems.push(`${where}: DUPLICATE_ID`);
    if (!name) return void problems.push(`${where}: NAME`);
    if (!attribution) return void problems.push(`${where}: ATTRIBUTION`);
    const maxZoom = typeof e.maxZoom === 'number' && e.maxZoom >= 0 && e.maxZoom <= 24 ? e.maxZoom : 19;
    const kind = KINDS.includes(e.kind as BasemapKind) ? (e.kind as BasemapKind) : 'other';
    if (e.type === 'raster') {
      const tiles = Array.isArray(e.tiles) ? e.tiles : [];
      if (tiles.length === 0 || !tiles.every((t) => safeUrl(t) && t.includes('{z}') && t.includes('{x}') && t.includes('{y}')))
        return void problems.push(`${where}: TILES`);
      const tileSize = e.tileSize === 512 ? 512 : 256;
      basemaps.push({ id, name, kind, type: 'raster', tiles: tiles as string[], tileSize, attribution, maxZoom });
    } else if (e.type === 'vector') {
      if (!safeUrl(e.style)) return void problems.push(`${where}: STYLE`);
      basemaps.push({ id, name, kind, type: 'vector', style: e.style, tileSize: 512, attribution, maxZoom });
    } else problems.push(`${where}: TYPE`);
  });
  let initialView: MapView | null = null;
  const v = r.initialView as { center?: unknown; zoom?: unknown } | undefined;
  if (v !== undefined) {
    const c = Array.isArray(v?.center) ? v.center : [];
    if (c.length === 2 && typeof c[0] === 'number' && typeof c[1] === 'number' && Math.abs(c[0]) <= 180 && Math.abs(c[1]) <= 90
      && typeof v?.zoom === 'number' && v.zoom >= 0 && v.zoom <= 22) initialView = { center: [c[0], c[1]], zoom: v.zoom };
    else problems.push('INITIAL_VIEW');
  }
  return { basemaps, initialView, problems };
}

/**
 * Loads /map-config.json. Missing file, an HTML fallback page (SPA servers answer unknown paths with index.html) or invalid JSON all mean
 * "not configured" – the workspace then shows the neutral canvas.
 */
export async function loadMapConfig(fetchFn: typeof fetch = fetch, signal?: AbortSignal): Promise<MapConfig> {
  try {
    const res = await fetchFn('/map-config.json', { credentials: 'same-origin', cache: 'no-cache', signal });
    if (!res.ok) return EMPTY_MAP_CONFIG;
    const type = res.headers.get('content-type') ?? '';
    if (!type.includes('json')) return EMPTY_MAP_CONFIG;
    return parseMapConfig(await res.json());
  } catch {
    return EMPTY_MAP_CONFIG;
  }
}
