import { describe, expect, it } from 'vitest';
import type { Feature } from '../data/types';
import { featuresInPolygon, measure, sketchFeatures } from './sketch';

describe('drawing and measuring tools', () => {
  it('builds the overlay with the rubber band to the pointer', () => {
    const fc = sketchFeatures('measureDistance', [[0, 0]], [1, 0], false);
    expect(fc.features.map((f) => f.geometry?.type)).toEqual(['Point', 'LineString']);
    const area = sketchFeatures('measureArea', [[0, 0], [1, 0]], [1, 1], false);
    expect(area.features.at(-1)?.geometry?.type).toBe('Polygon');
    expect(sketchFeatures('measureArea', [[0, 0], [1, 0], [1, 1]], [5, 5], true).features.at(-1)?.geometry)
      .toEqual({ type: 'Polygon', coordinates: [[[0, 0], [1, 0], [1, 1], [0, 0]]] });
  });
  it('measures distance and area only with enough points', () => {
    expect(measure('measureDistance', [[0, 0]])).toBeNull();
    expect(measure('measureDistance', [[0, 0], [1, 0], [2, 0]])).toMatchObject({ kind: 'distance', segments: 2 });
    expect(measure('measureArea', [[0, 0], [1, 0]])).toBeNull();
    expect(measure('drawPolygon', [[0, 0], [1, 0], [1, 1]])).toMatchObject({ kind: 'area', vertices: 3 });
    expect(measure('select', [[0, 0], [1, 0], [1, 1]])).toBeNull();
  });
  it('finds loaded features inside a drawn polygon by representative point', () => {
    const pt = (id: number, x: number, y: number): Feature => ({ type: 'Feature', geometry: { type: 'Point', coordinates: [x, y] }, properties: { pid: id } });
    expect(featuresInPolygon([pt(1, 0.5, 0.5), pt(2, 3, 3)], [[0, 0], [1, 0], [1, 1], [0, 1]], 'pid')).toEqual([1]);
    expect(featuresInPolygon([pt(1, 0.5, 0.5)], [[0, 0], [1, 0]], 'pid')).toEqual([]);
  });
});
