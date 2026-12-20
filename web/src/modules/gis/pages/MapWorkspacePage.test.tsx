import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { EngineEvents, MapEngine } from '../engine/types';
import type { SpatialSource } from '../data/types';
import { MapWorkspacePage } from './MapWorkspacePage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

// jsdom has no WebGL: the engine is replaced by a recording fake (the real one lives in engine/maplibreEngine.ts).
const fake = vi.hoisted(() => ({ engine: null as unknown as MapEngine, listeners: {} as Record<string, ((p: unknown) => void)[]>, calls: [] as string[] }));
vi.mock('../engine', () => ({
  hasWebGl: () => true,
  createMapEngine: async () => fake.engine,
}));
function makeEngine(): MapEngine {
  const view = { center: [105.85, 21.03] as [number, number], zoom: 15, bearing: 0, bounds: [105.8, 21, 105.9, 21.1] as [number, number, number, number] };
  const rec = (name: string) => (...args: unknown[]) => { fake.calls.push(`${name}:${JSON.stringify(args[0] ?? null)}`); };
  return {
    setBasemap: rec('setBasemap'), setData: rec('setData'), removeData: rec('removeData'), setVisible: rec('setVisible'), setSelection: () => {},
    setSketch: () => {}, setMarker: rec('setMarker'), setLocation: rec('setLocation'), setDrawingMode: () => {}, hitTest: () => [], getView: () => view, zoomBy: rec('zoomBy'),
    flyTo: rec('flyTo'), fitBounds: () => {}, setTheme: () => {}, resize: () => {}, exportPng: async () => new Blob(), destroy: rec('destroy'),
    on: <K extends keyof EngineEvents>(e: K, cb: (p: EngineEvents[K]) => void) => {
      (fake.listeners[e] ??= []).push(cb as (p: unknown) => void);
      return () => { fake.listeners[e] = fake.listeners[e]!.filter((x) => x !== cb); };
    },
  };
}
// jsdom has no navigator.geolocation: tests install one (or remove it) per case.
const setGeo = (value: unknown) => {
  if (value === undefined) delete (navigator as unknown as Record<string, unknown>).geolocation;
  else Object.defineProperty(navigator, 'geolocation', { value, configurable: true });
};
const emit = (e: string, p: unknown) => act(() => { for (const cb of fake.listeners[e] ?? []) cb(p); });

function renderPage(sources?: SpatialSource[]) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><MapWorkspacePage sources={sources} /></MemoryRouter></QueryClientProvider>);
}
const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });

describe('GIS workspace (ADR-110)', () => {
  beforeEach(() => {
    fake.engine = makeEngine();
    fake.listeners = {};
    fake.calls = [];
    http.get.mockReset();
    vi.stubGlobal('fetch', vi.fn(async () => new Response('<!doctype html>', { status: 200, headers: { 'content-type': 'text/html' } })));
  });
  afterEach(() => { cleanup(); vi.unstubAllGlobals(); setGeo(undefined); useAuthStore.setState({ me: null }); });

  it('without spatial data shows the honest empty state, the neutral canvas note and the WGS 84 label', async () => {
    me(['land.parcel.view']);
    renderPage();
    expect(await screen.findByTestId('gis-no-layers')).toBeTruthy();
    expect(screen.getByText(/CR-UI-001/)).toBeTruthy();
    expect(await screen.findByTestId('gis-neutral-note')).toBeTruthy();
    expect(within(screen.getByTestId('gis-status')).getByText('WGS 84 (EPSG:4326)')).toBeTruthy();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Phóng to' })).toHaveProperty('disabled', false));
    emit('pointermove', { lngLat: [105.8542, 21.0285], point: { x: 1, y: 1 }, shiftKey: false });
    expect(screen.getByTestId('gis-status').textContent).toContain('105,854200');
    expect(fake.calls.filter((c) => c.startsWith('setData'))).toEqual([]);
  });

  it('lists only permitted layers with data, and counts features refused by the CRS policy', async () => {
    me(['land.parcel.view']);
    const fc = { type: 'FeatureCollection', features: [
      { type: 'Feature', geometry: { type: 'Point', coordinates: [105.85, 21.03] }, properties: { id: 1 } },
      { type: 'Feature', geometry: { type: 'Point', coordinates: [585000, 2325000] }, properties: { id: 2 } }] };
    const src = (id: string, perms: string[], titleKey: string): SpatialSource => ({ id, group: 'PARCEL', titleKey, permissions: perms, crs: 'EPSG:4326',
      geometry: 'point', idProperty: 'id', fetch: async () => fc });
    renderPage([src('parcels', ['land.parcel.view'], 'gis.groups.PARCEL'), src('secret', ['core.user.view'], 'gis.groups.PLANNING')]);
    const panel = await screen.findByRole('navigation', { name: /lớp dữ liệu/ });
    await waitFor(() => expect(screen.getByTestId('gis-rejected').textContent).toContain('1 đối tượng (hệ tọa độ chưa xác nhận)'));
    expect(within(panel).getAllByText('Thửa đất').length).toBeGreaterThan(0);
    expect(within(panel).queryByText('Quy hoạch')).toBeNull();
    expect(fake.calls.some((c) => c.startsWith('setData:"parcels"'))).toBe(true);
    expect(fake.calls.some((c) => c.startsWith('setData:"secret"'))).toBe(false);
    fireEvent.click(within(panel).getByRole('checkbox'));
    expect(fake.calls).toContain('setVisible:"parcels"');
  });

  it('searches the parcel register and opens the information panel without geometry', async () => {
    me(['land.parcel.view']);
    http.get.mockImplementation(async (path: string, q?: Record<string, unknown>) => {
      if (path === '/land/parcels') return q?.q === 'HN' ? [{ id: 7, parcelCode: 'HN-001', parcelName: 'Khu đất Đông Anh', areaM2: 950, province: 'Hà Nội', address: null, ward: null }] : [];
      if (path === '/land/parcels/7') return { id: 7, parcelCode: 'HN-001', parcelName: 'Khu đất Đông Anh', projectId: null, province: 'Hà Nội', district: null, ward: null,
        address: null, mapSheetNo: null, parcelNo: null, areaM2: 950, landUsePurpose: 'ONT', useTerm: null, certificateNo: null, certificateDocumentId: null, legalStatus: 'UNVERIFIED', statusReason: null };
      throw new Error(path);
    });
    renderPage();
    fireEvent.change(screen.getByRole('textbox', { name: /Tìm thửa đất/ }), { target: { value: 'HN' } });
    fireEvent.submit(screen.getByRole('search'));
    fireEvent.click(await screen.findByRole('button', { name: /HN-001/ }));
    const info = await screen.findByTestId('gis-info-panel');
    await within(info).findByRole('heading', { name: 'Khu đất Đông Anh' });
    expect(within(info).getAllByText(/chưa có ranh giới/).length).toBeGreaterThan(0);
  });

  it('goes to typed coordinates and measures a distance on the map', async () => {
    me(['prj.project.view']);
    renderPage();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Đo khoảng cách' })).toHaveProperty('disabled', false));
    fireEvent.change(screen.getByRole('textbox', { name: /Tìm thửa đất/ }), { target: { value: '21.0285, 105.8542' } });
    fireEvent.submit(screen.getByRole('search'));
    expect(fake.calls).toContain('flyTo:[105.8542,21.0285]');
    expect(await screen.findByText('WGS 84 (EPSG:4326)', { selector: 'dd' })).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Đo khoảng cách' }));
    emit('click', { lngLat: [0, 0], point: { x: 0, y: 0 }, shiftKey: false });
    emit('click', { lngLat: [1, 0], point: { x: 10, y: 0 }, shiftKey: false });
    emit('dblclick', { lngLat: [1, 0], point: { x: 10, y: 0 }, shiftKey: false });
    expect(screen.getByTestId('gis-measure-value').textContent).toBe('111,2 km');
    expect(screen.getByText(/không được lưu/)).toBeTruthy();
  });

  it('asks for the device position only when "Vị trí của tôi" is tapped, draws it locally and never sends it', async () => {
    me([]);
    const getCurrentPosition = vi.fn((ok: PositionCallback) => ok({ coords: { longitude: 105.8542, latitude: 21.0285, accuracy: 35 }, timestamp: Date.now() } as GeolocationPosition));
    setGeo({ getCurrentPosition });
    renderPage();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Phóng to' })).toHaveProperty('disabled', false));
    expect(getCurrentPosition).not.toHaveBeenCalled();
    const fetchCalls = (fetch as unknown as ReturnType<typeof vi.fn>).mock.calls.length;
    fireEvent.click(screen.getByRole('button', { name: 'Vị trí của tôi' }));
    const info = await screen.findByTestId('gis-location-panel');
    expect(getCurrentPosition).toHaveBeenCalledTimes(1);
    expect(fake.calls).toContain('setLocation:{"lngLat":[105.8542,21.0285],"accuracyM":35}');
    expect(fake.calls).toContain('flyTo:[105.8542,21.0285]');
    expect(within(info).getByTestId('gis-location-accuracy').textContent).toBe('±35 m');
    expect(within(info).getByText(/không được gửi về máy chủ/)).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Vị trí của tôi' }).getAttribute('aria-pressed')).toBe('true');
    // Privacy: no request carries the position.
    expect(http.post).not.toHaveBeenCalled();
    expect(http.put).not.toHaveBeenCalled();
    expect(http.get).not.toHaveBeenCalled();
    expect((fetch as unknown as ReturnType<typeof vi.fn>).mock.calls.length).toBe(fetchCalls);
    fireEvent.click(within(info).getByRole('button', { name: 'Ẩn vị trí của tôi' }));
    expect(fake.calls).toContain('setLocation:null');
    expect(screen.queryByTestId('gis-location-panel')).toBeNull();
  });

  it.each([
    [1, /chặn quyền truy cập vị trí/],
    [2, /Không xác định được vị trí/],
    [3, /Hết thời gian chờ/],
  ])('explains a geolocation error (code %i) in Vietnamese', async (code, message) => {
    me([]);
    setGeo({ getCurrentPosition: (_ok: PositionCallback, err: PositionErrorCallback) => err({ code } as GeolocationPositionError) });
    renderPage();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Phóng to' })).toHaveProperty('disabled', false));
    fireEvent.click(screen.getByRole('button', { name: 'Vị trí của tôi' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(message);
    expect(fake.calls.some((c) => c.startsWith('setLocation:{'))).toBe(false);
  });

  it('says so when the browser has no geolocation', async () => {
    me([]);
    setGeo(undefined);
    renderPage();
    fireEvent.click(screen.getByRole('button', { name: 'Vị trí của tôi' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/không hỗ trợ định vị/);
  });

  it('frees the map engine on unmount', async () => {
    me([]);
    const { unmount } = renderPage();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Phóng to' })).toHaveProperty('disabled', false));
    unmount();
    expect(fake.calls).toContain('destroy:null');
  });
});
