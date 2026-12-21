import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import '../platform/i18n';
import { DesignSystemGallery } from './Gallery';
import { semantic } from './tokens';

afterEach(cleanup);

describe('DesignSystemGallery', () => {
  it('renders every component in light and dark', () => {
    render(<DesignSystemGallery />);
    const light = screen.getByTestId('gallery-light');
    const dark = screen.getByTestId('gallery-dark');
    expect(light.className).toBe('light');
    expect(dark.className).toBe('dark');
    for (const pane of [light, dark]) {
      const w = within(pane);
      expect(w.getAllByRole('table').length).toBe(3);
      expect(w.getByRole('table', { name: 'Sổ mẫu' })).toBeTruthy();
      expect(w.getByRole('list', { name: 'Lịch sử (mẫu)' })).toBeTruthy();
      expect(w.getByRole('list', { name: 'Bộ biểu tượng LandCore' }).querySelectorAll('svg[data-lc-icon]').length).toBeGreaterThanOrEqual(80);
      expect(w.getByRole('region', { name: 'Nguyễn Văn An' })).toBeTruthy();
      expect(w.getByRole('group', { name: 'Kết quả kiểm tra (mẫu)' })).toBeTruthy();
      expect(w.getByRole('tablist', { name: 'Hồ sơ' })).toBeTruthy();
      expect(w.getByRole('radiogroup', { name: 'Giao diện' })).toBeTruthy();
      expect(w.getByRole('toolbar', { name: 'Công cụ bản đồ' })).toBeTruthy();
      expect(w.getByRole('navigation', { name: 'Phân trang' })).toBeTruthy();
      expect(w.getByRole('switch', { name: 'Hiện ranh giới' })).toBeTruthy();
      for (const k of Object.keys(semantic)) expect(w.getAllByText(k).length).toBeGreaterThan(0);
    }
    fireEvent.click(within(light).getByRole('button', { name: 'Hộp thoại' }));
    expect(screen.getByRole('dialog', { name: 'Hộp thoại' })).toBeTruthy();
  });
});
