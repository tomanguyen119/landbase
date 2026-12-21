import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { COLUMNS_STORAGE_KEY, ListView, type ListViewProps } from './ListView';
import type { InvUnit } from './model';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const download = vi.hoisted(() => vi.fn());
vi.mock('./model', async (orig) => ({ ...(await orig<typeof import('./model')>()), downloadText: download }));

const st = (code: string, labelVi: string, sortOrder: number) => ({ code, labelVi, labelEn: code, isInitial: false, isTerminal: false, semanticGroup: null, sortOrder });
const catalog = {
  dimensions: [{ code: 'SALES', name: 'Bán hàng', ownerModule: 'sal', changeMode: 'EVENT', disabledByCategory: {},
    statuses: [st('AVAILABLE', 'Đang mở bán', 1), st('HOLD', 'Giữ chỗ', 2)] }],
  transitions: [], constraints: [],
};

const u = (id: number, floorNo: string, unitNo: string, extra: Partial<InvUnit> = {}): InvUnit => ({
  propertyId: id, propertyCode: `T1-${unitNo}`, unitNo, floorNo, wing: 'A', netAreaM2: 68.5, status: 'AVAILABLE', openDefectCount: 0,
  propertyTypeCode: 'CH2', bedrooms: 2, bathrooms: 2, direction: 'SE', viewDescription: 'View sông', priceExVat: 3_990_000_000, ...extra,
});
const units: InvUnit[] = [
  u(1, '2', '201', { priceExVat: 5_000_000_000, netAreaM2: 90, subdivisionId: 7 }),
  u(2, '10', '1002', { priceExVat: 2_100_000_000, netAreaM2: 55, status: 'HOLD', wing: '__other' }),
  u(3, '2', '202'),
  u(4, '9', '901', { priceExVat: null, netAreaM2: null }),
];

type Props = Omit<ListViewProps, 'checked' | 'onChecked'> & { initialChecked?: number[] };

/** The page owns the checked ids: a small stateful host. */
function Host({ initialChecked = [], ...props }: Props) {
  const [checked, setChecked] = useState<number[]>(initialChecked);
  return <ListView {...props} checked={checked} onChecked={setChecked} />;
}

function setup(props: Partial<Props> = {}) {
  const onSelect = vi.fn();
  const onCompare = vi.fn();
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const all: Props = { units, dimension: 'SALES', selectedId: null, onSelect, onCompare, pricesVisible: true, typeName: (c: string) => `Loại ${c}`,
    wingLabel: (c: string) => (c === '__other' ? 'Khác' : c), buildingLabel: (id?: number) => (id === 7 ? 'Tòa B' : ''), fileName: 'bang-hang', ...props };
  const view = render(<QueryClientProvider client={qc}><Host {...all} /></QueryClientProvider>);
  return { ...view, onSelect, onCompare, qc };
}
const bodyRows = () => within(screen.getAllByRole('rowgroup')[1]!).getAllByRole('row');
const codes = () => bodyRows().map((r) => within(r).getAllByRole('cell')[1]!.textContent);
const header = (name: string) => screen.getByRole('columnheader', { name: new RegExp(name) });

beforeAll(() => {
});
beforeEach(() => {
  http.get.mockReset().mockImplementation((path: string) => (path === '/prop/status-catalog' ? Promise.resolve(catalog) : Promise.reject(new Error(path))));
  download.mockReset();
  localStorage.removeItem(COLUMNS_STORAGE_KEY);
});
afterEach(cleanup);

describe('ListView', () => {
  it('lists units floor high → low, then unit number, in a captioned table', async () => {
    setup();
    expect(screen.getByRole('table')).toBeTruthy();
    expect(codes()).toEqual(['T1-1002', 'T1-901', 'T1-201', 'T1-202']);
    expect(header('Tầng').getAttribute('aria-sort')).toBe('descending');
    expect(screen.getAllByText('2PN · 2WC', { selector: 'div' })).toHaveLength(4);
    expect(screen.getByText('Khác')).toBeTruthy();
    expect(screen.getAllByText('Đông Nam').length).toBe(4);
    expect(await screen.findByText('Giữ chỗ')).toBeTruthy();
  });

  it('sorts by price (empty last) and by code, with aria-sort', () => {
    setup();
    const priceBtn = within(header('Giá trước VAT')).getByRole('button');
    fireEvent.click(priceBtn);
    expect(header('Giá trước VAT').getAttribute('aria-sort')).toBe('ascending');
    expect(header('Tầng').getAttribute('aria-sort')).toBe('none');
    expect(codes()).toEqual(['T1-1002', 'T1-202', 'T1-201', 'T1-901']);
    fireEvent.click(priceBtn);
    expect(codes()).toEqual(['T1-201', 'T1-202', 'T1-1002', 'T1-901']);
    fireEvent.click(within(header('Mã căn')).getByRole('button'));
    expect(codes()).toEqual(['T1-201', 'T1-202', 'T1-901', 'T1-1002']);
    expect(screen.getByText('5 tỷ')).toBeTruthy();
  });

  it('never renders prices when they are hidden', () => {
    setup({ pricesVisible: false });
    expect(screen.queryByRole('columnheader', { name: /Giá/ })).toBeNull();
    expect(screen.queryByText(/tỷ/)).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Xuất Excel' }));
    const csv = download.mock.calls[0]![1] as string;
    expect(csv).not.toMatch(/Giá|3990000000/);
  });

  it('row click / Enter opens the unit and the selected row is highlighted; checkboxes do not', () => {
    const { onSelect, rerender, qc } = setup();
    fireEvent.click(screen.getByText('T1-201'));
    expect(onSelect).toHaveBeenCalledWith(1);
    fireEvent.keyDown(screen.getByText('T1-901').closest('tr')!, { key: 'Enter' });
    expect(onSelect).toHaveBeenLastCalledWith(4);
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn T1-202' }));
    expect(onSelect).toHaveBeenCalledTimes(2);
    fireEvent.click(screen.getByRole('button', { name: 'Mở chi tiết T1-1002' }));
    expect(onSelect).toHaveBeenLastCalledWith(2);
    expect(onSelect).toHaveBeenCalledTimes(3);
    rerender(<QueryClientProvider client={qc}><Host units={units} dimension="SALES" selectedId={3} onSelect={onSelect} pricesVisible
      typeName={(c) => c} wingLabel={(c) => c} fileName="x" /></QueryClientProvider>);
    expect(screen.getByText('T1-202').closest('tr')!.getAttribute('aria-current')).toBe('true');
    expect(screen.getByText('T1-201').closest('tr')!.getAttribute('aria-current')).toBeNull();
  });

  it('exports the checked rows, or every row when none is checked', async () => {
    setup();
    await screen.findByText('Giữ chỗ'); // status catalogue loaded → CSV carries status labels
    fireEvent.click(screen.getByRole('button', { name: 'Xuất Excel' }));
    expect(download).toHaveBeenCalledWith('bang-hang.csv', expect.any(String));
    const all = (download.mock.calls[0]![1] as string).split('\r\n');
    expect(all).toHaveLength(5);
    expect(all[0]).toContain('Giá trước VAT');
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn T1-201' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn T1-901' }));
    expect(screen.getByText('Đã chọn 2 căn')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Xuất Excel' }));
    const some = (download.mock.calls[1]![1] as string).split('\r\n');
    expect(some).toHaveLength(3);
    expect(some[1]).toMatch(/^T1-901,,9,A,Loại CH2,2PN · 2WC,,,Đông Nam,View sông,,Đang mở bán$/);
    expect(some[2]).toContain('T1-201,Tòa B,2,A');
    expect(some[2]).toContain('5000000000');
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn tất cả căn trên trang' }));
    expect(screen.getByText('Đã chọn 4 căn')).toBeTruthy();
  });

  it('pages 10 / 20 / 50 / 100 units at a time', () => {
    const many = Array.from({ length: 125 }, (_, i) => u(100 + i, String(1 + Math.floor(i / 5)), String(100 + i)));
    setup({ units: many.slice(0, 25) });
    expect(bodyRows()).toHaveLength(10);
    expect(screen.getByTestId('list-range').textContent).toBe('1 – 10 của 25 căn');
    fireEvent.click(screen.getByRole('button', { name: 'Trang 3' }));
    expect(bodyRows()).toHaveLength(5);
    expect(screen.getByTestId('list-range').textContent).toBe('21 – 25 của 25 căn');
    fireEvent.change(screen.getByRole('combobox', { name: 'Số căn mỗi trang' }), { target: { value: '50' } });
    expect(bodyRows()).toHaveLength(25);
    expect(screen.getByRole('button', { name: 'Trang sau' }).hasAttribute('disabled')).toBe(true);
  });

  it('offers 100 per page and numbered pages with a gap', () => {
    const many = Array.from({ length: 125 }, (_, i) => u(100 + i, String(1 + Math.floor(i / 5)), String(100 + i)));
    setup({ units: many });
    const size = screen.getByRole('combobox', { name: 'Số căn mỗi trang' });
    expect(within(size).getAllByRole('option').map((o) => o.textContent)).toEqual(['10', '20', '50', '100']);
    expect(screen.getByRole('button', { name: 'Trang 13' })).toBeTruthy();
    expect(screen.getByText('…')).toBeTruthy();
    fireEvent.change(size, { target: { value: '100' } });
    expect(bodyRows()).toHaveLength(100);
    expect(screen.getByTestId('list-range').textContent).toBe('1 – 100 của 125 căn');
    fireEvent.click(screen.getByRole('button', { name: 'Trang 2' }));
    expect(bodyRows()).toHaveLength(25);
  });

  it('groups the two areas under "Diện tích", hides a column from the menu and remembers it', () => {
    const { unmount } = setup();
    expect(screen.getByRole('columnheader', { name: 'Diện tích (m²)' }).getAttribute('colspan')).toBe('2');
    expect(screen.getByRole('columnheader', { name: 'Tim tường' })).toBeTruthy();
    expect(screen.getByText('Tòa B')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Cột' }));
    const menu = screen.getByRole('dialog', { name: 'Chọn cột hiển thị' });
    expect((within(menu).getByRole('checkbox', { name: /Mã căn/ }) as HTMLInputElement).disabled).toBe(true);
    fireEvent.click(within(menu).getByRole('checkbox', { name: 'Hướng view' }));
    fireEvent.click(within(menu).getByRole('checkbox', { name: 'Diện tích (m²) · Tim tường' }));
    expect(screen.queryByRole('columnheader', { name: 'Hướng view' })).toBeNull();
    expect(screen.queryByText('View sông')).toBeNull();
    expect(screen.getByRole('columnheader', { name: 'Diện tích (m²)' }).getAttribute('colspan')).toBe('1');
    expect(JSON.parse(localStorage.getItem('lc.inventory.list.columns')!)).toEqual(['view', 'grossArea']);
    unmount();
    setup();
    expect(screen.queryByRole('columnheader', { name: 'Hướng view' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Cột' }));
    fireEvent.click(screen.getByRole('button', { name: 'Khôi phục mặc định' }));
    expect(screen.getByRole('columnheader', { name: 'Hướng view' })).toBeTruthy();
  });

  it('sorts by building and by status (catalogue order)', async () => {
    setup();
    await screen.findByText('Giữ chỗ');
    fireEvent.click(within(header('Trạng thái')).getByRole('button'));
    expect(header('Trạng thái').getAttribute('aria-sort')).toBe('ascending');
    expect(codes().at(-1)).toBe('T1-1002');
    fireEvent.click(within(header('Tòa')).getByRole('button'));
    expect(codes()[0]).toBe('T1-201');
  });

  it('enables "So sánh" for 2 to 4 checked units and hands over their ids; "Bỏ chọn" clears', () => {
    const { onCompare } = setup();
    expect(screen.queryByRole('toolbar')).toBeNull();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn T1-201' }));
    const compare = () => screen.getByRole('button', { name: 'So sánh' });
    expect(compare().hasAttribute('disabled')).toBe(true);
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn T1-1002' }));
    expect(compare().hasAttribute('disabled')).toBe(false);
    fireEvent.click(compare());
    expect(onCompare).toHaveBeenCalledWith([2, 1]);
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn tất cả căn trên trang' }));
    expect(compare().hasAttribute('disabled')).toBe(false);
    expect(screen.getByText('Đã chọn 4 căn')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ chọn' }));
    expect(screen.queryByRole('toolbar')).toBeNull();
    expect(screen.queryByRole('button', { name: 'So sánh' })).toBeNull();
  });

  it('shows checked units from the parent (controlled)', () => {
    setup({ initialChecked: [3] });
    expect((screen.getByRole('checkbox', { name: 'Chọn T1-202' }) as HTMLInputElement).checked).toBe(true);
    expect(screen.getByText('Đã chọn 1 căn')).toBeTruthy();
    expect(screen.getByText('T1-202').closest('tr')!.getAttribute('data-checked')).toBe('true');
  });
});
