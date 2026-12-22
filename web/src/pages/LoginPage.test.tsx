import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useAuthStore } from '../platform/auth/authStore';
import { codeFromHash, parseQrLoginLink, qrLoginLink } from '../platform/auth/qrLogin';
import { resetSignInOptions } from '../platform/auth/signInOptions';
import '../platform/i18n';
import { HttpError } from '../platform/http/errors';
import { LoginPage } from './LoginPage';
import { ForgotPasswordPage, ResetPasswordPage } from './PasswordResetPages';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn(), del: vi.fn(), raw: vi.fn() }));
vi.mock('../platform/http/client', () => ({ http, refreshAccessToken: vi.fn(() => Promise.resolve(false)) }));

const me = { userId: 7, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions: [], stepUpUntil: null };
const CODE = 'Zk3v9QmL0aT7pXwYb2RcN5sHd8FgJ1eUoK4iV6yBnCq';

type Routes = Record<string, (body: unknown) => unknown>;
function api(routes: Routes) {
  http.raw.mockReset().mockImplementation((path: string, o: { body?: unknown } = {}) => {
    const h = routes[path];
    if (!h) return Promise.reject(new Error(`unexpected ${path}`));
    try {
      return Promise.resolve(h(o.body));
    } catch (e) {
      return Promise.reject(e);
    }
  });
  http.get.mockReset().mockResolvedValue(me);
}

const site = { tenantCodeRequired: false, tenantName: 'Công ty CP Địa ốc New Star', qrLoginEnabled: true };
const token = { accessToken: 'a.b.c', expiresAt: '2027-01-01T00:00:00Z', mustChangePassword: false };

function mount(path = '/auth/login') {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/auth/login" element={<LoginPage corner={<span data-testid="corner">VI</span>} />} />
        <Route path="/auth/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="/auth/reset-password" element={<ResetPasswordPage />} />
        <Route path="/app" element={<p>app home</p>} />
        <Route path="/app/projects" element={<p>projects</p>} />
        <Route path="/auth/change-password" element={<p>change password</p>} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('sign-in page (ADR-128)', () => {
  beforeEach(() => resetSignInOptions());
  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    useAuthStore.setState({ accessToken: null, me: null, mustChangePassword: false });
  });

  it('hides the tenant code on an address of one tenant, names the tenant and signs in without a code', async () => {
    const logins: unknown[] = [];
    api({ '/auth/options': () => site, '/auth/login': (b) => { logins.push(b); return token; } });
    mount('/auth/login?next=/app/projects');
    expect(await screen.findByText('Doanh nghiệp: Công ty CP Địa ốc New Star')).toBeTruthy();
    expect(screen.queryByLabelText('Mã doanh nghiệp')).toBeNull();
    expect(screen.getByTestId('corner')).toBeTruthy();   // slot for the language switcher
    fireEvent.change(screen.getByLabelText('Tên đăng nhập'), { target: { value: ' admin ' } });
    fireEvent.change(screen.getByLabelText('Mật khẩu', { selector: 'input' }), { target: { value: 'secret-pass-123' } });
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));
    expect(await screen.findByText('projects')).toBeTruthy();
    expect(logins).toEqual([{ tenantCode: '', userName: 'admin', password: 'secret-pass-123', otpCode: undefined }]);
    expect(useAuthStore.getState().accessToken).toBe('a.b.c');
  });

  it('asks for the tenant code when the address serves several tenants, and when the options cannot be read', async () => {
    const logins: unknown[] = [];
    api({ '/auth/options': () => ({ ...site, tenantCodeRequired: true, tenantName: null }), '/auth/login': (b) => { logins.push(b); return token; } });
    mount();
    const tenant = await screen.findByLabelText('Mã doanh nghiệp');
    expect(screen.getByText('Chào mừng bạn trở lại')).toBeTruthy();
    fireEvent.change(tenant, { target: { value: 'LANDCORE ' } });
    fireEvent.change(screen.getByLabelText('Tên đăng nhập'), { target: { value: 'admin' } });
    fireEvent.change(screen.getByLabelText('Mật khẩu', { selector: 'input' }), { target: { value: 'pw' } });
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));
    expect(await screen.findByText('app home')).toBeTruthy();
    expect(logins).toEqual([{ tenantCode: 'LANDCORE', userName: 'admin', password: 'pw', otpCode: undefined }]);

    cleanup();
    resetSignInOptions();
    api({ '/auth/options': () => { throw new HttpError(404, 'HTTP_404', 'Not Found'); } });
    mount();
    expect(await screen.findByLabelText('Mã doanh nghiệp')).toBeTruthy();
    expect(screen.queryByRole('tab', { name: /Mã QR/ })).toBeNull();   // an API without QR sign-in: password only
  });

  it('asks for the authenticator code after the password when two-step sign-in is on', async () => {
    let calls = 0;
    api({ '/auth/options': () => site, '/auth/login': () => { calls++; if (calls === 1) throw new HttpError(401, 'AUTH_MFA_REQUIRED', 'x'); return token; } });
    mount();
    fireEvent.change(await screen.findByLabelText('Tên đăng nhập'), { target: { value: 'admin' } });
    fireEvent.change(screen.getByLabelText('Mật khẩu', { selector: 'input' }), { target: { value: 'pw' } });
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));
    expect(await screen.findByLabelText('Mã xác thực')).toBeTruthy();
  });

  it('shows and hides the password', async () => {
    api({ '/auth/options': () => site });
    mount();
    const pw = await screen.findByLabelText('Mật khẩu', { selector: 'input' });
    expect(pw.getAttribute('type')).toBe('password');
    fireEvent.click(screen.getByRole('button', { name: 'Xem mật khẩu' }));
    expect(pw.getAttribute('type')).toBe('text');
    expect(screen.getByRole('button', { name: 'Ẩn mật khẩu' }).getAttribute('aria-pressed')).toBe('true');
  });

  it('QR tab: shows the code and the number, polls with the secret and signs in once the phone approved', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const polls: unknown[] = [];
    let state = 'PENDING';
    api({
      '/auth/options': () => site,
      '/auth/qr/start': () => ({ code: CODE, pollSecret: 'secret-never-shown', matchNumber: 47, expiresAt: '2027-01-01T00:00:00Z', expiresInSeconds: 120 }),
      '/auth/qr/poll': (b) => { polls.push(b); return state === 'DONE' ? { status: 'CONSUMED', login: token } : { status: state, login: null }; },
      '/auth/qr/cancel': () => ({ status: 'CANCELLED' }),
    });
    mount();
    const tab = await screen.findByRole('tab', { name: /Mã QR/ });
    fireEvent.click(tab);
    expect(tab.getAttribute('aria-selected')).toBe('true');
    const qr = await screen.findByRole('img', { name: /Mã QR đăng nhập/ });
    expect(qr.tagName.toLowerCase()).toBe('svg');
    expect(screen.getByLabelText('Số xác nhận 47')).toBeTruthy();
    expect(document.body.textContent).not.toContain('secret-never-shown');
    state = 'SCANNED';
    await act(() => vi.advanceTimersByTimeAsync(2100));
    expect(await screen.findByText('Đã quét – hãy chọn số 47 trên điện thoại để hoàn tất.')).toBeTruthy();
    state = 'DONE';
    await act(() => vi.advanceTimersByTimeAsync(2100));
    expect(await screen.findByText('app home')).toBeTruthy();
    expect(polls.every((p) => (p as { pollSecret: string }).pollSecret === 'secret-never-shown')).toBe(true);
    expect(useAuthStore.getState().accessToken).toBe('a.b.c');
  });

  it('QR tab: an ended request offers a new code; leaving the tab cancels the code on screen', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const cancels: unknown[] = [];
    api({
      '/auth/options': () => site,
      '/auth/qr/start': () => ({ code: CODE, pollSecret: 'p1', matchNumber: 12, expiresAt: '2027-01-01T00:00:00Z', expiresInSeconds: 120 }),
      '/auth/qr/poll': () => ({ status: 'REJECTED', login: null }),
      '/auth/qr/cancel': (b) => { cancels.push(b); return { status: 'CANCELLED' }; },
    });
    mount();
    fireEvent.click(await screen.findByRole('tab', { name: /Mã QR/ }));
    await screen.findByLabelText('Số xác nhận 12');
    await act(() => vi.advanceTimersByTimeAsync(2100));
    expect(await screen.findByText('Yêu cầu đã bị từ chối trên điện thoại.')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Tạo mã mới' })).toBeTruthy();
    expect(cancels).toEqual([]);   // nothing left to cancel
    fireEvent.click(screen.getByRole('button', { name: 'Tạo mã mới' }));
    await screen.findByLabelText('Số xác nhận 12');
    fireEvent.click(screen.getByRole('tab', { name: /Mật khẩu/ }));
    await waitFor(() => expect(cancels).toEqual([{ pollSecret: 'p1' }]));
  });

  it('forgotten password and reset need no tenant code on an address of one tenant', async () => {
    const sent: unknown[] = [];
    api({ '/auth/options': () => site, '/auth/password/forgot': (b) => { sent.push(b); return { accepted: true }; }, '/auth/password/reset': (b) => { sent.push(b); return { reset: true }; } });
    mount('/auth/forgot-password');
    expect(await screen.findByText(/Nhập tên đăng nhập\. Nếu tài khoản tồn tại/)).toBeTruthy();
    expect(screen.queryByLabelText('Mã doanh nghiệp')).toBeNull();
    fireEvent.change(screen.getByLabelText('Tên đăng nhập'), { target: { value: 'admin' } });
    fireEvent.click(screen.getByRole('button', { name: 'Gửi liên kết' }));
    await screen.findByRole('status');
    expect(sent).toEqual([{ tenantCode: '', userName: 'admin' }]);

    cleanup();
    mount('/auth/reset-password?token=abc');
    await screen.findByLabelText('Mật khẩu mới (tối thiểu 12 ký tự)');
    expect(screen.queryByRole('alert')).toBeNull();
  });
});

describe('QR sign-in links', () => {
  it('carry only the one-time code, in the fragment, and are accepted only from this site', () => {
    const link = qrLoginLink('https://demo.landcore.vn', CODE);
    expect(link).toBe(`https://demo.landcore.vn/qr-login#c=${CODE}`);
    expect(codeFromHash(new URL(link).hash)).toBe(CODE);
    expect(parseQrLoginLink(link, 'https://demo.landcore.vn')).toEqual({ code: CODE });
    expect(parseQrLoginLink(link.replace('demo.landcore.vn', 'demo-landcore.vn'), 'https://demo.landcore.vn'))
      .toEqual({ error: 'foreign', host: 'demo-landcore.vn' });
    expect(parseQrLoginLink('https://demo.landcore.vn/app#c=' + CODE, 'https://demo.landcore.vn')).toEqual({ error: 'notLogin' });
    expect(parseQrLoginLink('hello', 'https://demo.landcore.vn')).toEqual({ error: 'notLogin' });
    expect(codeFromHash('#c=short')).toBeNull();
  });
});
