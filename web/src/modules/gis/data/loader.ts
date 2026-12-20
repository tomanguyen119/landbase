import { validateFeatureCollection, type RejectReason } from './crs';
import { MAX_FEATURES_PER_SOURCE, type Bbox, type Feature, type SpatialSource } from './types';

export type SourceLoad =
  | { sourceId: string; status: 'ZOOM_IN'; minZoom: number }
  | { sourceId: string; status: 'ERROR'; error: unknown }
  | { sourceId: string; status: 'OK'; features: Feature[]; rejected: number; reasons: Partial<Record<RejectReason, number>>; truncated: boolean };

/**
 * Bbox-based loading (ADR-110 §performance): each visible source is asked only for the current view, only from its minimum zoom, validated
 * (CRS policy) and capped. The caller debounces moveend and aborts the previous round when the view moves again; a response that arrives
 * after the abort is dropped before validation (wave 3 performance).
 */
export async function loadSources(sources: readonly SpatialSource[], bbox: Bbox, zoom: number, signal: AbortSignal): Promise<SourceLoad[]> {
  return Promise.all(sources.map(async (s): Promise<SourceLoad> => {
    if (s.minZoom !== undefined && zoom < s.minZoom) return { sourceId: s.id, status: 'ZOOM_IN', minZoom: s.minZoom };
    try {
      const raw = await s.fetch(bbox, zoom, signal);
      // The view moved while this request was in flight: do not spend main-thread time validating a response nobody will draw.
      signal.throwIfAborted();
      const v = validateFeatureCollection(s.crs, raw);
      const cap = s.maxFeatures ?? MAX_FEATURES_PER_SOURCE;
      return { sourceId: s.id, status: 'OK', features: v.features.slice(0, cap), rejected: v.rejected, reasons: v.reasons, truncated: v.features.length > cap };
    } catch (error) {
      return { sourceId: s.id, status: 'ERROR', error };
    }
  }));
}

/** Total of features refused by the CRS policy across sources (the visible notice). */
export const totalRejected = (loads: readonly SourceLoad[]) => loads.reduce((n, l) => n + (l.status === 'OK' ? l.rejected : 0), 0);
