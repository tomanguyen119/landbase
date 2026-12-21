import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import type { StudioResult } from '../studio';
import { StudioChart } from './StudioChart';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const result: StudioResult = {
  dataset: 'LEADS', rowCount: 2, truncated: false, limit: 1000,
  columns: [{ key: 'SourceChannel', label: 'Nguồn', type: 'TEXT', kind: 'DIMENSION' }, { key: 'Leads', label: 'Số lead', type: 'NUMBER', kind: 'MEASURE' }],
  rows: [['FACEBOOK', 3], ['ZALO', 1]],
  labels: { SourceChannel: { FACEBOOK: 'Facebook', ZALO: 'Zalo OA' } },
};

function renderChart(r: StudioResult = result) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}>
    <StudioChart result={r} title="Lead theo nguồn" label={(_c, v) => String(v)} table={<table data-testid="studio-table"><tbody><tr><td>x</td></tr></tbody></table>} />
  </QueryClientProvider>);
}

describe('StudioChart (ADR-084)', () => {
  afterEach(cleanup);
  beforeEach(() => { http.get.mockReset().mockResolvedValue({ items: [] }); });

  it('draws a bar chart by default with tenant labels and switches to pie, table and back', () => {
    renderChart();
    const group = screen.getByRole('radiogroup', { name: 'Kiểu biểu đồ' });
    expect(within(group).getByRole('radio', { name: /Cột/ }).getAttribute('aria-checked')).toBe('true');
    expect(within(group).queryByRole('radio', { name: /Đường/ })).toBeNull();
    expect(within(group).queryByRole('radio', { name: /Số liệu KPI/ })).toBeNull();
    expect(screen.getByTestId('chart-unfit').textContent).toContain('Đường, Số liệu KPI');
    const chart = screen.getByTestId('studio-chart');
    expect(chart.querySelector('[aria-label^="Facebook"]')).not.toBeNull();
    expect(screen.getByTestId('studio-table')).toBeTruthy();

    fireEvent.click(within(group).getByRole('radio', { name: /Tròn/ }));
    expect(within(group).getByRole('radio', { name: /Tròn/ }).getAttribute('aria-checked')).toBe('true');
    expect(screen.getByTestId('studio-chart').querySelector('[data-mark="slice"]')).not.toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Ẩn bảng số liệu' }));
    expect(screen.queryByTestId('studio-table')).toBeNull();

    fireEvent.click(within(group).getByRole('radio', { name: /Bảng/ }));
    expect(screen.queryByTestId('studio-chart')).toBeNull();
    expect(screen.getByTestId('studio-table')).toBeTruthy();
  });

  it('shows a single number as a KPI card', () => {
    renderChart({ ...result, columns: [result.columns[1]!], rows: [[4]], labels: null });
    expect(screen.getByRole('radio', { name: /Số liệu KPI/ }).getAttribute('aria-checked')).toBe('true');
    expect(screen.getByTestId('studio-chart').textContent).toContain('4');
  });
});
