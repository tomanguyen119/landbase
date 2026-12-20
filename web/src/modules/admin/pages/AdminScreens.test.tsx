import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import '../../../platform/i18n';
import type { User } from '../api';
import type { ApiClient } from '../apiKeysApi';
import { AdminHomePage, adminSections } from './AdminHomePage';
import { ApiKeysPage } from './ApiKeysPage';
import { apiKeyStats, userStats } from './SecurityCenterPage';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn() }));
vi.mock('../../../platform/http/client', () => ({ http }));

const me = (permissions: string[]) => useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null } });
const wrap = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><ConfirmProvider>{ui}</ConfirmProvider></MemoryRouter></QueryClientProvider>);
};

const user = (p: Partial<User>): User => ({ id: 1, userName: 'u', email: 'u@x.vn', fullName: 'U', userType: 'INTERNAL', isTenantAdmin: false, isLocked: false,
  mfaEnabled: true, status: 'ACTIVE', mustChangePassword: false, lastLoginAt: '2026-12-01T00:00:00Z', ...p });
const key = (p: Partial<ApiClient>): ApiClient => ({ id: 1, clientName: 'CRM đối tác', serviceUserId: 9, serviceUserName: 'svc_crm', keyPrefix: 'ab12',
  legalEntityIds: [1], status: 'ACTIVE', expiresAt: null, lastUsedAt: null, createdAt: '2026-11-01T00:00:00Z', ...p } as ApiClient);

describe('administration overview', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('groups only the screens the user may open', () => {
    const s = adminSections(['core.user.view', 'core.audit.view']);
    expect(s.map((x) => x.key)).toEqual(['access', 'monitoring']);
    expect(s[0]!.items.map((i) => i.to)).toEqual(['/app/admin/users']);
    expect(adminSections([])).toEqual([]);
  });

  it('filters the settings list without accents', () => {
    me(['core.user.view', 'core.role.view', 'core.audit.view']);
    wrap(<AdminHomePage />);
    expect(screen.getByRole('link', { name: /Trung tâm bảo mật/ })).toBeTruthy();
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'nhat ky' } });
    expect(screen.queryByRole('link', { name: /Người dùng/ })).toBeNull();
    expect(screen.getAllByRole('link').some((a) => a.getAttribute('href') === '/app/admin/audit-log')).toBe(true);
  });
});

describe('security center counts', () => {
  it('counts internal accounts only, from the fields the users API returns', () => {
    const s = userStats([
      user({ id: 1 }), user({ id: 2, isLocked: true, mfaEnabled: false }), user({ id: 3, mfaEnabled: false, mustChangePassword: true, lastLoginAt: null }),
      user({ id: 4, userType: 'PARTNER', mfaEnabled: false }),
    ]);
    expect(s).toEqual({ internal: 3, locked: 1, withoutMfa: 1, mfaKnown: true, mustChange: 1, neverSignedIn: 1 });
  });

  it('splits API keys into active, expired and revoked', () => {
    const now = new Date('2026-12-20T00:00:00Z');
    expect(apiKeyStats([key({ id: 1 }), key({ id: 2, expiresAt: '2026-12-01T00:00:00Z' }), key({ id: 3, status: 'REVOKED' })], now))
      .toEqual({ active: 1, expired: 1, revoked: 1 });
  });
});

describe('API keys', () => {
  afterEach(() => { cleanup(); useAuthStore.setState({ me: null }); });

  it('renders the keys table and revokes only after the confirm dialog', async () => {
    me(['core.apiclient.manage']);
    http.get.mockReset().mockImplementation((url: string) => Promise.resolve(url === '/core/api-clients' ? [key({})] : []));
    http.post.mockReset().mockResolvedValue({});
    wrap(<ApiKeysPage />);
    await screen.findByText('CRM đối tác');
    const table = screen.getByRole('table');
    expect(within(table).getAllByRole('columnheader').length).toBeGreaterThan(4);
    fireEvent.click(within(table).getByRole('button', { name: 'Thu hồi' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/CRM đối tác/)).toBeTruthy();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    expect(http.post).not.toHaveBeenCalled();
    fireEvent.click(within(table).getByRole('button', { name: 'Thu hồi' }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Thu hồi' }));
    await vi.waitFor(() => expect(http.post).toHaveBeenCalledWith('/core/api-clients/1/revoke'));
  });
});
