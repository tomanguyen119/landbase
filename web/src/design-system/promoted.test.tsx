import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { ActionBar } from './ActionBar';
import { ButtonLink } from './ButtonLink';
import { ChartCard } from './ChartCard';
import { ContactCard, PersonCell } from './ContactCard';
import { DetailRows, DetailSection, SourceNote } from './DetailSection';
import { PhotoPicker } from './PhotoPicker';
import { Timeline } from './Timeline';
import { ToggleGroup } from './ToggleGroup';

afterEach(cleanup);

// Components promoted from module-local copies in wave 3 (a01-consolidation). LedgerTable has its own LedgerTable.test.tsx.
describe('promoted design-system components', () => {
  it('ButtonLink is a real link styled as a button', () => {
    render(<MemoryRouter><ButtonLink to="/app/projects/7" variant="primary">Mở dự án</ButtonLink></MemoryRouter>);
    const a = screen.getByRole('link', { name: 'Mở dự án' });
    expect(a.getAttribute('href')).toBe('/app/projects/7');
    expect(a.className).toContain('text-on-primary');
  });

  it('ActionBar is a named toolbar with an optional test id', () => {
    render(<ActionBar label="Thao tác" testId="bar"><button type="button">Lưu</button></ActionBar>);
    const bar = screen.getByRole('toolbar', { name: 'Thao tác' });
    expect(bar.getAttribute('data-testid')).toBe('bar');
    expect(within(bar).getByRole('button', { name: 'Lưu' })).toBeTruthy();
  });

  it('ContactCard shows name, subtitle, badges and lines exactly as given; PersonCell shows the sub line only when present', () => {
    render(<ContactCard name="Trần Thị B" subtitle="Đại lý" badges={<span>Đang hoạt động</span>}
      lines={[{ key: 'p', label: 'Điện thoại', value: '09** *** 123' }]} actions={<button type="button">Gọi</button>} />);
    const card = screen.getByRole('region', { name: 'Trần Thị B' });
    expect(within(card).getByText('Đại lý')).toBeTruthy();
    expect(within(card).getByText('09** *** 123')).toBeTruthy();
    expect(within(card).getByRole('button', { name: 'Gọi' })).toBeTruthy();
    cleanup();
    render(<PersonCell name="Lê C" sub="DL-01" />);
    expect(screen.getByText('DL-01').className).toContain('num');
    cleanup();
    const { container } = render(<PersonCell name="Lê C" />);
    expect(screen.getByText('Lê C')).toBeTruthy();
    expect(container.querySelectorAll('.num')).toHaveLength(0);
  });

  it('DetailSection names its section and DetailRows shows "—" for empty values', () => {
    render(<DetailSection id="legal" title="Pháp lý"><DetailRows rows={[['Số GCN', 'AB 123'], ['Ngày cấp', null]]} /><SourceNote>Nguồn: sổ</SourceNote></DetailSection>);
    const section = screen.getByRole('region', { name: 'Pháp lý' });
    expect(section.getAttribute('data-section')).toBe('legal');
    expect(within(section).getByText('—')).toBeTruthy();
    expect(within(section).getByText('Nguồn: sổ')).toBeTruthy();
  });

  it('ChartCard switches between chart and table view', () => {
    render(<ChartCard title="Dòng tiền" table={<p>Bảng số liệu</p>}><p>Biểu đồ</p></ChartCard>);
    expect(screen.getByText('Biểu đồ')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Xem dạng bảng' }));
    expect(screen.getByText('Bảng số liệu')).toBeTruthy();
    expect(screen.queryByText('Biểu đồ')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Xem biểu đồ' }));
    expect(screen.getByText('Biểu đồ')).toBeTruthy();
  });

  it('Timeline lists the given steps in order, with an empty state and connectors between steps only', () => {
    const { container } = render(<Timeline label="Lịch sử" items={[
      { key: 1, title: 'Tạo', meta: '01/12/2026' },
      { key: 2, title: 'Duyệt', tone: 'success', body: 'Đồng ý', aside: <span>Đã duyệt</span> },
    ]} />);
    const list = screen.getByRole('list', { name: 'Lịch sử' });
    expect(within(list).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Tạo01/12/2026', 'DuyệtĐã duyệtĐồng ý']);
    expect(container.querySelectorAll('[data-connector]')).toHaveLength(1);
    expect(within(list).getAllByRole('listitem')[1]!.getAttribute('data-tone')).toBe('success');
    cleanup();
    render(<Timeline label="Lịch sử" items={[]} empty="Chưa có thay đổi." />);
    expect(screen.getByText('Chưa có thay đổi.')).toBeTruthy();
    expect(screen.queryByRole('list')).toBeNull();
  });

  it('ToggleGroup is a radio group that reports the chosen value', () => {
    const onChange = vi.fn();
    render(<ToggleGroup label="Kết quả" value="PASS" onChange={onChange}
      options={[{ value: 'PASS', label: 'Đạt', tone: 'success' }, { value: 'FAIL', label: 'Không đạt', tone: 'danger' }]} />);
    expect(screen.getByRole('group', { name: 'Kết quả' })).toBeTruthy();
    expect((screen.getByRole('radio', { name: 'Đạt' }) as HTMLInputElement).checked).toBe(true);
    fireEvent.click(screen.getByRole('radio', { name: 'Không đạt' }));
    expect(onChange).toHaveBeenCalledWith('FAIL');
  });

  it('PhotoPicker adds picked files (camera or chooser) and removes one before sending', () => {
    const onChange = vi.fn();
    const a = new File(['a'], 'a.jpg', { type: 'image/jpeg' });
    const b = new File(['b'], 'b.jpg', { type: 'image/jpeg' });
    const { rerender } = render(<PhotoPicker label="Ảnh" accept="image/*" files={[a]} onChange={onChange} />);
    expect(screen.getByRole('group', { name: 'Ảnh' })).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Ảnh – Chọn tệp'), { target: { files: [b] } });
    expect(onChange).toHaveBeenLastCalledWith([a, b]);
    expect((screen.getByLabelText('Ảnh – Chụp ảnh') as HTMLInputElement).getAttribute('capture')).toBe('environment');
    rerender(<PhotoPicker label="Ảnh" accept="image/*" files={[a, b]} onChange={onChange} />);
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ tệp a.jpg' }));
    expect(onChange).toHaveBeenLastCalledWith([b]);
  });
});

describe('AddInDialog trigger', () => {
  it('keeps a 44px hit area on touch screens (::after), without overriding the coarse-pointer size with a fixed min-height', async () => {
    const { AddInDialog, addInDialogTriggerCls } = await import('./actions');
    render(<AddInDialog label="Thêm liên hệ">{() => <p>Form</p>}</AddInDialog>);
    const b = screen.getByRole('button', { name: 'Thêm liên hệ' });
    expect(b.className).not.toContain('!min-h-8');
    expect(addInDialogTriggerCls).toMatch(/\[@media\(pointer:coarse\)\]:after:-inset-y-1\.5/); // 32 + 2 × 6 = 44px
    fireEvent.click(b);
    expect(await screen.findByText('Form')).toBeTruthy();
  });
});
