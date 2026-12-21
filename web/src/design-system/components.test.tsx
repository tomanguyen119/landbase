import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import {
  Avatar, Badge, Button, Card, Checkbox, DatePicker, Dialog, Drawer, EmptyState, FilterBar, IconButton, Input, PageHeader, Pagination, pageList,
  Popover, SearchInput, SegmentedControl, Select, Sheet, Switch, Tabs, ToastProvider, Toolbar, Tooltip, initials, useToast, ThemeMenu,
} from './index';
import { useTheme } from '../platform/theme';

afterEach(cleanup);
const key = (el: Element, k: string, extra: object = {}) => fireEvent.keyDown(el, { key: k, ...extra });

describe('backward-compatible exports', () => {
  it('Button keeps variants and the old look for md; primary uses the on-primary token', () => {
    render(<Button variant="primary" loading>Lưu</Button>);
    const b = screen.getByRole('button', { name: 'Lưu' });
    expect(b.getAttribute('aria-busy')).toBe('true');
    expect((b as HTMLButtonElement).disabled).toBe(true);
    expect(b.className).toContain('text-on-primary');
    expect(b.className).toContain('px-3 py-1.5 text-sm');
  });
  it('Card, PageHeader, EmptyState keep their original props', () => {
    render(<>
      <Card title="Thẻ" actions={<button>Sửa</button>}>Nội dung</Card>
      <PageHeader title="Trang" actions={<button>Tạo</button>}>phụ đề</PageHeader>
      <EmptyState>Không có gì</EmptyState>
    </>);
    expect(screen.getByRole('heading', { level: 2, name: 'Thẻ' })).toBeTruthy();
    expect(screen.getByRole('heading', { level: 1, name: 'Trang' })).toBeTruthy();
    expect(screen.getByText('phụ đề')).toBeTruthy();
    expect(screen.getByText('Không có gì')).toBeTruthy();
  });
  it('PageHeader renders description, breadcrumb and toolbar slots', () => {
    render(<PageHeader title="Quỹ đất" description="Mô tả" breadcrumb="A / B" toolbar={<span>tb</span>} />);
    expect(screen.getByText('Mô tả')).toBeTruthy();
    expect(screen.getByText('A / B')).toBeTruthy();
    expect(screen.getByText('tb')).toBeTruthy();
  });
});

describe('IconButton / Badge / Avatar', () => {
  it('IconButton is named and reports pressed', () => {
    render(<IconButton label="Lớp bản đồ" icon={<svg />} pressed />);
    expect(screen.getByRole('button', { name: 'Lớp bản đồ' }).getAttribute('aria-pressed')).toBe('true');
  });
  it('Avatar shows Vietnamese initials and is named', () => {
    expect(initials('Nguyễn Văn An')).toBe('NA');
    expect(initials('ánh')).toBe('ÁN');
    expect(initials('')).toBe('?');
    render(<><Avatar name="Trần Thị Ánh" /><Badge tone="success" dot>Sẵn sàng</Badge></>);
    expect(screen.getByRole('img', { name: 'Trần Thị Ánh' }).textContent).toBe('TÁ');
    expect(screen.getByText('Sẵn sàng')).toBeTruthy();
  });
});

describe('form controls', () => {
  it('Input wires label, hint and error (aria-invalid, aria-describedby)', () => {
    render(<Input label="Mã thửa" hint="Theo sổ" error="Sai mã" />);
    const i = screen.getByLabelText('Mã thửa');
    expect(i.getAttribute('aria-invalid')).toBe('true');
    const ids = i.getAttribute('aria-describedby')!.split(' ');
    expect(ids.map((id) => document.getElementById(id)?.textContent)).toEqual(['Theo sổ', 'Sai mã']);
  });
  it('Select renders a placeholder and options', () => {
    render(<Select label="Loại" placeholder="— Chọn —" options={[{ value: 'A', label: 'Loại A' }]} />);
    const s = screen.getByLabelText('Loại') as HTMLSelectElement;
    expect(Array.from(s.options).map((o) => o.text)).toEqual(['— Chọn —', 'Loại A']);
  });
  it('DatePicker shows dd/mm/yyyy whatever the browser language and emits ISO dates', () => {
    const onChange = vi.fn();
    function Host() { const [v, setV] = useState('2026-04-24'); return <DatePicker label="Ngày cấp" value={v} min="2026-01-01" onChange={(iso) => { onChange(iso); setV(iso); }} />; }
    render(<Host />);
    const i = screen.getByLabelText('Ngày cấp') as HTMLInputElement;
    expect(i.type).toBe('text');
    expect(i.value).toBe('24/04/2026');
    fireEvent.change(i, { target: { value: '20122026' } });
    expect(onChange).toHaveBeenLastCalledWith('2026-12-20');
    expect(i.value).toBe('20/12/2026');
    fireEvent.change(i, { target: { value: '2026-12-21' } }); // pasted / autofilled ISO
    expect(onChange).toHaveBeenLastCalledWith('2026-12-21');
    expect(i.value).toBe('21/12/2026');
    fireEvent.change(i, { target: { value: '01/01/2020' } }); // before min: not reported
    expect(onChange).toHaveBeenCalledTimes(2);
    expect(screen.getByText(/dd\/mm\/yyyy/)).toBeTruthy();
    expect(i.getAttribute('aria-describedby')).toBeTruthy();
  });
  it('Input type="month" reads "Tháng M/yyyy" through MonthInput', () => {
    const onChange = vi.fn();
    render(<Input label="Kỳ báo cáo" type="month" value="2026-12" onChange={(e) => onChange(e.target.value)} />);
    expect(screen.getByRole('button', { name: 'Kỳ báo cáo' }).textContent).toBe('Tháng 12/2026');
    fireEvent.click(screen.getByRole('button', { name: 'Tháng trước' }));
    expect(onChange).toHaveBeenLastCalledWith('2026-11');
  });
  it('SearchInput clears with Esc and with the clear button', () => {
    function Host() { const [v, setV] = useState('abc'); return <><SearchInput value={v} onChange={setV} /><span data-testid="v">{v}</span></>; }
    render(<Host />);
    const box = screen.getByRole('searchbox', { name: 'Tìm kiếm' });
    key(box, 'Escape');
    expect(screen.getByTestId('v').textContent).toBe('');
    fireEvent.change(box, { target: { value: 'x' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xóa nội dung tìm kiếm' }));
    expect(screen.getByTestId('v').textContent).toBe('');
  });
  it('Switch is a role=switch toggled by click', () => {
    function Host() { const [on, setOn] = useState(false); return <Switch checked={on} onChange={setOn} label="Hiện ranh giới" />; }
    render(<Host />);
    const s = screen.getByRole('switch', { name: 'Hiện ranh giới' });
    expect(s.getAttribute('aria-checked')).toBe('false');
    fireEvent.click(s);
    expect(s.getAttribute('aria-checked')).toBe('true');
  });
  it('Checkbox supports indeterminate', () => {
    render(<Checkbox label="Chọn tất cả" indeterminate />);
    const c = screen.getByLabelText('Chọn tất cả') as HTMLInputElement;
    expect(c.indeterminate).toBe(true);
    expect(c.getAttribute('aria-checked')).toBe('mixed');
  });
});

describe('Tabs / SegmentedControl / Toolbar keyboard', () => {
  it('Tabs: arrows move and select, Home/End, only the selected tab is tabbable, panel is labelled', () => {
    function Host() {
      const [v, setV] = useState('a');
      return <Tabs label="Hồ sơ" value={v} onChange={setV} items={[{ id: 'a', label: 'A' }, { id: 'b', label: 'B', disabled: true }, { id: 'c', label: 'C' }]}>nội dung {v}</Tabs>;
    }
    render(<Host />);
    const a = screen.getByRole('tab', { name: 'A' });
    expect(a.getAttribute('aria-selected')).toBe('true');
    expect(screen.getByRole('tab', { name: 'C' }).tabIndex).toBe(-1);
    key(a, 'ArrowRight'); // skips the disabled tab
    const c = screen.getByRole('tab', { name: 'C' });
    expect(c.getAttribute('aria-selected')).toBe('true');
    expect(document.activeElement).toBe(c);
    expect(screen.getByRole('tabpanel').getAttribute('aria-labelledby')).toBe(c.id);
    key(c, 'Home');
    expect(screen.getByRole('tab', { name: 'A' }).getAttribute('aria-selected')).toBe('true');
    key(screen.getByRole('tab', { name: 'A' }), 'ArrowLeft'); // wraps
    expect(screen.getByRole('tab', { name: 'C' }).getAttribute('aria-selected')).toBe('true');
  });
  it('SegmentedControl is a radiogroup with arrow keys', () => {
    function Host() { const [v, setV] = useState<'x' | 'y'>('x'); return <SegmentedControl label="Chế độ" value={v} onChange={setV} options={[{ value: 'x', label: 'X' }, { value: 'y', label: 'Y' }]} />; }
    render(<Host />);
    const x = screen.getByRole('radio', { name: 'X' });
    expect(x.getAttribute('aria-checked')).toBe('true');
    key(x, 'ArrowRight');
    expect(screen.getByRole('radio', { name: 'Y' }).getAttribute('aria-checked')).toBe('true');
  });
  it('ThemeMenu sets the theme preference', () => {
    render(<ThemeMenu />);
    expect(screen.getByRole('radiogroup', { name: 'Giao diện' })).toBeTruthy();
    fireEvent.click(screen.getByRole('radio', { name: 'Tối' }));
    expect(useTheme.getState().preference).toBe('dark');
    fireEvent.click(screen.getByRole('radio', { name: 'Theo hệ thống' }));
    expect(useTheme.getState().preference).toBe('system');
  });
  it('Toolbar moves focus with arrows', () => {
    render(<Toolbar label="Công cụ"><button>1</button><button>2</button><button>3</button></Toolbar>);
    const [b1, , b3] = screen.getAllByRole('button');
    b1!.focus();
    key(b1!, 'ArrowLeft');
    expect(document.activeElement).toBe(b3);
    key(b3!, 'Home');
    expect(document.activeElement).toBe(b1);
  });
});

describe('overlays', () => {
  it('Dialog: focus moves inside, Tab is trapped, Esc closes, focus returns to the opener', () => {
    function Host() {
      const [open, setOpen] = useState(false);
      return <><button onClick={() => setOpen(true)}>Mở</button>
        <Dialog open={open} title="Xác nhận" onClose={() => setOpen(false)} footer={<button>OK</button>}><input aria-label="Lý do" /></Dialog></>;
    }
    render(<Host />);
    const opener = screen.getByRole('button', { name: 'Mở' });
    opener.focus();
    fireEvent.click(opener);
    expect(screen.getByRole('dialog', { name: 'Xác nhận' }).getAttribute('aria-modal')).toBe('true');
    expect(document.activeElement).toBe(screen.getByLabelText('Lý do'));
    const ok = screen.getByRole('button', { name: 'OK' });
    ok.focus();
    key(ok, 'Tab');
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Đóng' }));
    key(document.activeElement!, 'Tab', { shiftKey: true });
    expect(document.activeElement).toBe(ok);
    key(document.body, 'Escape');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(opener);
  });
  it('Drawer and Sheet close on Esc and on the scrim', () => {
    const onClose = vi.fn();
    const { rerender } = render(<Drawer open title="Chi tiết" onClose={onClose}><button>x</button></Drawer>);
    expect(screen.getByRole('dialog', { name: 'Chi tiết' })).toBeTruthy();
    key(document.body, 'Escape');
    expect(onClose).toHaveBeenCalledTimes(1);
    rerender(<Sheet open title="Bộ lọc" onClose={onClose}><button>y</button></Sheet>);
    fireEvent.click(document.querySelector('[aria-hidden].fixed')!);
    expect(onClose).toHaveBeenCalledTimes(2);
  });
  it('Popover toggles, sets aria-expanded and closes on Esc with focus back on the trigger', () => {
    render(<Popover label="Bộ lọc nhanh" trigger={<button>Lọc</button>}>Nội dung</Popover>);
    const t = screen.getByRole('button', { name: 'Lọc' });
    fireEvent.click(t);
    expect(t.getAttribute('aria-expanded')).toBe('true');
    expect(screen.getByRole('dialog', { name: 'Bộ lọc nhanh' })).toBeTruthy();
    key(screen.getByText('Nội dung'), 'Escape');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(t);
  });
  it('Tooltip shows on focus, is linked by aria-describedby and hides on Esc', () => {
    render(<Tooltip content="Đo khoảng cách"><button>Đo</button></Tooltip>);
    const b = screen.getByRole('button', { name: 'Đo' });
    const tip = document.getElementById(b.getAttribute('aria-describedby')!)!;
    expect(tip.hidden).toBe(true);
    fireEvent.focus(b);
    expect(tip.hidden).toBe(false);
    expect(tip.getAttribute('role')).toBe('tooltip');
    act(() => { window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })); });
    expect(tip.hidden).toBe(true);
  });
});

describe('Toast', () => {
  it('announces politely, errors as alerts, auto-dismisses', () => {
    vi.useFakeTimers();
    function Fire() { const t = useToast(); return <><button onClick={() => t.show({ title: 'Đã lưu' })}>a</button><button onClick={() => t.show({ title: 'Lỗi', tone: 'danger' })}>b</button></>; }
    render(<ToastProvider><Fire /></ToastProvider>);
    fireEvent.click(screen.getByRole('button', { name: 'a' }));
    fireEvent.click(screen.getByRole('button', { name: 'b' }));
    expect(screen.getByRole('status').textContent).toContain('Đã lưu');
    expect(screen.getByRole('alert').textContent).toContain('Lỗi');
    expect(screen.getByRole('region', { name: 'Thông báo' }).getAttribute('aria-live')).toBe('polite');
    act(() => { vi.advanceTimersByTime(5100); });
    expect(screen.queryByRole('status')).toBeNull();
    expect(screen.getByRole('alert')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Đóng thông báo' }));
    expect(screen.queryByRole('alert')).toBeNull();
    vi.useRealTimers();
  });
  it('useToast without a provider is a no-op', () => {
    function Fire() { const t = useToast(); return <button onClick={() => t.show({ title: 'x' })}>a</button>; }
    render(<Fire />);
    fireEvent.click(screen.getByRole('button', { name: 'a' }));
  });
});

describe('Pagination / FilterBar', () => {
  it('pageList collapses long ranges', () => {
    expect(pageList(1, 5)).toEqual([1, 2, 3, 4, 5]);
    expect(pageList(6, 20)).toEqual([1, 'gap', 5, 6, 7, 'gap', 20]);
  });
  it('Pagination marks the current page and disables prev on page 1', () => {
    const onPage = vi.fn();
    render(<Pagination page={1} pageSize={20} total={245} onPageChange={onPage} />);
    expect(screen.getByRole('navigation', { name: 'Phân trang' }).textContent).toContain('1–20 / 245');
    expect(screen.getByRole('button', { name: 'Trang 1' }).getAttribute('aria-current')).toBe('page');
    expect((screen.getByRole('button', { name: 'Trang trước' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Trang sau' }));
    expect(onPage).toHaveBeenCalledWith(2);
  });
  it('FilterBar shows the result count and removable chips', () => {
    const remove = vi.fn(), clear = vi.fn();
    render(<FilterBar resultCount={1234} active={[{ key: 'a', label: 'Loại: ODT', onRemove: remove }]} onClearAll={clear} />);
    expect(screen.getByText('1.234 kết quả')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ bộ lọc này' }));
    fireEvent.click(screen.getByRole('button', { name: 'Xóa bộ lọc' }));
    expect(remove).toHaveBeenCalled();
    expect(clear).toHaveBeenCalled();
  });
});
