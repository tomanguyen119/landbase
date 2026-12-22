import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../platform/i18n';
import { useAuthStore, type Me } from '../../platform/auth/authStore';
import { InternalShell } from './InternalShell';
import { RAIL_KEY } from './shellModel';

// The header widgets keep their own (server-backed) logic; the shell only places them.
vi.mock('../../domain-ui/NotificationBell', () => ({ NotificationBell: () => <button type="button" aria-label="Thông báo">bell</button> }));
vi.mock('../../modules/assistant/AssistantPanel', () => ({ AssistantPanel: () => null }));
vi.mock('../../platform/legal-entity/LegalEntitySwitcher', () => ({ LegalEntitySwitcher: () => <span>PN</span> }));
vi.mock('../../platform/auth/StepUpDialog', () => ({ StepUpDialog: () => null }));
const biz = vi.hoisted(() => ({ disabled: [] as string[] }));
vi.mock('../../platform/businessModel/api', () => ({ useDisabledModules: () => ({ data: { versionNo: 1, disabledModules: biz.disabled } }) }));
vi.mock('../../platform/auth/session', () => ({ logout: vi.fn(() => Promise.resolve()) }));
// ADR-121: the process catalogue is a test fixture here (the real one changes with the business documentation).
vi.mock('../../platform/processes/catalog', async () => (await import('../../modules/processes/__tests__/fixture')).fixtureCatalog);

const me = (permissions: string[]): Me => ({ userId: 7, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [], permissions, stepUpUntil: null });

/** Screen width for useMediaQuery: phone (< 640), tablet (< 1024) or desktop. */
function screenWidth(px: number) {
  window.matchMedia = ((query: string) => {
    const max = Number(/max-width:\s*([\d.]+)px/.exec(query)?.[1] ?? Infinity);
    return { matches: px <= max, media: query, onchange: null, addEventListener: () => {}, removeEventListener: () => {}, addListener: () => {},
      removeListener: () => {}, dispatchEvent: () => false } as unknown as MediaQueryList;
  }) as typeof window.matchMedia;
}

function mount(path: string, permissions: string[] = []) {
  useAuthStore.setState({ me: me(permissions) });
  const router = createMemoryRouter([{ path: '/app', element: <InternalShell />, children: [
    { index: true, element: <h1>Trang chủ</h1> },
    { path: '*', element: <h1>Trang con</h1> },
  ] }], { initialEntries: [path] });
  render(<RouterProvider router={router} />);
  return router;
}

describe('InternalShell (ADR-109)', () => {
  beforeEach(() => { localStorage.clear(); screenWidth(1440); biz.disabled = []; });
  afterEach(cleanup);

  it('has landmarks, a skip link and marks the current menu entry', () => {
    mount('/app/customers', ['crm.customer.view']);
    expect(screen.getByRole('link', { name: 'Bỏ qua tới nội dung chính' })).toHaveProperty('hash', '#main');
    expect(screen.getByRole('main')).toBeTruthy();
    const menu = screen.getByRole('navigation', { name: 'Menu' });
    expect(within(menu).getByRole('link', { name: 'Khách hàng' }).getAttribute('aria-current')).toBe('page');
  });

  it('hides the menu entries of modules the tenant turned off (ADR-112)', () => {
    biz.disabled = ['crm'];
    mount('/app/customers', ['crm.customer.view', 'land.parcel.view']);
    const menu = screen.getByRole('navigation', { name: 'Menu' });
    expect(within(menu).queryByRole('link', { name: 'Khách hàng' })).toBeNull();
  });

  it('derives the breadcrumb from the route', () => {
    mount('/app/customers/42', ['crm.customer.view']);
    const crumbs = screen.getByRole('navigation', { name: 'Đường dẫn trang' });
    expect(within(crumbs).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Khách hàng & Giao dịch', 'Khách hàng', 'Chi tiết']);
    expect(within(crumbs).getByRole('link', { name: 'Khách hàng' }).getAttribute('href')).toBe('/app/customers');
    expect(within(crumbs).getByText('Chi tiết').getAttribute('aria-current')).toBe('page');
  });

  it('collapses the sidebar to an icon rail and remembers it', () => {
    mount('/app', ['crm.customer.view']);
    fireEvent.click(screen.getByRole('button', { name: 'Thu gọn menu' }));
    expect(localStorage.getItem(RAIL_KEY)).toBe('1');
    // Rail: one button per group with its name; the group opens a flyout with its entries.
    const group = screen.getByRole('button', { name: 'Khách hàng & Giao dịch' });
    fireEvent.click(group);
    expect(within(screen.getByRole('group', { name: 'Khách hàng & Giao dịch' })).getByRole('link', { name: 'Khách hàng' })).toBeTruthy();
    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.queryByRole('group', { name: 'Khách hàng & Giao dịch' })).toBeNull();
    cleanup();
    mount('/app', ['crm.customer.view']);
    expect(screen.getByRole('button', { name: 'Mở rộng menu' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Mở rộng menu' }));
    expect(localStorage.getItem(RAIL_KEY)).toBe('0');
  });

  it('uses the rail by default on tablets', () => {
    screenWidth(900);
    mount('/app');
    expect(screen.getByRole('button', { name: 'Mở rộng menu' })).toBeTruthy();
  });

  it('opens the command palette with Ctrl+K, filters without accents and only lists permitted destinations', () => {
    const router = mount('/app', ['crm.customer.view']);
    fireEvent.keyDown(window, { key: 'k', ctrlKey: true });
    const dialog = screen.getByRole('dialog', { name: 'Tìm nhanh' });
    const box = within(dialog).getByRole('combobox');
    expect(document.activeElement).toBe(box);
    // No permission for leads → not offered; the assistant needs ai.assistant.use.
    expect(within(dialog).queryByRole('option', { name: /Khách tiềm năng/ })).toBeNull();
    expect(within(dialog).queryByRole('option', { name: /Trợ lý AI/ })).toBeNull();
    fireEvent.change(box, { target: { value: 'khach hang' } });
    const options = within(dialog).getAllByRole('option');
    expect(options[0]!.textContent).toContain('Khách hàng');
    fireEvent.keyDown(box, { key: 'Enter' });
    expect(router.state.location.pathname).toBe('/app/customers');
    expect(screen.queryByRole('dialog', { name: 'Tìm nhanh' })).toBeNull();
  });

  it('moves with arrows, closes with Esc and shows an empty state', () => {
    mount('/app', ['ai.assistant.use']);
    fireEvent.keyDown(window, { key: 'k', metaKey: true });
    const dialog = screen.getByRole('dialog', { name: 'Tìm nhanh' });
    expect(within(dialog).getByRole('option', { name: /Mở Trợ lý AI/ })).toBeTruthy();
    const box = within(dialog).getByRole('combobox');
    fireEvent.keyDown(box, { key: 'ArrowDown' });
    expect(within(dialog).getAllByRole('option')[1]!.getAttribute('aria-selected')).toBe('true');
    fireEvent.change(box, { target: { value: 'zzzz' } });
    expect(within(dialog).getByText('Không có chức năng hoặc thao tác phù hợp')).toBeTruthy();
    fireEvent.keyDown(box, { key: 'Escape' });
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('shows the phone tab bar with the destinations the user has and the full-screen menu', () => {
    screenWidth(390);
    mount('/app', ['crm.customer.view']);
    const tabs = screen.getByRole('navigation', { name: 'Điều hướng nhanh' });
    expect(within(tabs).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Tổng quan', 'Phê duyệt', 'bellThông báo', 'Menu']);
    expect(screen.queryByRole('button', { name: 'Thu gọn menu' })).toBeNull();
    fireEvent.click(within(tabs).getByRole('button', { name: 'Menu' }));
    const sheet = screen.getByRole('dialog', { name: 'Tất cả chức năng' });
    fireEvent.click(within(sheet).getByRole('button', { name: 'Khách hàng & Giao dịch' }));
    expect(within(sheet).getByRole('link', { name: 'Khách hàng' })).toBeTruthy();
    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.queryByRole('dialog', { name: 'Tất cả chức năng' })).toBeNull();
  });

  it('frames the app like ConBase: navy sidebar with a solid primary active entry, white top bar', () => {
    mount('/app/customers', ['crm.customer.view']);
    const menu = screen.getByRole('navigation', { name: 'Menu' });
    expect(menu.getAttribute('data-tone')).toBe('navy');
    expect(menu.className).toContain('bg-navy');
    expect(menu.className).toContain('w-[248px]');
    const active = within(menu).getByRole('link', { name: 'Khách hàng' });
    expect(active.className).toContain('bg-primary');
    expect(active.className).toContain('text-on-primary');
    expect(screen.getByRole('banner').getAttribute('data-tone')).toBe('surface');
    fireEvent.click(screen.getByRole('button', { name: 'Thu gọn menu' }));
    expect(screen.getByRole('navigation', { name: 'Menu' }).className).toContain('w-[72px]');
  });

  it('opens the phone menu as a navy drawer that the scrim closes', () => {
    screenWidth(390);
    mount('/app', ['crm.customer.view']);
    fireEvent.click(within(screen.getByRole('navigation', { name: 'Điều hướng nhanh' })).getByRole('button', { name: 'Menu' }));
    const sheet = screen.getByRole('dialog', { name: 'Tất cả chức năng' });
    expect(sheet.className).toContain('bg-navy');
    expect(document.activeElement).toBe(within(sheet).getByRole('button', { name: 'Đóng' }));
    fireEvent.click(sheet.previousElementSibling as HTMLElement);
    expect(screen.queryByRole('dialog', { name: 'Tất cả chức năng' })).toBeNull();
  });

  it('opens the profile menu with security, QR scan, change password and logout', () => {
    mount('/app');
    fireEvent.click(screen.getByRole('button', { name: 'Tài khoản của tôi' }));
    const menu = screen.getByRole('menu');
    expect(within(menu).getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['Bảo mật tài khoản', 'Quét QR đăng nhập máy tính', 'Đổi mật khẩu', 'Đăng xuất']);
    expect(document.activeElement).toBe(within(menu).getAllByRole('menuitem')[0]);
    fireEvent.keyDown(menu, { key: 'Escape' });
    expect(screen.queryByRole('menu')).toBeNull();
  });

  it('shows "Sơ đồ nghiệp vụ" in the top bar only on screens that have a process (ADR-121)', async () => {
    mount('/app/transactions/5', ['sal.transaction.view']);
    const button = await screen.findByRole('button', { name: 'Sơ đồ nghiệp vụ' });
    fireEvent.click(button);
    expect(await screen.findByTestId('process-guide')).toBeTruthy();
    cleanup();
    mount('/app/customers', ['crm.customer.view']);
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole('button', { name: 'Sơ đồ nghiệp vụ' })).toBeNull();
  });
});
