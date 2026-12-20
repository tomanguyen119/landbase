import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { DataTable, sortRows, type DataColumn } from './DataTable';

afterEach(cleanup);
type R = { code: string; area: number | null };
const rows: R[] = [{ code: 'B-10', area: 50 }, { code: 'A-2', area: null }, { code: 'A-10', area: 120.5 }];
const cols: DataColumn<R>[] = [
  { key: 'code', header: 'Mã', value: (r) => r.code, sortable: true },
  { key: 'area', header: 'Diện tích', value: (r) => r.area, numeric: true, sortable: true },
];
const codes = () => screen.getAllByRole('row').slice(1).map((r) => within(r).getAllByRole('cell')[0]!.textContent);

describe('DataTable', () => {
  it('sorts locally with aria-sort, natural Vietnamese order and empty values last', () => {
    render(<DataTable caption="Thửa" columns={cols} rows={rows} rowKey={(r) => r.code} />);
    expect(screen.getByRole('table', { name: 'Thửa' })).toBeTruthy();
    const codeHeader = screen.getByRole('columnheader', { name: /Mã/ });
    expect(codeHeader.getAttribute('aria-sort')).toBe('none');
    fireEvent.click(screen.getByRole('button', { name: 'Sắp xếp theo Mã' }));
    expect(codeHeader.getAttribute('aria-sort')).toBe('ascending');
    expect(codes()).toEqual(['A-2', 'A-10', 'B-10']);
    fireEvent.click(screen.getByRole('button', { name: 'Sắp xếp theo Mã' }));
    expect(codeHeader.getAttribute('aria-sort')).toBe('descending');
    expect(codes()).toEqual(['B-10', 'A-10', 'A-2']);
    fireEvent.click(screen.getByRole('button', { name: 'Sắp xếp theo Diện tích' }));
    expect(codes()).toEqual(['B-10', 'A-10', 'A-2']); // 50, 120.5, empty last
    fireEvent.click(screen.getByRole('button', { name: 'Sắp xếp theo Diện tích' }));
    expect(codes()).toEqual(['A-10', 'B-10', 'A-2']); // empty still last
  });
  it('numeric columns are right-aligned with tabular figures; empty values show a dash', () => {
    render(<DataTable caption="Thửa" columns={cols} rows={rows} rowKey={(r) => r.code} />);
    const cell = screen.getAllByRole('row')[2]!.querySelectorAll('td')[1]!;
    expect(cell.className).toContain('num');
    expect(cell.className).toContain('text-right');
    expect(cell.textContent).toBe('—');
  });
  it('controlled sort leaves the order to the server and reports changes', () => {
    const onSort = vi.fn();
    render(<DataTable caption="Thửa" columns={cols} rows={rows} rowKey={(r) => r.code} sort={{ key: 'area', dir: 'desc' }} onSortChange={onSort} />);
    expect(codes()).toEqual(['B-10', 'A-2', 'A-10']);
    fireEvent.click(screen.getByRole('button', { name: 'Sắp xếp theo Diện tích' }));
    expect(onSort).toHaveBeenCalledWith({ key: 'area', dir: 'asc' });
  });
  it('empty, loading and error states', () => {
    const { rerender } = render(<DataTable caption="Thửa" columns={cols} rows={[]} rowKey={(r) => r.code} />);
    expect(screen.getByText('Chưa có dữ liệu.')).toBeTruthy();
    rerender(<DataTable caption="Thửa" columns={cols} rows={[]} rowKey={(r) => r.code} empty="Chưa có thửa nào." />);
    expect(screen.getByText('Chưa có thửa nào.')).toBeTruthy();
    rerender(<DataTable caption="Thửa" columns={cols} rows={[]} rowKey={(r) => r.code} loading />);
    expect(screen.getByRole('table').closest('[aria-busy]')).toBeTruthy();
    rerender(<DataTable caption="Thửa" columns={cols} rows={[]} rowKey={(r) => r.code} error={new Error('x')} />);
    expect(screen.getByRole('alert')).toBeTruthy();
  });
  it('row click with mouse and Enter, but not from an inner button', () => {
    const onRow = vi.fn();
    const withBtn: DataColumn<R>[] = [...cols, { key: 'act', header: '', cell: () => <button>Sửa</button> }];
    render(<DataTable caption="Thửa" columns={withBtn} rows={rows} rowKey={(r) => r.code} onRowClick={onRow} rowLabel={(r) => r.code} />);
    const row = screen.getByRole('row', { name: 'A-2' });
    fireEvent.click(row);
    expect(onRow).toHaveBeenLastCalledWith(rows[1]);
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(onRow).toHaveBeenCalledTimes(2);
    fireEvent.click(within(row).getByRole('button', { name: 'Sửa' }));
    expect(onRow).toHaveBeenCalledTimes(2);
  });
  it('windows long lists (> 500 rows) and keeps aria-rowcount', () => {
    const many: R[] = Array.from({ length: 2000 }, (_, i) => ({ code: `T-${i}`, area: i }));
    render(<DataTable caption="Nhiều" columns={cols} rows={many} rowKey={(r) => r.code} />);
    expect(screen.getByRole('table').getAttribute('aria-rowcount')).toBe('2001');
    const rendered = screen.getAllByRole('row').length;
    expect(rendered).toBeLessThan(100);
    const scroller = screen.getByRole('table').parentElement!;
    scroller.scrollTop = 40 * 1000;
    fireEvent.scroll(scroller);
    expect(screen.getByText('T-1000')).toBeTruthy();
    expect(screen.queryByText('T-0')).toBeNull();
  });
  it('sortRows is stable and does not mutate', () => {
    const copy = [...rows];
    sortRows(rows, cols, { key: 'code', dir: 'asc' });
    expect(rows).toEqual(copy);
  });
});
