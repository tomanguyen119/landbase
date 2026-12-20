import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useAuthStore } from '../platform/auth/authStore';
import '../platform/i18n';
import { ChangePasswordPage } from './ChangePasswordPage';
import { dayKey, groupByDay, MAX_TAKE, NotificationsPage } from './NotificationsPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../platform/http/client', () => ({ http }));

const n = (id: number, createdAt: string, readAt: string | null = null, category = 'APPROVAL_PENDING') =>
  ({ id, category, title: `Thông báo ${id}`, body: null, entityType: null, entityId: null, createdAt, readAt });

describe('change password', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ mustChangePassword: false, me: null }); });
  const page = () => render(<MemoryRouter><ChangePasswordPage /></MemoryRouter>);

  it('says a change is required only when the server forces it, with no way back', () => {
    useAuthStore.setState({ mustChangePassword: true });
    page();
    expect(screen.getByRole('alert').textContent).toContain('Bạn cần đổi mật khẩu trước khi tiếp tục');
    expect(screen.queryByRole('link')).toBeNull();
  });

  it('is a voluntary change with a back link otherwise', () => {
    page();
    expect(screen.queryByText(/Bạn cần đổi mật khẩu trước khi tiếp tục/)).toBeNull();
    expect(screen.getByText('Nhập mật khẩu hiện tại và mật khẩu mới.')).toBeTruthy();
    expect(screen.getAllByRole('link').length).toBeGreaterThan(0);
  });
});

describe('notifications history', () => {
  afterEach(cleanup);

  it('groups by calendar day in Vietnam time', () => {
    expect(dayKey('2026-12-19T18:30:00Z')).toBe('2026-12-20');
    const g = groupByDay([n(3, '2026-12-20T03:00:00Z'), n(2, '2026-12-19T18:00:00Z'), n(1, '2026-12-19T09:00:00Z')]);
    expect(g.map((x) => [x.day, x.items.length])).toEqual([['2026-12-20', 2], ['2026-12-19', 1]]);
    expect(MAX_TAKE).toBe(200);
  });

  it('lists the notifications, filters unread and links approvals to the inbox', async () => {
    http.get.mockReset().mockImplementation((_u: string, p: { unreadOnly?: boolean }) => Promise.resolve(p?.unreadOnly
      ? { items: [n(2, '2026-12-01T03:00:00Z')], unread: 1 }
      : { items: [n(2, '2026-12-01T03:00:00Z'), n(1, '2026-12-01T02:00:00Z', '2026-12-01T05:00:00Z', 'AUTOMATION')], unread: 1 }));
    http.post.mockReset().mockResolvedValue({});
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><MemoryRouter><NotificationsPage /></MemoryRouter></QueryClientProvider>);
    expect(await screen.findByText('Thông báo 1')).toBeTruthy();
    expect(http.get).toHaveBeenCalledWith('/me/notifications', { take: 50 }, expect.anything());
    expect(screen.getAllByRole('link', { name: 'Mở hộp phê duyệt' })).toHaveLength(1);
    fireEvent.click(within(screen.getByRole('radiogroup')).getByRole('radio', { name: /Chưa đọc/ }));
    await vi.waitFor(() => expect(http.get).toHaveBeenCalledWith('/me/notifications', { take: 50, unreadOnly: true }, expect.anything()));
    await vi.waitFor(() => expect(screen.queryByText('Thông báo 1')).toBeNull());
  });
});
