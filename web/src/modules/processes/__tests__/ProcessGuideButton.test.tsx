import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../../platform/i18n';
import { useAuthStore } from '../../../platform/auth/authStore';
import { ProcessGuideButton } from '../components/ProcessGuideButton';

vi.mock('../../../platform/processes/catalog', async () => (await import('./fixture')).fixtureCatalog);

function mount(path: string) {
  useAuthStore.setState({ me: { userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [], permissions: ['pay.receipt.view'], stepUpUntil: null } });
  const router = createMemoryRouter([{ path: '*', element: <ProcessGuideButton /> }], { initialEntries: [path] });
  render(<RouterProvider router={router} />);
  return router;
}

describe('"Sơ đồ nghiệp vụ" shell button (ADR-121)', () => {
  afterEach(cleanup);

  it('is hidden when no process matches the route', async () => {
    mount('/app/customers');
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole('button', { name: 'Sơ đồ nghiệp vụ' })).toBeNull();
  });

  it('opens a drawer with the process and its Business Process Guide on a matching route', async () => {
    mount('/app/transactions/12');
    const button = await screen.findByRole('button', { name: 'Sơ đồ nghiệp vụ' });
    expect(button.getAttribute('aria-expanded')).toBe('false');
    fireEvent.click(button);
    const drawer = screen.getByRole('dialog', { name: 'Sơ đồ nghiệp vụ' });
    const guide = await within(drawer).findByTestId('process-guide');
    expect(within(guide).getByRole('heading', { name: 'Bán hàng: giữ chỗ đến đặt cọc' })).toBeTruthy();
    for (const title of ['Phân hệ dùng để làm gì', 'Ai dùng', 'Dữ liệu đầu vào', 'Các bước', 'Đầu ra', 'Chuyển dữ liệu đến phân hệ', 'Điều kiện chuyển bước',
      'Lỗi thường gặp']) expect(within(guide).getByRole('heading', { name: title })).toBeTruthy();
    expect(within(guide).getByRole('columnheader', { name: 'Hướng dẫn xử lý' })).toBeTruthy();
    expect(within(guide).getByText('Chọn sản phẩm khác')).toBeTruthy();
    expect(within(guide).getByRole('group', { name: /Sơ đồ quy trình Bán hàng/ })).toBeTruthy();
    // A step from the list opens its details; the screen link follows permissions (receipts allowed).
    fireEvent.click(within(guide).getByRole('button', { name: 'Thu tiền đặt cọc' }));
    expect(within(guide).getByRole('link', { name: 'Mở màn hình' }).getAttribute('href')).toBe('/app/receipts');
    expect(within(guide).getByRole('link', { name: 'Mở trong Trung tâm quy trình' }).getAttribute('href')).toBe('/app/processes/txn-sales');
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(screen.queryByRole('dialog')).toBeNull();
  });
});
