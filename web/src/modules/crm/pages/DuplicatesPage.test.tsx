import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { DuplicatesPage } from './DuplicatesPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const pair = { id: 7, entityType: 'CUSTOMER', leftId: 11, rightId: 12, matchKeys: 'PHONE', score: 80, status: 'OPEN', createdAt: '2026-12-18T07:00:00Z' };

function renderPage(permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><DuplicatesPage /></MemoryRouter></QueryClientProvider>);
}

describe('DuplicatesPage – customer merge (ADR-061)', () => {
  beforeEach(() => {
    http.get.mockReset().mockResolvedValue([pair]);
    http.post.mockReset().mockResolvedValue({ ...pair, status: 'MERGED' });
  });

  it('keeps the chosen record and sends the reason; the merge needs a reason', async () => {
    renderPage(['crm.duplicate.resolve', 'crm.customer.merge']);
    fireEvent.click(await screen.findByRole('button', { name: 'Giữ #11' }));
    const merge = screen.getByRole('button', { name: 'Gộp' });
    expect((merge as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Lý do gộp (lưu vào nhật ký)'), { target: { value: 'Cùng một người' } });
    fireEvent.click(merge);
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/crm/duplicates/7/merge', { survivorId: 11, reason: 'Cùng một người' }));
  });

  it('offers no merge without crm.customer.merge', async () => {
    renderPage(['crm.duplicate.resolve']);
    await screen.findByRole('button', { name: 'Không trùng' });
    expect(screen.queryByRole('button', { name: 'Giữ #11' })).toBeNull();
  });
});
