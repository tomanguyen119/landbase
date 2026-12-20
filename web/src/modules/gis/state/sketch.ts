import { pointInRing, representativePoint } from '../data/crs';
import type { Feature, FeatureCollection } from '../data/types';
import { lineLength, polygonArea, ringPerimeter, type LonLat } from '../geo/measure';

/** Map tools (ADR-110). Drawing is for measuring and spatial queries on screen only: nothing is saved (no API stores geometry yet). */
export type Tool = 'pan' | 'select' | 'multiselect' | 'drawPolygon' | 'measureDistance' | 'measureArea';
export const SKETCH_TOOLS: readonly Tool[] = ['drawPolygon', 'measureDistance', 'measureArea'];
export const isSketchTool = (t: Tool) => SKETCH_TOOLS.includes(t);

/** The overlay of the tool in progress: vertices, the line / ring so far and the rubber-band segment to the pointer. */
export function sketchFeatures(tool: Tool, points: readonly LonLat[], cursor: LonLat | null, finished: boolean): FeatureCollection {
  const features: Feature[] = points.map((p) => ({ type: 'Feature', geometry: { type: 'Point', coordinates: [p[0], p[1]] }, properties: {} }));
  const live = !finished && cursor ? [...points, cursor] : [...points];
  if (tool === 'measureDistance' && live.length >= 2)
    features.push({ type: 'Feature', geometry: { type: 'LineString', coordinates: live.map((p) => [p[0], p[1]]) }, properties: {} });
  if ((tool === 'drawPolygon' || tool === 'measureArea') && live.length >= 2) {
    const ring = live.length >= 3 ? [...live, live[0]!] : live;
    features.push(live.length >= 3
      ? { type: 'Feature', geometry: { type: 'Polygon', coordinates: [ring.map((p) => [p[0], p[1]])] }, properties: {} }
      : { type: 'Feature', geometry: { type: 'LineString', coordinates: ring.map((p) => [p[0], p[1]]) }, properties: {} });
  }
  return { type: 'FeatureCollection', features };
}

export type Measurement = { kind: 'distance'; meters: number; segments: number } | { kind: 'area'; squareMeters: number; perimeter: number; vertices: number };

export function measure(tool: Tool, points: readonly LonLat[]): Measurement | null {
  if (tool === 'measureDistance') return points.length >= 2 ? { kind: 'distance', meters: lineLength(points), segments: points.length - 1 } : null;
  if (tool === 'measureArea' || tool === 'drawPolygon')
    return points.length >= 3 ? { kind: 'area', squareMeters: polygonArea(points), perimeter: ringPerimeter(points), vertices: points.length } : null;
  return null;
}

/** Ids of loaded features whose representative point lies inside the drawn polygon (spatial query on what is on screen). */
export function featuresInPolygon(features: readonly Feature[], ring: readonly LonLat[], idProperty: string): (string | number)[] {
  if (ring.length < 3) return [];
  const out: (string | number)[] = [];
  for (const f of features) {
    const p = representativePoint(f);
    const id = f.properties?.[idProperty] ?? f.id;
    if (p && (typeof id === 'string' || typeof id === 'number') && pointInRing(p, ring)) out.push(id);
  }
  return out;
}
