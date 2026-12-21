import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { ChartsView } from './ChartsView';
import type { InvUnit } from './model';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const st = (code: string, labelVi: string, sortOrder: number) => ({ code, labelVi, labelEn: code, isInitial: false, isTerminal: false, semanticGroup: null, sortOrder });
const catalog = {
  dimensions: [{ code: 'SALES', name: 'Bán hàng', ownerModule: 'sal', changeMode: 'EVENT', disabledByCategory: {},
    statuses: [st('AVAILABLE', 'Đang mở bán', 3), st('HOLD', 'Giữ chỗ', 5), st('LOCKED', 'Khóa nội bộ', 4)] }],
  transitions: [], constraints: [],
};

let id = 0;
const u = (floorNo: string, wing: string, status: string, extra: Partial<InvUnit> = {}): InvUnit =>
  ({ propertyId: ++id, propertyCode: `U${id}`, unitNo: String(id), netAreaM2: 60, status, openDefectCount: 0, floorNo, wing, ...extra });

// 3 floors, 2 wings: A has 4 units, B has 3
// SALES groups: OPEN 2, RESERVED 1, LOCKED 1, SIGNED 2, DEPOSITED 1 (7 units)
const units: InvUnit[] = [
  u('1', 'A', 'AVAILABLE', { bedrooms: 2, bathrooms: 2, priceExVat: 2_000_000_000 }),
  u('1', 'A', 'HOLD', { bedrooms: 2, bathrooms: 2, priceExVat: 3_000_000_000 }),
  u('10', 'A', 'LOCKED', { bedrooms: 3, bathrooms: 2, priceExVat: null }),
  u('2', 'B', 'AVAILABLE', { priceExVat: 4_500_000_000 }),
  u('2', 'B', 'CONTRACT_SIGNED', { bedrooms: 2, bathrooms: 2 }),
  u('10', 'A', 'CONTRACT_SIGNED', { bedrooms: 3, bathrooms: 2 }),
  u('1', 'B', 'DEPOSITED', { bedrooms: 2, bathrooms: 2 }),
];
const wings = [{ code: 'A', name: 'Dãy A' }, { code: 'B', name: '' }];

function renderView(props: Partial<Parameters<typeof ChartsView>[0]> = {}) {
  http.get.mockReset().mockImplementation((path: string) =>
    path === '/prop/status-catalog' ? Promise.resolve(catalog) : Promise.reject(new Error(`unexpected ${path}`)));
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <ChartsView units={units} dimension="SALES" wings={wings} pricesVisible {...props} />
    </QueryClientProvider>,
  );
}
const card = (title: string) => screen.getByRole('heading', { name: title }).closest('article') as HTMLElement;

beforeAll(() => {
});
afterEach(cleanup);

describe('ChartsView (bảng hàng – biểu đồ)', () => {
  it('renders every card of the dashboard and the toolbar', () => {
    renderView();
    for (const title of ['Cơ cấu căn hộ theo trạng thái', 'Tỷ lệ bán hàng theo dãy', 'Tiến độ bán hàng', 'Tình hình bán hàng theo thời gian',
      'Cơ cấu sản phẩm', 'Phân bổ trạng thái theo tầng', 'Top 5 loại căn theo số căn đã ký HĐ', 'Giá trước VAT theo dãy'])
      expect(screen.getByRole('heading', { name: title })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Xuất Excel' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'In / PDF' })).toBeTruthy();
  });

  it('shows the status groups with count and share, zero groups muted in the legend, and picks a group', () => {
    const onPickGroup = vi.fn();
    renderView({ onPickGroup });
    const mix = card('Cơ cấu căn hộ theo trạng thái');
    const rows = within(mix).getAllByRole('listitem').map((li) => li.textContent);
    expect(rows).toEqual(['Mở bán228,6 %', 'Giữ chỗ114,3 %', 'Đã đặt cọc114,3 %', 'Đã ký HĐ228,6 %', 'Khóa114,3 %', 'Khác00 %']);
    expect(within(mix).getByRole('img').getAttribute('aria-label')).toBe(
      'Cơ cấu căn hộ theo trạng thái: tổng 7 căn; Mở bán 2 căn (28,6 %); Giữ chỗ 1 căn (14,3 %); Đã đặt cọc 1 căn (14,3 %); Đã ký HĐ 2 căn (28,6 %); Khóa 1 căn (14,3 %)');
    fireEvent.click(within(mix).getByRole('button', { name: /^Xem danh sách căn Đã ký HĐ/ }));
    expect(onPickGroup).toHaveBeenCalledWith('SIGNED');
    // a group without units is not a button
    expect(within(mix).queryByRole('button', { name: /Khác/ })).toBeNull();
  });

  it('uses the full SALES status of a unit when the grid carries it, whatever the lens', () => {
    const withAll = [u('1', 'A', 'X', { statuses: { sales: 'CONTRACT_SIGNED' } } as Partial<InvUnit>), u('1', 'A', 'Y', { statuses: { sales: 'AVAILABLE' } } as Partial<InvUnit>)];
    renderView({ units: withAll, dimension: 'HANDOVER' });
    expect(within(card('Tiến độ bán hàng')).getByTestId('gauge-value').textContent).toBe('50 %');
  });

  it('draws one 100 % bar per wing with its unit count and an aria text of its groups', () => {
    renderView();
    const byWing = card('Tỷ lệ bán hàng theo dãy');
    expect(within(byWing).getByRole('img', { name: 'Dãy A: 4 căn; Mở bán 1 căn (25 %); Giữ chỗ 1 căn (25 %); Đã ký HĐ 1 căn (25 %); Khóa 1 căn (25 %)' })).toBeTruthy();
    expect(within(byWing).getByText('4 căn')).toBeTruthy();
    // a wing without a name reads "Dãy B"
    expect(within(byWing).getByRole('img', { name: 'Dãy B: 3 căn; Mở bán 1 căn (33,3 %); Đã đặt cọc 1 căn (33,3 %); Đã ký HĐ 1 căn (33,3 %)' })).toBeTruthy();
    expect(within(byWing).getAllByText('25%').length).toBe(4);
  });

  it('shows one "all units" bar when the building has no wing layout', () => {
    renderView({ wings: [] });
    expect(within(card('Tỷ lệ bán hàng theo dãy')).getByRole('img', { name: /^Tất cả căn: 7 căn;/ })).toBeTruthy();
  });

  it('gauges the sales progress as signed / total, never counting held or deposited units', () => {
    renderView();
    const progress = card('Tiến độ bán hàng');
    expect(within(progress).getByTestId('gauge-value').textContent).toBe('28,6 %');
    expect(within(progress).getByRole('img', { name: 'Tiến độ bán hàng: đã ký HĐ 2/7 căn (28,6 %)' })).toBeTruthy();
    const terms = [...progress.querySelectorAll('dl > div')].map((d) => d.textContent);
    expect(terms).toEqual(['Đã ký HĐ228,6 %', 'Đã đặt cọc114,3 %', 'Giữ chỗ114,3 %', 'Còn mở bán228,6 %', 'Tổng7']);
    expect(within(progress).getByText(/giữ chỗ và đặt cọc không tính là đã bán/)).toBeTruthy();
  });

  it('shows the time series card as an empty state and only enables the "Tổng quan" period', () => {
    renderView();
    const timeline = card('Tình hình bán hàng theo thời gian');
    expect(within(timeline).getByText(/Chưa có API chuỗi thời gian giao dịch/)).toBeTruthy();
    expect(timeline.querySelector('svg[role="img"], [data-mark]')).toBeNull();
    const period = screen.getByRole('radiogroup', { name: 'Kỳ thống kê' });
    const radios = within(period).getAllByRole('radio');
    expect(radios.map((r) => (r as HTMLButtonElement).disabled)).toEqual([false, true, true, true, true, true]);
    expect(radios[0]!.getAttribute('aria-checked')).toBe('true');
    expect(within(period).getAllByTitle('Cần API chuỗi thời gian')).toHaveLength(5);
  });

  it('groups the product mix by room configuration, unknown last', () => {
    renderView();
    const rows = within(card('Cơ cấu sản phẩm')).getAllByRole('listitem').map((li) => li.textContent);
    expect(rows).toEqual(['2PN · 2WC457,1 %', '3PN · 2WC228,6 %', 'Chưa khai báo114,3 %']);
  });

  it('draws one column per floor, lowest floor first, with a tooltip on focus, and picks a floor', () => {
    const onPickFloor = vi.fn();
    renderView({ onPickFloor });
    const floors = card('Phân bổ trạng thái theo tầng');
    const cols = within(within(floors).getByRole('list', { name: 'Phân bổ trạng thái theo tầng' })).getAllByRole('button');
    expect(cols.map((c) => c.getAttribute('aria-label'))).toEqual([
      'Tầng 1: 3 căn; Mở bán 1 căn (33,3 %); Giữ chỗ 1 căn (33,3 %); Đã đặt cọc 1 căn (33,3 %)',
      'Tầng 2: 2 căn; Mở bán 1 căn (50 %); Đã ký HĐ 1 căn (50 %)',
      'Tầng 10: 2 căn; Đã ký HĐ 1 căn (50 %); Khóa 1 căn (50 %)',
    ]);
    fireEvent.focus(cols[1]!);
    const tip = within(floors).getByTestId('floor-tooltip');
    expect(tip.textContent).toContain('Tầng 2, Tổng: 2 căn');
    expect(tip.textContent).toContain('Đã ký HĐ1(50 %)');
    fireEvent.click(cols[2]!);
    expect(onPickFloor).toHaveBeenCalledWith('10');
  });

  it('ranks the unit types by signed units with their signed ratio', () => {
    renderView();
    const top = card('Top 5 loại căn theo số căn đã ký HĐ');
    const rows = within(top).getAllByRole('row').slice(1).map((r) => [...r.querySelectorAll('td')].map((c) => c.textContent));
    expect(rows).toEqual([
      ['1', '3PN · 2WC', '1', '50 %'],
      ['2', '2PN · 2WC', '1', '25 %'],
      ['3', 'Chưa khai báo', '0', '0 %'],
    ]);
  });

  it('exports the aggregated tables as CSV', () => {
    const created: Blob[] = [];
    const url = vi.spyOn(URL, 'createObjectURL').mockImplementation((b) => { created.push(b as Blob); return 'blob:x'; });
    const revoke = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => {});
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    renderView({ fileName: 'd600-bieu-do.csv' });
    fireEvent.click(screen.getByRole('button', { name: 'Xuất Excel' }));
    expect(created).toHaveLength(1);
    expect(click).toHaveBeenCalledTimes(1);
    url.mockRestore(); revoke.mockRestore(); click.mockRestore();
  });

  it('prints through the browser', () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => {});
    renderView();
    fireEvent.click(screen.getByRole('button', { name: 'In / PDF' }));
    expect(print).toHaveBeenCalled();
    print.mockRestore();
  });

  it('shows min / average / max price before VAT per wing and how many units have a price', () => {
    renderView();
    const price = card('Giá trước VAT theo dãy');
    expect(within(price).getByText('2/4 căn có giá')).toBeTruthy();
    expect(within(price).getByText('2 tỷ')).toBeTruthy();
    expect(within(price).getByText('2,5 tỷ')).toBeTruthy();
    expect(within(price).getByText('3 tỷ')).toBeTruthy();
    expect(within(price).getByText('1/3 căn có giá')).toBeTruthy();
    expect(within(price).getAllByText('4,5 tỷ').length).toBe(3);
  });

  it('leaves the price card out when prices are not visible, and shows an empty state without units', () => {
    renderView({ pricesVisible: false });
    expect(screen.queryByRole('heading', { name: 'Giá trước VAT theo dãy' })).toBeNull();
    expect(screen.queryByText(/tỷ/)).toBeNull();
    cleanup();
    renderView({ units: [] });
    expect(screen.getByText('Không có căn nào khớp bộ lọc để vẽ biểu đồ.')).toBeTruthy();
  });
});
