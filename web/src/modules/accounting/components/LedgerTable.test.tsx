import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { LedgerTable } from './LedgerTable';

afterEach(cleanup);

type Row = { id: number; code: string; debit: number };
const rows: Row[] = [{ id: 1, code: '141', debit: 100 }, { id: 2, code: '331', debit: 0 }];

describe('LedgerTable (module-local, proposed for promotion)', () => {
  it('renders header groups, numeric columns right-aligned in tabular figures, a leading row in tbody and totals in tfoot', () => {
    render(<LedgerTable<Row> caption="Sổ" rows={rows} rowKey={(r) => r.id}
      groups={[{ key: 'a', label: '', span: 1 }, { key: 'p', label: 'Phát sinh', span: 1 }]}
      columns={[{ key: 'code', header: 'Tài khoản', cell: (r) => r.code }, { key: 'debit', header: 'Nợ', numeric: true, cell: (r) => r.debit || '' }]}
      leading={[{ key: 'o', tone: 'muted', cells: { code: 'Đầu kỳ', debit: 5 } }]}
      totals={[{ key: 't', cells: { code: 'Cộng', debit: 100 } }]} />);
    expect(screen.getByRole('table', { name: 'Sổ' })).toBeTruthy();
    expect(screen.getByRole('columnheader', { name: 'Phát sinh' })).toBeTruthy();
    const cell = screen.getAllByText('100').find((e) => e.closest('tbody'))!;
    expect(cell.className).toContain('num');
    expect(cell.className).toContain('text-right');
    expect(screen.getByText('Đầu kỳ').closest('tbody')).toBeTruthy();
    expect(screen.getByText('Cộng').closest('tfoot')).toBeTruthy();
  });

  it('clickable rows are keyboard reachable (Tab, Enter) and named', () => {
    const open = vi.fn();
    render(<LedgerTable<Row> caption="Sổ" rows={rows} rowKey={(r) => r.id} onRowClick={open} rowLabel={(r) => `TK ${r.code}`} selectedKey={2}
      columns={[{ key: 'code', header: 'Tài khoản', cell: (r) => r.code }]} />);
    const row = screen.getByRole('row', { name: 'TK 141' });
    expect(row.getAttribute('tabindex')).toBe('0');
    fireEvent.keyDown(row, { key: 'Enter' });
    expect(open).toHaveBeenCalledWith(rows[0]);
    expect(screen.getByRole('row', { name: 'TK 331' }).getAttribute('aria-current')).toBe('true');
  });

  it('shows the detail row under a line and an empty state without rows', () => {
    render(<LedgerTable<Row> caption="Sổ" rows={rows} rowKey={(r) => r.id} detail={(r) => (r.id === 1 ? 'Chi tiết 141' : null)}
      columns={[{ key: 'code', header: 'Tài khoản', cell: (r) => r.code }]} />);
    expect(within(screen.getByRole('table')).getByText('Chi tiết 141').closest('td')!.getAttribute('colspan')).toBe('1');
    cleanup();
    render(<LedgerTable<Row> caption="Sổ" rows={[]} rowKey={(r) => r.id} empty="Chưa có dòng." columns={[{ key: 'code', header: 'Tài khoản', cell: (r) => r.code }]} />);
    expect(screen.getByText('Chưa có dòng.')).toBeTruthy();
  });

  it('the copies in finance, budget, asset and procurement are identical (modules may not import each other)', () => {
    const read = (m: string) => readFileSync(resolve(__dirname, `../../${m}/components/LedgerTable.tsx`), 'utf8');
    const mine = read('accounting');
    for (const m of ['finance', 'budget', 'asset', 'procurement']) expect(read(m), m).toBe(mine);
  });
});
