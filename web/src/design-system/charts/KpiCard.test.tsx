import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { KpiCard } from './KpiCard';

afterEach(cleanup);

describe('KpiCard footer without a comparison', () => {
  it('shows the share of the larger figure when one is given', () => {
    render(<KpiCard value={189} unit="NUMBER" share={{ of: 366, label: 'Tổng sản phẩm' }} scope="Bộ lọc thời gian: Toàn bộ" />);
    expect(screen.getByTestId('kpi-share').textContent).toContain('51,6 %');
    expect(screen.getByTestId('kpi-share').textContent).toContain('Tổng sản phẩm');
    expect(screen.queryByTestId('kpi-scope')).toBeNull();
  });
  it('falls back to the scope when the share would not be a real part (bigger than the whole, or no whole)', () => {
    render(<KpiCard value={400} unit="NUMBER" share={{ of: 366, label: 'Tổng' }} scope="Bộ lọc thời gian: Toàn bộ" />);
    expect(screen.queryByTestId('kpi-share')).toBeNull();
    expect(screen.getByTestId('kpi-scope')).toBeTruthy();
  });
});
