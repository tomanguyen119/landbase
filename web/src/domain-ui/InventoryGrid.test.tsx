import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { InventoryGrid, nextGridPos, type GridCellView } from './InventoryGrid';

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
