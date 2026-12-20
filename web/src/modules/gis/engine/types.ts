import type { Basemap, MapView } from '../data/mapConfig';
import type { FeatureCollection, GeometryKind } from '../data/types';

/**
 * Map engine boundary (ADR-110). Pages and components talk to this interface only; MapLibre GL stays behind it (engine/maplibreEngine.ts,
 * loaded as its own chunk). jsdom has no WebGL, so tests replace createMapEngine with a fake.
 */
export type ScreenPoint = { x: number; y: number };
export type PointerEvent = { lngLat: [lon: number, lat: number]; point: ScreenPoint; shiftKey: boolean };
export type ViewState = { center: [lon: number, lat: number]; zoom: number; bearing: number; bounds: [number, number, number, number] };
export type Hit = { sourceId: string; id: string | number; properties: Record<string, unknown> };

/** Colours resolved from design tokens (engine/theme.ts) – the engine never hard-codes a colour. */
export type MapTheme = { canvas: string; surface: string; line: string; ink: string; accent: string; primary: string; warning: string; danger: string };

export type EngineEvents = {
  pointermove: PointerEvent;
  pointerleave: undefined;
  click: PointerEvent;
  dblclick: PointerEvent;
  view: ViewState;
  /** Fired after a pan / zoom settles (bbox loading). */
  moveend: ViewState;
  error: string;
};

export interface MapEngine {
  setBasemap(basemap: Basemap | null): void;
  /** Adds or replaces a data layer (already validated by the CRS policy). Point layers are clustered. */
  setData(sourceId: string, data: FeatureCollection, kind: GeometryKind, idProperty: string): void;
  removeData(sourceId: string): void;
  setVisible(sourceId: string, visible: boolean): void;
  /** Feature-state "selected" for these ids (fast: no data reload). */
  setSelection(sourceId: string, ids: readonly (string | number)[]): void;
  /** Drawing / measuring overlay (nothing is saved). */
  setSketch(data: FeatureCollection): void;
  setMarker(lngLat: [number, number] | null): void;
  /** "Vị trí của tôi": the device position and its accuracy circle (metres); null hides it. Optional so older fakes keep compiling. */
  setLocation?(location: { lngLat: [number, number]; accuracyM: number } | null): void;
  /** Disables double-click zoom and shows a crosshair while a drawing tool is active. */
  setDrawingMode(on: boolean): void;
  hitTest(point: ScreenPoint): Hit[];
  getView(): ViewState;
  zoomBy(delta: number): void;
  flyTo(lngLat: [number, number], zoom?: number): void;
  fitBounds(bbox: [number, number, number, number]): void;
  setTheme(theme: MapTheme): void;
  resize(): void;
  /** PNG of the current view with the basemap attribution and CRS label drawn in. */
  exportPng(footer: string): Promise<Blob>;
  on<K extends keyof EngineEvents>(event: K, cb: (payload: EngineEvents[K]) => void): () => void;
  destroy(): void;
}

export type EngineOptions = { initialView: MapView; theme: MapTheme; basemap: Basemap | null; ariaLabel: string };
