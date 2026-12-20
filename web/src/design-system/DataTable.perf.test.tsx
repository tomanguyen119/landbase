import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { DataTable, sortRows, type DataColumn } from './DataTable';

/**
 * Wave 3 performance (20-PERFORMANCE-REPORT.md): long lists render a window of rows, sorting is memoised and reads each value once,
 * scrolling inside a row does not re-render. Time budgets are loose (shared CI machines); the measured numbers are printed for the report.
 */
afterEach(cleanup);
type P = { code: string; area: number | null; owner: string };
const N = 5000;
const parcels: P[] = Array.from({ length: N }, (_, i) => ({
  code: `TĐ-${String((i * 7919) % N).padStart(5, '0')}`,
  area: i % 97 === 0 ? null : ((i * 37) % 1000) + 0.5,
  owner: ['Nguyễn Văn An', 'Trần Thị Bình', 'Lê Hoàng Cường', 'Phạm Đức Dũng'][i % 4]!,
}));
const valueArea = (r: P) => r.area;
const columns = (cell?: (r: P) => string): DataColumn<P>[] => [
  { key: 'code', header: 'Mã thửa', value: (r) => r.code, sortable: true, cell },
  { key: 'owner', header: 'Chủ sở hữu', value: (r) => r.owner, sortable: true },
  { key: 'area', header: 'Diện tích', value: valueArea, numeric: true, sortable: true },
];
const bodyRows = () => screen.getAllByRole('row').filter((r) => r.querySelector('td'));
const log = (what: string, ms: number) => console.info(`[perf] ${what}: ${ms.toFixed(1)} ms`);

describe('DataTable performance (5,000 rows)', () => {
  it('renders only a window of rows and moves the window on scroll', () => {
    const t0 = performance.now();
    render(<DataTable caption="Thửa đất" columns={columns()} rows={parcels} rowKey={(r) => r.code} />);
    const ms = performance.now() - t0;
    log('first render 5,000 rows (windowed)', ms);
    expect(screen.getByRole('table').getAttribute('aria-rowcount')).toBe(String(N + 1));
    // viewport 512 px (jsdom has no layout) / 40 px rows + 1 + 8 overscan below; spacer rows have no cells
    expect(bodyRows().length).toBeLessThanOrEqual(30);
    expect(ms).toBeLessThan(1500);

    const scroller = screen.getByRole('table').parentElement!;
    scroller.scrollTop = 40 * 2500;
    const t1 = performance.now();
    fireEvent.scroll(scroller);
    log('scroll to row 2,500', performance.now() - t1);
    expect(bodyRows().length).toBeLessThanOrEqual(40);
    expect(bodyRows()[0]!.getAttribute('aria-rowindex')).toBe(String(2500 - 8 + 2));
  });

  it('sorts 5,000 rows once per sort change, not on every render with inline columns', () => {
    const spy = vi.fn(valueArea);
    const cols = () => columns().map((c) => (c.key === 'area' ? { ...c, value: spy, cell: (r: P) => String(r.area ?? '—') } : c));
    const { rerender } = render(<DataTable caption="Thửa đất" columns={cols()} rows={parcels} rowKey={(r) => r.code} />);
    const t0 = performance.now();
    fireEvent.click(screen.getByRole('button', { name: 'Sắp xếp theo Diện tích' }));
    log('sort 5,000 rows by area (click → render)', performance.now() - t0);
    expect(spy).toHaveBeenCalledTimes(N); // each value read once
    expect(bodyRows()[0]!.textContent).toContain('0.5');
    spy.mockClear();
    rerender(<DataTable caption="Thửa đất" columns={cols()} rows={parcels} rowKey={(r) => r.code} />); // new columns array, same rows and sort
    expect(spy).toHaveBeenCalledTimes(0);

    const t1 = performance.now();
    fireEvent.click(screen.getByRole('button', { name: 'Sắp xếp theo Mã thửa' }));
    const ms = performance.now() - t1;
    log('sort 5,000 rows by Vietnamese text code (click → render)', ms);
    expect(bodyRows()[0]!.textContent).toContain('TĐ-00000');
    expect(ms).toBeLessThan(1500);
  });

  it('scrolling inside the same row does not re-render the rows', () => {
    const cell = vi.fn((r: P) => r.code);
    render(<DataTable caption="Thửa đất" columns={columns(cell)} rows={parcels} rowKey={(r) => r.code} />);
    const scroller = screen.getByRole('table').parentElement!;
    cell.mockClear();
    scroller.scrollTop = 10;
    fireEvent.scroll(scroller);
    scroller.scrollTop = 30;
    fireEvent.scroll(scroller);
    expect(cell).not.toHaveBeenCalled();
    scroller.scrollTop = 45;
    fireEvent.scroll(scroller);
    expect(cell).toHaveBeenCalled();
  });

  it('sortRows keeps the order it had before the collator cache (natural, Vietnamese, empty last, stable)', () => {
    const rows = [{ c: 'A-10' }, { c: 'a-2' }, { c: '' }, { c: 'Đ-1' }, { c: 'D-1' }, { c: 'A-2' }];
    const cols: DataColumn<{ c: string }>[] = [{ key: 'c', header: 'c', value: (r) => r.c }];
    const expected = [...rows].map((r, i) => [r, i] as const).sort(([a, ia], [b, ib]) => {
      if ((a.c === '') !== (b.c === '')) return a.c === '' ? 1 : -1;
      return a.c.localeCompare(b.c, 'vi', { numeric: true, sensitivity: 'base' }) || ia - ib;
    }).map(([r]) => r.c);
    expect(sortRows(rows, cols, { key: 'c', dir: 'asc' }).map((r) => r.c)).toEqual(expected);
  });
});
