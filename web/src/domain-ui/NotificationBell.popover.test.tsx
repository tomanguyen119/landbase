import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../platform/i18n';
import { NotificationBell } from './NotificationBell';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }));
vi.mock('../platform/http/client', () => ({ http }));
vi.mock('../platform/realtime/useNotificationStream', () => ({ useNotificationStream: () => 'polling' }));

describe('NotificationBell popover (design system)', () => {
  afterEach(cleanup);

  it('opens, closes with Escape (focus back on the bell) and on a click outside', async () => {
    http.get.mockResolvedValue({ items: [{ id: 1, category: 'X', title: 'Phê duyệt mới', body: null, entityType: null, entityId: null,
      createdAt: '2026-12-01T02:00:00Z', readAt: null }], unread: 1 });
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><NotificationBell /><button type="button">Tài khoản</button></QueryClientProvider>);
    const bell = screen.getByRole('button', { name: 'Thông báo' });
    fireEvent.click(bell);
    expect(await screen.findByText('Phê duyệt mới')).toBeTruthy();
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' });
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(bell);

    fireEvent.click(bell);
    expect(screen.getByRole('dialog')).toBeTruthy();
    fireEvent.mouseDown(screen.getByRole('button', { name: 'Tài khoản' }));
    expect(screen.queryByRole('dialog')).toBeNull();
  });
});
