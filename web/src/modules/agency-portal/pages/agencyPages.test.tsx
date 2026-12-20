import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { ToastProvider } from '../../../design-system';
import { AgencyCommissionPage } from './AgencyCommissionPage';

/** Agency portal pages on the design system – wave 2. */
const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

function mount(node: ReactNode, extra?: ReactNode) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><ToastProvider><MemoryRouter><Routes><Route path="/" element={node} />{extra}</Routes></MemoryRouter></ToastProvider></QueryClientProvider>);
}
const statement = { id: 4, statementNo: 'BK-04', legalEntityId: 1, partnerId: 2, partnerName: 'Đại lý X', periodFrom: '2026-11-01', periodTo: '2026-11-30', totalAmount: 12_500_000,
  lineCount: 0, status: 'SUBMITTED', submittedBy: 1, approvedBy: null, approvedAt: null, paymentReference: null, paidDate: null, agencyResponse: null, agencyResponseNote: null,
  agencyRespondedAt: null, cancelReason: null, createdBy: 1, createdAt: '2026-12-01T00:00:00Z', rowVersion: 'r', lines: [], units: [] };

beforeEach(() => { http.get.mockReset(); http.post.mockReset(); });
afterEach(cleanup);

describe('Agency commission', () => {
  it('opens a statement in a side panel from the table (keyboard) and confirms it through the same API', async () => {
    http.get.mockImplementation(async (path: string) => {
      if (path === '/agency/me/commission/statements') return [statement];
      if (path === '/agency/me/commission/statements/4') return statement;
      if (path === '/agency/me/commission/lines') return [];
      throw new Error(path);
    });
    http.post.mockResolvedValue(statement);
    mount(<AgencyCommissionPage />);
    const table = await screen.findByRole('table', { name: 'Bảng kê hoa hồng' });
    const row = await within(table).findByRole('row', { name: 'BK-04' });
    expect(within(row).getByText(/12\.500\.000/).closest('td')?.className).toContain('num');
    fireEvent.keyDown(row, { key: 'Enter' });
    const drawer = await screen.findByRole('dialog', { name: /BK-04/ });
    expect((within(drawer).getByRole('button', { name: 'Khiếu nại' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(within(drawer).getByRole('button', { name: 'Xác nhận bảng kê' }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/agency/me/commission/statements/4/confirm', { note: undefined }));
    expect(await screen.findByText('Đã gửi: Xác nhận bảng kê.')).toBeTruthy();
  });
});
