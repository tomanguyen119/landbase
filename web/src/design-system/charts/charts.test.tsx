import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { contrast, semantic } from '../tokens';
import {
  BarChart, barDomain, ChartFrame, chartCss, deltaPct, formatCategory, formatCompact, formatFull, formatPct, KpiCard, LineChart, linePath,
  lineValues, niceTicks, PieChart, pieSlices, SERIES_DARK, SERIES_LIGHT, smoothPath, TableWidget, BRAND_DARK, BRAND_LIGHT, type CategoryData,
} from '.';

import { legendShort } from './PieChart';

afterEach(cleanup);

const data: CategoryData = {
  categories: ['2026-01', '2026-02', '2026-03'],
  series: [{ key: 'a', label: 'Đặt cọc', values: [3, 5, null] }, { key: 'b', label: 'Ký HĐ', values: [1, 2, 4] }],
  unit: 'NUMBER',
};

describe('chart formatting (vi-VN)', () => {
  it('compacts VND as tỷ / triệu (non-breaking) and keeps counts whole', () => {
    expect(formatCompact(12_500_000_000, 'VND')).toBe('12,5\u00a0tỷ');
    expect(formatCompact(12_500_000_000, 'VND', true)).toBe('12,5\u00a0tỷ\u00a0₫');
    expect(formatCompact(350_000_000, 'VND')).toBe('350\u00a0triệu');
    expect(formatCompact(2_400_000, 'VND')).toBe('2,4\u00a0triệu');
    expect(formatCompact(12_480)).toBe('12.480');
    expect(formatCompact(null)).toBe('—');
    expect(formatFull(1_234_567.6, 'VND')).toBe('1.234.568\u00a0₫');
    expect(formatFull(2.5)).toBe('2,5');
  });
  it('computes deltas and clean ticks', () => {
    expect(deltaPct(120, 100)).toBeCloseTo(20);
    expect(deltaPct(5, 0)).toBeNull();
    expect(formatPct(12.34)).toBe('+12 %');
    expect(formatPct(-4.25)).toBe('−4,3 %');
    expect(niceTicks(0, 87, 4)).toEqual([0, 25, 50, 75, 100]);
    expect(niceTicks(-30, 70, 4)).toEqual([-50, -25, 0, 25, 50, 75]);
    expect(niceTicks(0, 0)).toEqual([0, 0.2, 0.4, 0.6, 0.8, 1]);
    expect(formatCategory('2026-03')).toBe('T3/2026');
    expect(formatCategory('2026-03-05')).toBe('05/03/2026');
    expect(formatCategory('AVAILABLE')).toBe('AVAILABLE');
  });
});

describe('chart palette', () => {
  it('has eight distinct slots per mode, a dark set selected for the dark surface, and CSS for both modes', () => {
    expect(new Set(SERIES_LIGHT).size).toBe(8);
    expect(new Set(SERIES_DARK).size).toBe(8);
    for (const c of SERIES_DARK) expect(contrast(c, semantic.surface!.dark)).toBeGreaterThanOrEqual(3);
    const css = chartCss();
    expect(css).toContain('.lb-chart { --chart-1: #1f5ea8;');
    expect(css).toContain('.dark .lb-chart { --chart-1: #4a86dd;');
  });
  it('gives a single series the brand accent, ≥ 3:1 on the chart surface in both modes', () => {
    expect(contrast(BRAND_LIGHT, semantic.surface!.light)).toBeGreaterThanOrEqual(3);
    expect(contrast(BRAND_DARK, semantic.surface!.dark)).toBeGreaterThanOrEqual(3);
    expect(chartCss()).toContain(`--chart-brand: ${BRAND_LIGHT};`);
  });
});

describe('BarChart', () => {
  it('draws grouped bars, a legend for two series and a tooltip on keyboard focus', () => {
    const { container } = render(<BarChart data={data} title="Sự kiện" />);
    expect(container.querySelectorAll('[data-mark="bar"]')).toHaveLength(5);   // one value is null
    expect(screen.getByLabelText('Chú giải').textContent).toContain('Đặt cọc');
    fireEvent.focus(screen.getAllByTestId('bar-hit')[1]!);
    const tip = screen.getByRole('tooltip');
    expect(tip.textContent).toContain('T2/2026');
    expect(tip.textContent).toContain('5Đặt cọc');
    expect(tip.textContent).toContain('2Ký HĐ');
  });
  it('stacks and computes the stacked domain; single series gets direct labels, no legend', () => {
    expect(barDomain(data, true)).toEqual([0, 7]);
    expect(barDomain({ ...data, series: [{ key: 'n', label: 'x', values: [-2, 3, 1] }] }, false)).toEqual([-2, 3]);
    const one: CategoryData = { categories: ['A', 'B'], series: [{ key: 's', label: 'Số', values: [1_500_000_000, 300_000_000] }], unit: 'VND' };
    const { container } = render(<BarChart data={one} orientation="HORIZONTAL" />);
    expect(screen.queryByLabelText('Chú giải')).toBeNull();
    expect(container.textContent).toContain('1,5\u00a0tỷ');
    expect(container.textContent).toContain('300\u00a0triệu');
  });
});

describe('LineChart', () => {
  it('breaks the line at nulls, stacks running totals and steps the crosshair with the keyboard', () => {
    expect(linePath([{ x: 0, y: 0 }, null, { x: 2, y: 2 }, { x: 3, y: 3 }])).toBe('M0.0,0.0M2.0,2.0L3.0,3.0');
    expect(lineValues(data, true)).toEqual([[3, 5, 0], [4, 7, 4]]);
    // smoothing: breaks at nulls like linePath, passes through every point and stays flat at a local extreme (no overshoot)
    expect(smoothPath([{ x: 0, y: 0 }, null, { x: 2, y: 2 }, { x: 3, y: 3 }])).toBe('M0.0,0.0M2.0,2.0L3.0,3.0');
    const d = smoothPath([{ x: 0, y: 10 }, { x: 10, y: 0 }, { x: 20, y: 10 }]);
    expect(d).toMatch(/^M0\.0,10\.0C.* 10\.0,0\.0C.* 20\.0,10\.0$/);
    expect(d).toContain('6.7,0.0 10.0,0.0');   // horizontal tangent at the minimum
    render(<LineChart data={data} area />);
    const overlay = screen.getByTestId('line-overlay');
    fireEvent.focus(overlay);
    expect(screen.getByRole('tooltip').textContent).toContain('T3/2026');
    fireEvent.keyDown(overlay, { key: 'ArrowLeft' });
    expect(screen.getByRole('tooltip').textContent).toContain('T2/2026');
  });
});

describe('PieChart', () => {
  it('cuts a long "CODE – Name" legend label to its code', () => {
    expect(legendShort('SRR – Saigon Riverside Residences')).toBe('SRR');
    expect(legendShort('S1 – Khu A')).toBe('S1 – Khu A');
    expect(legendShort('Đang mở bán')).toBe('Đang mở bán');
  });
  it('folds past eight slices into "Khác" and drops non-positive values', () => {
    const items = Array.from({ length: 10 }, (_, i) => ({ label: `S${i}`, value: 10 - i }));
    const s = pieSlices([...items, { label: 'Âm', value: -1 }]);
    expect(s).toHaveLength(8);
    expect(s[7]).toEqual({ label: 'Khác', value: 3 + 2 + 1 });
    const { container } = render(<PieChart items={[{ label: 'A', value: 3 }, { label: 'B', value: 1 }]} unit="NUMBER" donut />);
    expect(container.querySelectorAll('[data-mark="slice"]')).toHaveLength(2);
    expect(screen.getByLabelText('Chú giải').textContent).toContain('75 %');
  });
});

describe('KpiCard and states', () => {
  it('colours the delta by direction × goodWhen and always shows icon + text', () => {
    const { rerender } = render(<KpiCard value={1_200_000_000} previous={1_000_000_000} unit="VND" trend={[1, 2, 3]} />);
    expect(screen.getByTestId('kpi-value').textContent).toContain('1,2\u00a0tỷ\u00a0₫');
    expect(screen.getByTestId('kpi-delta').className).toContain('text-success-fg');
    expect(screen.getByTestId('kpi-delta').textContent).toContain('+20 %');
    rerender(<KpiCard value={1_200_000_000} previous={1_000_000_000} unit="VND" goodWhen="DOWN" />);
    expect(screen.getByTestId('kpi-delta').className).toContain('text-danger-fg');
  });
  it('renders loading, error, empty and the table widget', () => {
    const { rerender } = render(<ChartFrame loading>x</ChartFrame>);
    expect(screen.getByRole('status').textContent).toContain('Đang tải');
    rerender(<ChartFrame error={new Error('x')} errorText={() => 'Không có quyền'}>x</ChartFrame>);
    expect(screen.getByRole('alert').textContent).toContain('Không có quyền');
    rerender(<ChartFrame empty>x</ChartFrame>);
    expect(screen.getByText(/Không có dữ liệu/)).toBeTruthy();
    rerender(<TableWidget columns={[{ key: 'a', label: 'Dự án' }, { key: 'b', label: 'Dư nợ', numeric: true, unit: 'VND' }]} rows={[['P1', 2_500_000]]} />);
    expect(screen.getByRole('table').textContent).toContain('2.500.000\u00a0₫');
  });
});
