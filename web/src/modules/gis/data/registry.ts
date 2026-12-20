import { LAYER_GROUPS, type LayerGroup, type SpatialSource } from './types';

/**
 * Production spatial sources (ADR-110). EMPTY ON PURPOSE: no LandCore API returns geometry yet (land.Parcel has no shape, prop.Property.GeoJson
 * is not served, no CRS is stored). Register a source here only when its endpoint exists and declares its CRS – see CR-UI-001.
 * Never register demo or sample data.
 */
export const SPATIAL_SOURCES: readonly SpatialSource[] = [];

/** Sources the user may see (any one of the source's permissions). */
export const permittedSources = (sources: readonly SpatialSource[], permissions: readonly string[]) =>
  sources.filter((s) => s.permissions.some((p) => permissions.includes(p)));

/** Layer panel content: only groups that hold at least one permitted source, in the fixed group order. */
export function layerGroups(sources: readonly SpatialSource[], permissions: readonly string[]): { group: LayerGroup; sources: SpatialSource[] }[] {
  const allowed = permittedSources(sources, permissions);
  return LAYER_GROUPS.map((group) => ({ group, sources: allowed.filter((s) => s.group === group) })).filter((g) => g.sources.length > 0);
}

/** Every data permission the map can show today or once sources exist (menu visibility, navigation.ts). */
export const GIS_MENU_PERMISSIONS = ['land.parcel.view', 'prj.project.view', 'prop.property.view'];
