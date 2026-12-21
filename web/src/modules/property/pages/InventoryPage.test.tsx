import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { InventoryPage, cellMatches } from './InventoryPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const st = (code: string, labelVi: string, sortOrder: number) => ({ code, labelVi, labelEn: code, isInitial: false, isTerminal: false, semanticGroup: null, sortOrder });
const catalog = {
  dimensions: [
    { code: 'SALES', name: 'Bán hàng', ownerModule: 'sal', changeMode: 'EVENT', disabledByCategory: {},
      statuses: [st('AVAILABLE', 'Đang mở bán', 3), st('HOLD', 'Giữ chỗ', 5), st('LOCKED', 'Khóa nội bộ', 4)] },
    { code: 'PAYMENT', name: 'Thanh toán', ownerModule: 'col', changeMode: 'EVENT', disabledByCategory: {}, statuses: [st('NONE', 'Chưa phát sinh', 1)] },
  ],
  transitions: [], constraints: [],
};
const statuses = { sales: 'HOLD', payment: 'NONE', construction: 'NOT_STARTED', handover: 'NOT_PLANNED', legal: 'DOSSIER_IN_PROGRESS', occupancy: 'NOT_IN_USE', warranty: 'NOT_STARTED' };
const cell = (id: number, unit: string, status: string, type = 'CH2') =>
  ({ propertyId: id, propertyCode: `T1-${unit}`, unitNo: unit, propertyTypeCode: type, netAreaM2: 68, statuses, status, openDefectCount: 0 });
const grid = (colorBy: string) => ({
  projectId: 1, subdivisionId: null, colorBy,
  floors: [{ floorNo: '2', cells: [cell(21, '201', 'AVAILABLE'), cell(22, '202', 'HOLD', 'CH3')] }, { floorNo: '1', cells: [cell(11, '101', 'LOCKED')] }],
  counts: colorBy === 'SALES' ? { AVAILABLE: 1, HOLD: 1, LOCKED: 1 } : { NONE: 3 },
});
const property = { id: 22, propertyCode: 'T1-202', propertyTypeCode: 'CH3', netAreaM2: 68, bedrooms: 2, direction: 'SE', statuses, lockReason: null };

function renderPage() {
  http.get.mockReset().mockImplementation((path: string, params?: Record<string, unknown>) => {
    if (path === '/prop/status-catalog') return Promise.resolve(catalog);
    if (path === '/prj/projects') return Promise.resolve({ items: [{ id: 1, projectCode: 'DA1', projectName: 'Dự án Một' }], page: 1, pageSize: 200, total: 1 });
    if (path === '/prj/projects/1/subdivisions') return Promise.resolve([]);
    if (path === '/prop/inventory/grid') return Promise.resolve(grid(String(params?.colorBy)));
    if (path === '/prop/properties/22') return Promise.resolve(property);
    return Promise.reject(new Error(`unexpected ${path}`));
  });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={['/app/inventory/1']}>
        <Routes><Route path="/app/inventory/:projectId" element={<InventoryPage />} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}
const unit = (code: string) => screen.getByRole('button', { name: new RegExp(`^${code} –`) });

describe('cellMatches', () => {
  it('filters by wing, bedrooms (4 = 4 or more), door direction, view and net area', () => {
    const c = { ...cell(1, '05', 'AVAILABLE'), bedrooms: 2, bathrooms: 2, direction: 'SE', viewDescription: 'View sông', netAreaM2: 68.2 };
    const base = { search: '', type: '', statuses: new Set<string>() };
    const wing = () => 'A';
    expect(cellMatches(c, { ...base, wing: 'A' }, wing)).toBe(true);
    expect(cellMatches(c, { ...base, wing: 'B' }, wing)).toBe(false);
    expect(cellMatches(c, { ...base, bedrooms: '2' })).toBe(true);
    expect(cellMatches(c, { ...base, bedrooms: '3' })).toBe(false);
    expect(cellMatches({ ...c, bedrooms: 5 }, { ...base, bedrooms: '4' })).toBe(true);
    expect(cellMatches(c, { ...base, direction: 'NW' })).toBe(false);
    expect(cellMatches(c, { ...base, view: 'View sông' })).toBe(true);
    expect(cellMatches(c, { ...base, areaMin: 60, areaMax: 70 })).toBe(true);
    expect(cellMatches(c, { ...base, areaMin: 70 })).toBe(false);
    expect(cellMatches({ ...c, netAreaM2: null }, { ...base, areaMax: 100 })).toBe(false);
  });

  const c = { propertyId: 1, propertyCode: 'T1-0501', unitNo: '0501', netAreaM2: null, status: 'HOLD', openDefectCount: 0, propertyTypeCode: 'CH2' };
  it('matches code or unit number, type and any of the chosen statuses', () => {
    expect(cellMatches(c, { search: '0501', type: '', statuses: new Set() })).toBe(true);
    expect(cellMatches(c, { search: 't1-05', type: 'CH2', statuses: new Set(['HOLD', 'AVAILABLE']) })).toBe(true);
    expect(cellMatches(c, { search: '', type: 'CH3', statuses: new Set() })).toBe(false);
    expect(cellMatches(c, { search: '', type: '', statuses: new Set(['AVAILABLE']) })).toBe(false);
  });
});

describe('InventoryPage (bảng hàng)', () => {
  afterEach(cleanup);
  beforeEach(() => localStorage.clear());

  it('draws the floor grid with a legend of every status of the lens and its count', async () => {
    renderPage();
    expect(await screen.findByRole('heading', { level: 1, name: /^Bảng hàng/ })).toBeTruthy();
    await screen.findByRole('button', { name: /^T1-202 –/ });
    const legend = screen.getByRole('list', { name: 'Chú giải' });
    expect(within(legend).getByRole('button', { name: 'Giữ chỗ: 1 căn – bấm để lọc' })).toBeTruthy();
    expect(within(legend).getAllByRole('button')).toHaveLength(3);
  });

  it('switches between the board views: floor plan, list and charts, on the same units', async () => {
    renderPage();
    await screen.findByRole('button', { name: /^T1-202 –/ });
    fireEvent.click(screen.getByRole('radio', { name: 'Sơ đồ tầng' }));
    expect(await screen.findByRole('navigation', { name: 'Danh sách tầng' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /^T1-202 –/ }));
    expect(await screen.findByRole('complementary', { name: 'T1-202' })).toBeTruthy();
    fireEvent.click(screen.getByRole('radio', { name: 'Danh sách' }));
    expect(await screen.findByRole('table')).toBeTruthy();
    fireEvent.click(screen.getByRole('radio', { name: 'Biểu đồ' }));
    expect(await screen.findAllByText('Cơ cấu căn hộ theo trạng thái')).toBeTruthy();
  });

  it('filters by a legend status: other units are dimmed, the chip can be removed', async () => {
    renderPage();
    await screen.findByRole('button', { name: /^T1-202 –/ });
    // the legend in the toolbar and the building overview (wide screens) toggle the same status filter
    const toggles = screen.getAllByRole('button', { name: 'Giữ chỗ: 1 căn – bấm để lọc' });
    expect(toggles.length).toBe(2);
    fireEvent.click(toggles[0]!);
    expect(toggles[1]!.getAttribute('aria-pressed')).toBe('true');
    expect(unit('T1-201').dataset.dim).toBe('true');
    expect(unit('T1-202').dataset.dim).toBeUndefined();
    expect(screen.getByText('1 kết quả')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Xóa bộ lọc' }));
    expect(unit('T1-201').dataset.dim).toBeUndefined();
  });

  it('keeps the lens behaviour: choosing another dimension reloads the grid coloured by it', async () => {
    renderPage();
    await screen.findByRole('button', { name: /^T1-202 –/ });
    fireEvent.change(screen.getByRole('combobox', { name: 'Tô màu theo' }), { target: { value: 'PAYMENT' } });
    await waitFor(() => expect(http.get).toHaveBeenCalledWith('/prop/inventory/grid', { projectId: 1, subdivisionId: null, colorBy: 'PAYMENT' }, expect.anything()));
  });

  it('switches density and remembers it', async () => {
    renderPage();
    await screen.findByRole('button', { name: /^T1-202 –/ });
    expect(screen.getAllByText('68 m²').length).toBeGreaterThan(0);
    fireEvent.click(screen.getByRole('radio', { name: /Gọn/ }));
    expect(screen.queryByText('68 m²')).toBeNull();
    expect(localStorage.getItem('landcore.inventory.density')).toBe('compact');
  });

  it('opens a unit in a quick-view drawer beside the grid, keyboard first', async () => {
    renderPage();
    const first = await screen.findByRole('button', { name: /^T1-201 –/ });
    first.focus();
    fireEvent.keyDown(first, { key: 'ArrowRight' });
    expect(document.activeElement).toBe(unit('T1-202'));
    fireEvent.click(unit('T1-202'));
    const drawer = await screen.findByRole('dialog', { name: 'T1-202' });
    expect(within(drawer).getByRole('link', { name: /Xem chi tiết/ }).getAttribute('href')).toBe('/app/properties/22');
    // Non-modal: the grid stays usable behind it.
    expect(drawer.getAttribute('aria-modal')).toBeNull();
  });
});
