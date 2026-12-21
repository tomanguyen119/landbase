import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { CompareDialog } from './CompareDialog';
import type { InvUnit } from './model';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const u = (id: number, unitNo: string, extra: Partial<InvUnit> = {}): InvUnit => ({
  propertyId: id, propertyCode: `B-${unitNo}`, unitNo, floorNo: unitNo.slice(0, -2), wing: 'A', netAreaM2: 68.5, status: 'AVAILABLE', openDefectCount: 0,
  propertyTypeCode: 'CH2', bedrooms: 2, bathrooms: 2, direction: 'SE', viewDescription: 'View sông', priceExVat: 3_990_000_000, subdivisionId: 7, ...extra,
});

function setup(units: InvUnit[], pricesVisible = true) {
  const onClose = vi.fn();
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={qc}>
      <CompareDialog units={units} onClose={onClose} pricesVisible={pricesVisible} typeName={(c) => `Loại ${c}`} wingLabel={(c) => c}
        buildingLabel={(id) => (id === 7 ? 'Tòa B' : '')} />
    </QueryClientProvider>,
  );
  return { onClose };
}
const rowOf = (label: string) => screen.getByRole('rowheader', { name: label }).closest('tr')!;

beforeAll(() => {
});
beforeEach(() => { http.get.mockReset().mockReturnValue(new Promise(() => {})); });
afterEach(cleanup);

describe('CompareDialog', () => {
  const units = [
    u(1, '1201', { netAreaM2: 90, priceExVat: 5_000_000_000, direction: 'N' }),
    u(2, '805', { netAreaM2: 55, priceExVat: 2_100_000_000, bedrooms: 1, bathrooms: 1 }),
    u(3, '1502', { priceExVat: null }),
  ];

  it('lays the units side by side and marks the largest area and the lowest price', () => {
    setup(units);
    const dialog = screen.getByRole('dialog', { name: 'So sánh căn' });
    expect(within(dialog).getAllByRole('columnheader').map((h) => h.textContent)).toEqual(['Tiêu chí', 'B-1201', 'B-805', 'B-1502']);
    expect(within(rowOf('Tòa')).getAllByText('Tòa B')).toHaveLength(3);
    expect(within(rowOf('Phòng')).getByText('1PN · 1WC')).toBeTruthy();
    expect(within(rowOf('Hướng cửa')).getByText('Bắc')).toBeTruthy();
    const net = within(rowOf('DT thông thủy (m²)')).getAllByRole('cell');
    expect(net[0]!.textContent).toContain('(Diện tích lớn nhất)');
    expect(net[1]!.textContent).not.toContain('lớn nhất');
    const price = within(rowOf('Giá trước VAT')).getAllByRole('cell');
    expect(price[1]!.textContent).toContain('(Giá thấp nhất)');
    expect(price[2]!.textContent).toBe('—');
    // no gross area in the grid data → dashes, nothing marked
    expect(within(rowOf('DT tim tường (m²)')).getAllByText('—')).toHaveLength(3);
  });

  it('hides prices when they are not visible and closes', () => {
    const { onClose } = setup(units.slice(0, 2), false);
    expect(screen.queryByRole('rowheader', { name: 'Giá trước VAT' })).toBeNull();
    expect(screen.queryByText(/tỷ/)).toBeNull();
    for (const b of screen.getAllByRole('button', { name: 'Đóng' })) fireEvent.click(b); // header X and footer button
    expect(onClose).toHaveBeenCalledTimes(2);
  });
});
