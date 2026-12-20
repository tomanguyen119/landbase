import type { EngineOptions, MapEngine } from './types';

export type { EngineOptions, MapEngine } from './types';

/**
 * Creates the map engine. MapLibre GL (≈ 1 MB) is fetched only here, as a separate chunk, so neither the main bundle nor the map route chunk
 * carries it until the map is actually shown.
 */
export async function createMapEngine(container: HTMLElement, options: EngineOptions): Promise<MapEngine> {
  const { createMaplibreEngine } = await import('./maplibreEngine');
  return createMaplibreEngine(container, options);
}

/** WebGL is required; without it the workspace explains instead of showing a blank box. */
export function hasWebGl(): boolean {
  try {
    const c = document.createElement('canvas');
    return !!(c.getContext('webgl2') ?? c.getContext('webgl'));
  } catch {
    return false;
  }
}
