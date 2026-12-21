import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { InventoryGrid, OTHER_WING, compareUnit, formatPriceShort, nextGridPos, splitWings, wingOf, type GridCellView } from './InventoryGrid';

const http = vi.hoisted(() => ({ get: vi.fn() }));
vi.mock('../platform/http/client', () => ({ http }));

const cell = (id: number, unit: string, status = 'AVAILABLE'): GridCellView =>
  ({ propertyId: id, propertyCode: `A-${unit}`, unitNo: unit, netAreaM2: 70.5, status, openDefectCount: 0, propertyTypeCode: 'CH' });
const floors = [
  { floorNo: '2', cells: [cell(21, '201'), cell(22, '202', 'HOLD'), cell(23, '203')] },
  { floorNo: '1', cells: [cell(11, '101'), cell(12, '102', 'LOCKED')] },
];

function renderGrid(props: Partial<Parameters<typeof InventoryGrid>[0]> = {}) {
  http.get.mockReset().mockResolvedValue({ dimensions: [], transitions: [], constraints: [] });
  const onSelect = vi.fn();
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><InventoryGrid floors={floors} dimension="SALES" onSelect={onSelect} {...props} /></QueryClientProvider>);
  return onSelect;
}
const unit = (code: string) => screen.getByRole('button', { name: new RegExp(`^${code} –`) });

describe('nextGridPos (ragged floor grid)', () => {
  const rows = [3, 2, 0, 4];
  it('moves within a floor and clamps at its ends', () => {
    expect(nextGridPos('ArrowRight', { r: 0, c: 2 }, rows)).toEqual({ r: 0, c: 2 });
    expect(nextGridPos('ArrowLeft', { r: 0, c: 1 }, rows)).toEqual({ r: 0, c: 0 });
    expect(nextGridPos('End', { r: 3, c: 0 }, rows)).toEqual({ r: 3, c: 3 });
  });
  it('moves between floors keeping the column where it can, skipping empty floors', () => {
    expect(nextGridPos('ArrowDown', { r: 0, c: 2 }, rows)).toEqual({ r: 1, c: 1 });
    expect(nextGridPos('ArrowDown', { r: 1, c: 1 }, rows)).toEqual({ r: 3, c: 1 });
    expect(nextGridPos('ArrowUp', { r: 0, c: 0 }, rows)).toEqual({ r: 0, c: 0 });
  });
  it('jumps to the corners with Ctrl and ignores other keys', () => {
    expect(nextGridPos('End', { r: 0, c: 0 }, rows, true)).toEqual({ r: 3, c: 3 });
    expect(nextGridPos('Home', { r: 3, c: 3 }, rows, true)).toEqual({ r: 0, c: 0 });
    expect(nextGridPos('a', { r: 0, c: 0 }, rows)).toBeNull();
  });
});

describe('InventoryGrid', () => {
  afterEach(cleanup);

  it('has a single Tab stop and moves focus with the arrow keys', () => {
    renderGrid();
    const tabbable = screen.getAllByRole('button').filter((b) => b.tabIndex === 0);
    expect(tabbable).toHaveLength(1);
    expect(tabbable[0]).toBe(unit('A-201'));
    unit('A-201').focus();
    fireEvent.keyDown(unit('A-201'), { key: 'ArrowRight' });
    expect(document.activeElement).toBe(unit('A-202'));
    fireEvent.keyDown(unit('A-202'), { key: 'ArrowDown' });
    expect(document.activeElement).toBe(unit('A-102'));
    expect(unit('A-102').tabIndex).toBe(0);
    expect(unit('A-201').tabIndex).toBe(-1);
  });

  it('opens a unit on click (Enter / Space act as click on the button) and marks the selected one', () => {
    const onSelect = renderGrid({ selectedId: 12 });
    expect(unit('A-102').getAttribute('aria-pressed')).toBe('true');
    // The Tab stop starts on the selected unit.
    expect(unit('A-102').tabIndex).toBe(0);
    fireEvent.click(unit('A-203'));
    expect(onSelect).toHaveBeenCalledWith(23);
  });

  it('dims the units a filter excludes and says so in their accessible name', () => {
    renderGrid({ isMatch: (c) => c.status === 'HOLD' });
    expect(unit('A-202').dataset.dim).toBeUndefined();
    expect(unit('A-201').dataset.dim).toBe('true');
    expect(unit('A-201').getAttribute('aria-label')).toContain('không khớp bộ lọc');
  });

  it('shows the area only in the comfortable density', () => {
    renderGrid({ density: 'compact' });
    expect(screen.queryByText('70,5 m²')).toBeNull();
    cleanup();
    renderGrid();
    expect(screen.getAllByText('70,5 m²').length).toBe(5);
  });
});

describe('floor layout (V180)', () => {
  const layout = { v: 1, corridorLabel: 'Hành lang', wings: [
    { code: 'A', name: 'Dãy A', fromUnit: '01', toUnit: '02', note: 'View sông' }, { code: 'B', name: 'Dãy B', fromUnit: '03', toUnit: '04' }] };
  const u = (id: number, floor: string, unit: string, extra = {}) => ({ propertyId: id, propertyCode: `B-${floor}${unit}`, unitNo: unit, netAreaM2: 68.2,
    status: 'AVAILABLE', openDefectCount: 0, subdivisionId: 7, bedrooms: 2, bathrooms: 2, priceExVat: 3_250_000_000, ...extra });
  const floors: { floorNo: string; cells: GridCellView[] }[] = [
    { floorNo: '2', cells: [u(21, '2', '01'), u(22, '2', '02'), u(23, '2', '03'), u(24, '2', '04'), u(25, '2', '09')] },
    { floorNo: '1', cells: [u(11, '1', '01'), u(13, '1', '03')] },
  ];

  it('assigns units to wings by number (numeric when both are digits)', () => {
    expect(compareUnit('9', '10')).toBeLessThan(0);
    expect(wingOf('02', layout)?.code).toBe('A');
    expect(wingOf('04', layout)?.code).toBe('B');
    expect(wingOf('09', layout)).toBeNull();
    const split = splitWings(floors, layout);
    expect(split.wings.map((w) => w.code)).toEqual(['A', 'B', OTHER_WING]);
    expect(split.width.get('A')).toBe(2);
  });

  it('stacks the wings under one floor cell (Dãy A above, corridor, Dãy B below) and walks them with the arrow keys', () => {
    const { container } = render(<QueryClientProvider client={new QueryClient()}><InventoryGrid floors={floors} dimension="SALES" onSelect={vi.fn()} layouts={{ 7: layout }} /></QueryClientProvider>);
    expect(screen.getAllByText('Dãy A').length).toBeGreaterThan(1);
    expect(screen.getByText('· View sông')).toBeTruthy();
    expect(screen.getAllByText('Khác').length).toBeGreaterThan(0);
    expect(screen.getAllByText('3,25 tỷ').length).toBe(7);
    expect(screen.getAllByText('2PN·2WC').length).toBe(7);
    // floor 2 has wings A, B and "other" → 3 unit rows + 2 corridor rows under one floor header
    const floorHeads = [...container.querySelectorAll('th[rowspan]')];
    expect(floorHeads.map((th) => th.getAttribute('rowspan'))).toEqual(['5', '3']);
    const a1 = screen.getByRole('button', { name: /^B-201 –/ });
    expect(a1.getAttribute('aria-label')).toContain('giá trước VAT 3,25 tỷ');
    a1.focus();
    fireEvent.keyDown(a1, { key: 'ArrowDown' });
    expect(document.activeElement).toBe(screen.getByRole('button', { name: /^B-203 –/ }));
    fireEvent.keyDown(document.activeElement!, { key: 'ArrowRight' });
    expect(document.activeElement).toBe(screen.getByRole('button', { name: /^B-204 –/ }));
  });

  it('keeps the wings side by side in the overview density so every floor fits one screen', () => {
    cleanup();
    const { container } = render(<QueryClientProvider client={new QueryClient()}><InventoryGrid floors={floors} dimension="SALES" onSelect={vi.fn()} layouts={{ 7: layout }} density="overview" /></QueryClientProvider>);
    expect(container.querySelectorAll('th[rowspan]').length).toBe(0);
    const a2 = screen.getByRole('button', { name: /^B-202 –/ });
    a2.focus();
    fireEvent.keyDown(a2, { key: 'ArrowRight' });
    expect(document.activeElement).toBe(screen.getByRole('button', { name: /^B-203 –/ }));
  });

  it('formats short prices', () => {
    expect(formatPriceShort(3_250_000_000)).toBe('3,25 tỷ');
    expect(formatPriceShort(850_000_000)).toBe('850 tr');
    expect(formatPriceShort(null)).toBe('');
  });
});

