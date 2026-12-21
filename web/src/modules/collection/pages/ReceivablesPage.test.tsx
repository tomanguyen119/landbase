import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { ReceivablesPage } from './ReceivablesPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const installment = { id: 5, transactionId: 9, transactionNo: 'GD001', projectId: 1, scheduleNo: 'LTT1', scheduleKind: 'CONTRACT', seqNo: 2,
  installmentName: 'Đợt 2', component: 'PRINCIPAL', dueDate: '2026-12-20', graceDays: 0, amountDue: 1_000_000, amountPaid: 0, outstanding: 1_000_000,
  status: 'DUE', daysPastDue: 0 };
const page = { items: [installment], page: 1, pageSize: 50, total: 1, totals: { count: 1, outstanding: 1_000_000, overdueOutstanding: 0 } };

function renderPage(permissions: string[], available: boolean) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  http.get.mockReset().mockImplementation((path: string) => Promise.resolve(path === '/ai/drafts/availability' ? { available } : page));
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><ReceivablesPage /></MemoryRouter></QueryClientProvider>);
}

describe('ReceivablesPage – AI reminder draft (ADR-072)', () => {
  afterEach(cleanup);
  beforeEach(() => {
    http.post.mockReset().mockResolvedValue({ installmentId: 5, contractNo: 'HD-01', transactionNo: 'GD001', installmentName: 'Đợt 2', dueDate: '2026-12-20',
      amountOutstanding: 1_000_000, draft: 'Kính gửi Quý khách, đợt 2 HĐ HD-01 số tiền 1.000.000 đồng đến hạn 20/12/2026.', status: 'DRAFTED',
      model: 'm', fallbackUsed: false, notices: [], traceId: 't' });
  });

  it('shows the draft in an editable box labelled as an AI suggestion; nothing is sent', async () => {
    renderPage(['col.schedule.view', 'ai.assistant.use'], true);
    fireEvent.click((await screen.findAllByRole('button', { name: /Soạn tin nhắc nợ/ }))[0]!); // table row + phone card both render in jsdom
    const box = await screen.findByLabelText('Bản nháp do AI gợi ý – kiểm tra trước khi gửi');
    expect((box as HTMLTextAreaElement).value).toContain('HD-01');
    fireEvent.change(box, { target: { value: 'Sửa lại' } });
    expect((box as HTMLTextAreaElement).value).toBe('Sửa lại');
    expect(http.post).toHaveBeenCalledTimes(1);
    expect(http.post).toHaveBeenCalledWith('/col/installments/5/ai-draft-reminder');
  });

  it('hides the button when AI is off / not configured or without the assistant permission', async () => {
    renderPage(['col.schedule.view', 'ai.assistant.use'], false);
    await screen.findAllByText('Đợt 2', { exact: false });
    await waitFor(() => expect(http.get).toHaveBeenCalledWith('/ai/drafts/availability', undefined, expect.anything()));
    expect(screen.queryByRole('button', { name: /Soạn tin nhắc nợ/ })).toBeNull();

    cleanup();
    renderPage(['col.schedule.view'], true);
    await screen.findAllByText('Đợt 2', { exact: false });
    expect(screen.queryByRole('button', { name: /Soạn tin nhắc nợ/ })).toBeNull();
  });
});
